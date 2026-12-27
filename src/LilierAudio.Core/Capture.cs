using static LilierAudio.Core.AudioLanguage;
using System.Buffers;
using System.Diagnostics;
using System.Threading.Channels;

namespace LilierAudio.Core;

public sealed record CaptureMeter(float[] Left, float[] Right, float LeftPeak,
    float RightPeak, float LeftRms, float RightRms);

/// <summary>One pinned shared-mode endpoint per session. No source failover.</summary>
public sealed partial class Capture : IAsyncDisposable
{
    private readonly AudioDevice _device;
    private readonly string _directory;
    private readonly int _bits;
    private readonly bool _microphone, _followDefault, _privacySilence;
    private readonly Channel<Block> _blocks = Channel.CreateBounded<Block>(new BoundedChannelOptions(256)
    {
        FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = true,
        AllowSynchronousContinuations = false
    });
    private readonly record struct Block(float[]? Samples, int Frames);
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _stop, _cancel, _paused, _clipped;
    private string? _error;
    private long _frames, _dropped, _packetFrames, _silentFrames;
    private int _discontinuities, _used, _queuedBytes;
    private readonly List<string> _outputs = [];
    private int Rate => _device.Rate;
    private int Channels => _device.Channels;
    public bool Paused => _paused;
    public bool Clipped => _clipped;
    public long Frames => Interlocked.Read(ref _frames);
    public long PacketFrames => Interlocked.Read(ref _packetFrames);
    public long SilentFrames => Interlocked.Read(ref _silentFrames);
    public long Bytes => (_history == null ? Frames * Channels : Math.Min(Frames * Channels, _history.Length)) * _bits / 8;
    public double Seconds => (double)Frames / Rate;
    public int Discontinuities => Volatile.Read(ref _discontinuities);
    public long DroppedFrames => Interlocked.Read(ref _dropped);
    public string? Error => Volatile.Read(ref _error);
    public Task Completion { get; private set; } = Task.CompletedTask;
    public IReadOnlyList<string> OutputFiles { get { lock (_outputs) return _outputs.ToArray(); } }

    public Capture(AudioDevice device, bool microphone, string directory, int bits,
        bool followDefault = false, int historySeconds = 0, bool privacySilence = false)
    {
        if (bits is not (16 or 24 or 32) || device.Rate is < 8000 or > 384000 || device.Channels is not (1 or 2))
            throw new ArgumentException(T("录音格式无效。", "The recording format is invalid."));
        _device = device;
        _directory = Path.GetFullPath(directory);
        _microphone = microphone;
        _followDefault = followDefault;
        _privacySilence = privacySilence;
        _bits = bits;
        if (historySeconds != 0)
        {
            if (historySeconds is not (15 or 30 or 60 or 300))
                throw new ArgumentOutOfRangeException(nameof(historySeconds),
                    T("回溯时长可选 15、30、60 或 300 秒。", "Choose a replay duration of 15, 30, 60 or 300 seconds."));
            long samples = (long)Rate * Channels * historySeconds;
            if (samples * sizeof(float) > 128 * 1024 * 1024)
                throw new InvalidOperationException(T("所选时长超过 128 MiB 回溯上限，请缩短时长。",
                    "The selected duration exceeds the 128 MiB replay buffer limit. Choose a shorter duration."));
            _history = new float[samples];
        }
    }

    public Task StartAsync()
    {
        if (Interlocked.Exchange(ref _used, 1) != 0) throw new InvalidOperationException(T("请创建新录音。", "Start a new recording."));
        Completion = Task.Run(RunAsync);
        return _started.Task;
    }

    public void Pause(bool paused) => _paused = paused;

