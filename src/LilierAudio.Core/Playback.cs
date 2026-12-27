using static LilierAudio.Core.AudioLanguage;
using System.Runtime.InteropServices;

namespace LilierAudio.Core;

/// <summary>
/// Synchronous, bounded PCM preview for a single worker. PlayedFrames is safe
/// to poll from the UI. Drain commits the last partial block. Dispose aborts.
/// </summary>
public sealed unsafe class Playback : IAudioSink
{
    private const uint Mapper = uint.MaxValue, EventCallback = 0x50000, Done = 1;
    private const int Capacity = 4;
    private readonly nint[] _headers = new nint[Capacity];
    private readonly Lock _gate = new();
    private readonly CancellationToken _token;
    private readonly AutoResetEvent _completed = new(false);
    private readonly WaitHandle[] _wait;
    private readonly int _channels, _samplesPerBlock;
    private nint _device;
    private int _prepared, _oldest, _queued, _staged;
    private long _played;
    private int _disposed;

    public long PlayedFrames => Interlocked.Read(ref _played);

    public Playback(int rate, int channels, CancellationToken token)
    {
        if (rate is < 1000 or > 768000 || channels is not (1 or 2))
            throw new ArgumentException(T("试听仅支持单声道或双声道音频。", "Preview supports only mono or stereo audio."));
        token.ThrowIfCancellationRequested();
        _channels = channels;
        _samplesPerBlock = Math.Max(1, rate / 50) * channels;
        _token = token;
        _wait = [_completed, token.WaitHandle];
        var format = new WaveFormat
        {
            Tag = 1, Rate = rate, Channels = (ushort)channels, Bits = 16,
            FrameSize = (ushort)(channels * 2), BytesPerSecond = rate * channels * 2
        };
        try
        {
            Check(waveOutOpen(out var device, Mapper, in format,
                _completed.SafeWaitHandle.DangerousGetHandle(), 0, EventCallback));
            _device = device;
            for (int i = 0; i < Capacity; i++)
            {
                // WAVEHDR and its data must both stay at fixed addresses until unprepared.
                int bytes = _samplesPerBlock * sizeof(short);
                var header = (Header*)NativeMemory.AllocZeroed((nuint)(sizeof(Header) + bytes));
                _headers[i] = (nint)header;
                header->Data = (short*)(header + 1);
                header->Length = bytes;
                Check(waveOutPrepareHeader(_device, header, sizeof(Header)));
                ++_prepared;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Write(ReadOnlySpan<float> samples)
    {
        lock (_gate) WriteCore(samples);
    }

    private void WriteCore(ReadOnlySpan<float> samples)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        _token.ThrowIfCancellationRequested();
        if (samples.Length % _channels != 0)
            throw new ArgumentException(T("试听数据包含不完整音频帧。", "The preview contains an incomplete audio frame."), nameof(samples));
        while (!samples.IsEmpty)
        {
            WaitForRoom(Capacity);
            Header* header = Next();
            int count = Math.Min(samples.Length, _samplesPerBlock - _staged);
            for (int i = 0; i < count; ++i)
            {
                float value = float.IsFinite(samples[i]) ? samples[i] : 0;
                header->Data[_staged + i] = (short)Math.Clamp(MathF.Round(value * 32768f), -32768f, 32767f);
            }
            _staged += count;
            samples = samples[count..];
            if (_staged == _samplesPerBlock) Submit();
        }
    }

    public void Drain()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            _token.ThrowIfCancellationRequested();
            if (_staged > 0) Submit();
            WaitForRoom(1);
        }
    }

    private Header* Next() => (Header*)_headers[(_oldest + _queued) % Capacity];

    private void Submit()
    {
        Header* header = Next();
        header->Length = _staged * sizeof(short);
        Check(waveOutWrite(_device, header, sizeof(Header)));
        ++_queued;
        _staged = 0;
    }

    private void WaitForRoom(int limit)
    {
        while (true)
        {
            _token.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            // CALLBACK_EVENT may combine notifications. Always reclaim every
            // completed block in order, never the freshly submitted tail.
            while (_queued > 0)
            {
                var first = (Header*)_headers[_oldest];
                if ((Volatile.Read(ref first->Flags) & Done) == 0) break;
                Interlocked.Add(ref _played, first->Length / (_channels * sizeof(short)));
                _oldest = (_oldest + 1) % Capacity;
                --_queued;
            }
            if (_queued < limit) return;
            if (WaitHandle.WaitAny(_wait, 3000) == WaitHandle.WaitTimeout)
                throw new TimeoutException(T("播放设备长时间未响应，请检查设备连接。", "The playback device timed out. Check its connection."));
        }
    }

    private static void Check(uint code)
    {
        if (code == 0) return;
        throw new InvalidOperationException(code switch
        {
            32 => T("播放设备不支持此格式，可先转换为 44.1 或 48 kHz 的单声道或立体声。",
                "The playback device does not support this format. Try converting to mono or stereo at 44.1 or 48 kHz."),
            4 => T("播放设备忙，请检查其他程序是否独占了设备。", "The playback device is busy. Check whether another app has exclusive access."),
            2 or 5 or 6 => T("播放设备不可用，请检查默认播放设备和 Windows 音频服务。",
                "The playback device is unavailable. Check the default playback device and the Windows Audio service."),
            _ => T($"系统音频试听失败（waveOut 错误 {code}）。", $"Audio preview failed (waveOut error {code}).")
        });
    }

    private uint Release()
    {
        if (_device != 0)
        {
            // Reset synchronously returns queued headers. Close first if a
            // driver reports an unprepare error. Never free driver-owned memory.
            waveOutReset(_device);
            for (int i = 0; i < _prepared; i++)
                waveOutUnprepareHeader(_device, (Header*)_headers[i], sizeof(Header));
            uint result = waveOutClose(_device);
            if (result is not (0 or 5)) return result; // 5 = invalid handle
            _device = 0;
        }
        for (int i = 0; i < _headers.Length; ++i)
        {
            NativeMemory.Free((void*)_headers[i]);
            _headers[i] = 0;
        }
        _completed.Dispose();
        return 0;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _completed.Set(); // Wake a pending wait before taking ownership of native memory.
        uint result;
        lock (_gate) result = Release();
        if (result == 0) GC.SuppressFinalize(this);
        else if (!_token.IsCancellationRequested) Check(result);
    }

    ~Playback() => Release();

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public int Rate, BytesPerSecond;
        public ushort FrameSize, Bits, Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public short* Data;
        public int Length, Recorded;
        public nuint User;
        public uint Flags, Loops;
        public nint Next, Reserved;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winmm.dll")]
    private static extern uint waveOutOpen(out nint device, uint index, in WaveFormat format, nint callback, nint user, uint flags);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winmm.dll")]
    private static extern uint waveOutPrepareHeader(nint device, Header* header, int size);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winmm.dll")]
    private static extern uint waveOutWrite(nint device, Header* header, int size);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winmm.dll")]
    private static extern uint waveOutReset(nint device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winmm.dll")]
    private static extern uint waveOutUnprepareHeader(nint device, Header* header, int size);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winmm.dll")]
    private static extern uint waveOutClose(nint device);
}