    public Task StopAsync(bool cancel = false)
    {
        if (cancel) _cancel = true;
        _stop = true;
        return Completion;
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    private static string Describe(Exception ex) => (uint)ex.HResult switch
    {
        0x80070005 => T("访问被拒绝。请检查目录写入权限与系统麦克风隐私设置。", "Access denied. Check folder permissions and microphone privacy settings in Windows."),
        0x80070070 or 0x80070027 => T("磁盘空间不足，请释放空间后恢复录音。", "The disk is full. Free up space before recovering the recording."),
        0x88890004 or 0x88890026 or 0x80070490 => T("录音设备已断开或配置发生变化，请刷新设备。",
            "The recording device disconnected or its settings changed. Refresh the device list."),
        0x8889000A => T("设备正被其他程序独占。", "Another app has exclusive access to the device."),
        0x88890010 => T("Windows 音频服务不可用。", "The Windows Audio service is unavailable."),
        _ => ex is InvalidOperationException or NotSupportedException ? ex.Message :
            T($"录音或保存失败（0x{ex.HResult:X8}），请检查音频设备、目录权限及可用空间。",
                $"Recording or saving failed (0x{ex.HResult:X8}). Check the audio device, folder permissions and free disk space.")
    };

    private void Fail(Exception error)
    {
        Interlocked.CompareExchange(ref _error, Describe(error), null);
        _stop = true;
    }

    private async Task RunAsync()
    {
        Task? producer = null;
        bool keepPartial = false;
        try
        {
            if (_history == null) OpenSegment();
            producer = Task.Factory.StartNew(Collect, CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            await foreach (var block in _blocks.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    if (_cancel) continue;
                    if (block.Samples is { } pcm)
                        Accept(pcm.AsSpan(0, block.Frames * Channels));
                    else
                        Pad(block.Frames);
                }
                finally { Recycle(block); }
            }
        }
        catch (Exception ex)
        {
            keepPartial = true;
            Fail(ex);
        }
        finally
        {
            _stop = true;
            if (producer != null) await producer.ConfigureAwait(false);
            while (_blocks.Reader.TryRead(out var left)) Recycle(left);
            if (_history != null)
            {
                lock (_history) { Array.Clear(_history); _filled = 0; }
                lock (_levels) Array.Clear(_levels);
            }
            try { CloseSegment(keepPartial); }
            catch (Exception ex) { Fail(ex); }
            CommitSegments();
            _started.TrySetException(new InvalidOperationException(Error ?? T("未启动录音。", "Recording did not start.")));
        }
    }

    private void Recycle(Block block)
    {
        if (block.Samples == null) return;
        Interlocked.Add(ref _queuedBytes, -block.Samples.Length * sizeof(float));
        ArrayPool<float>.Shared.Return(block.Samples, clearArray: true);
    }

    private void Submit(Block block)
    {
        int queued = Interlocked.Add(ref _queuedBytes, (block.Samples?.Length ?? 0) * sizeof(float));
        if (queued <= 16 * 1024 * 1024 && _blocks.Writer.TryWrite(block)) return;
        Recycle(block);
        Interlocked.Add(ref _dropped, block.Frames);
        throw new InvalidOperationException(T("写入速度不足，录音缓冲区溢出。已停止采集并尝试保存已有录音。",
            "The disk could not keep up and the recording buffer overflowed. Recording stopped and the app tried to save the audio captured so far."));
    }

    private void Collect()
    {
        IEndpointEnumerator? enumerator = null;
        IEndpoint? endpoint = null;
        IAudio? audio = null;
        IPackets? packets = null;
        try
        {
            enumerator = (IEndpointEnumerator)new Endpoints();
            enumerator.Get(_device.Id, out endpoint);
            void CheckDevice()
            {
                endpoint.State(out uint state);
                if (state != 1) throw new InvalidOperationException(T("所选音频设备已断开。", "The selected audio device disconnected."));
                if (_followDefault && DefaultId(enumerator, _microphone) != _device.Id)
                    throw new InvalidOperationException(T("系统默认设备已切换。请重新选择设备后开始录音。",
                        "The default audio device changed. Select a device again before recording."));
            }
            CheckDevice();
            var mix = Open(endpoint, out audio, _microphone);
            if (mix.Rate != Rate || mix.Channels != Channels)
                throw new InvalidOperationException(T("设备格式已变化，请刷新设备列表。", "The device format changed. Refresh the device list."));
            var iid = typeof(IPackets).GUID;
            audio.Service(ref iid, out packets);
            audio.Start();
            try
            {
                _started.TrySetResult();
                Pump(audio, packets, mix, CheckDevice);
            }
            finally { audio.Stop(); }
        }
        catch (Exception ex) { Fail(ex); }
        finally
        {
            _blocks.Writer.TryComplete();
            Release(packets); Release(audio); Release(endpoint); Release(enumerator);
        }
    }

    // WASAPI QPC is converted by Windows to 100 ns ticks. Use endpoint frames within
    // a run, wall time only across pauses and genuine gaps when playback goes idle.
    private static long Clock() => (long)(Stopwatch.GetTimestamp() * (10_000_000d / Stopwatch.Frequency));
    private long ToFrames(long ticks) => (long)Math.Round(ticks * (Rate / 10_000_000d));

    private void Pump(IAudio audio, IPackets packets, MixFormat mix, Action checkDevice)
    {
        long origin = Clock(), previous = origin, lastCheck = origin, next = 0, pauseStart = 0;
        long lastPacket = origin;
        bool hasPacket = false;
        void FillTo(long target)
        {
            if (target <= next) return;
            int frames = checked((int)(target - next));
            Submit(new(null, frames));
            Interlocked.Add(ref _silentFrames, frames);
            next += frames;
        }
        while (true)
        {
            long now = Clock();
            if (now - previous > 30_000_000)
                throw new InvalidOperationException(T("系统休眠或音频线程长时间中断，录音已停止。",
                    "Recording stopped because the system went to sleep or audio processing stalled."));
            previous = now;
            if (now - lastCheck >= 5_000_000)
            {
                checkDevice();
                lastCheck = now;
            }
            if (_paused)
            {
                if (pauseStart == 0)
                {
                    audio.Stop();
                    audio.Reset();
                    FillTo(ToFrames(now - origin));
                    pauseStart = now;
                }
                if (_stop) break;
                Thread.Sleep(5);
                continue;
            }
            if (pauseStart != 0)
            {
                if (_stop) break;
                audio.Start();
                now = Clock();
                origin += now - pauseStart;
                pauseStart = 0;
                lastPacket = now;
                hasPacket = false;
            }
            packets.Next(out int pending);
            while (pending > 0)
            {
                packets.Get(out var data, out int count, out uint flags, out _, out long qpc);
                if (count == 0) break;
                try
                {
                    if (count < 0 || count > Rate)
                        throw new InvalidOperationException(T("设备返回的音频包异常，已停止录音。",
                            "Recording stopped because the device returned an invalid audio packet."));
                    bool glitch = hasPacket && (flags & 1) != 0;
                    if (glitch) Interlocked.Increment(ref _discontinuities);
                    long start = (flags & 4) != 0 || qpc < now - 10_000_000 || qpc > now + 100_000
                        ? ToFrames(now - origin) - count : ToFrames(qpc - origin);
                    if (!hasPacket || glitch || now - lastPacket > 800_000)
                        FillTo(Math.Min(start, ToFrames(now - origin)));
                    var pcm = ArrayPool<float>.Shared.Rent(count * Channels);
                    var span = pcm.AsSpan(0, count * Channels);
                    if ((flags & 2) != 0 || data == IntPtr.Zero || _privacySilence) span.Clear();
                    else mix.Decode(data, span);
                    Submit(new(pcm, count));
                    next += count;
                    Interlocked.Add(ref _packetFrames, count);
                    lastPacket = now;
                    hasPacket = true;
                }
                finally { packets.Release(count); }
                packets.Next(out pending);
            }
            if (_stop)
            {
                FillTo(ToFrames(now - origin));
                break;
            }
            if (now - lastPacket > 800_000)
                FillTo(ToFrames(now - origin - 400_000));
            Thread.Sleep(5);
        }
    }
}
