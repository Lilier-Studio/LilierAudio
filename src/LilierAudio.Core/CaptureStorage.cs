using static LilierAudio.Core.AudioLanguage;

namespace LilierAudio.Core;

public sealed partial class Capture
{
    private const string TempSuffix = ".lilier-part";
    private const long MaxDataBytes = 3_800_000_000;
    public long SegmentLimitBytes { get; init; } = MaxDataBytes;
    private readonly List<(FileStream Lock, string Temp, long Frames)> _segments = [];
    private readonly string _session = $"Lilier-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
    private readonly float[]? _history;
    private int _head, _filled, _saving;
    private readonly float[] _silence = new float[8192];
    private int _segment;
    private WaveWriter? _writer;
    private string? _temporary;
    private long _checkpoint;

    private static bool IsPartial(string path)
    {
        var name = Path.GetFileName(path);
        return name.StartsWith("Lilier-", StringComparison.Ordinal) &&
               name.EndsWith(".wav" + TempSuffix, StringComparison.Ordinal) &&
               (File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0;
    }

    public static IEnumerable<string> Recoverable(string directory)
    {
        if (!Directory.Exists(directory)) return [];
        return Directory.EnumerateFiles(directory, "Lilier-*.wav" + TempSuffix).Where(Available);
        static bool Available(string path)
        {
            try
            {
                if (!IsPartial(path)) return false;
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                return file.Length > 44;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    public static string Recover(string path)
    {
        if (!IsPartial(path)) throw new InvalidDataException(T("请选择 Lilier Audio 的未完成录音。", "Select an unfinished Lilier Audio recording."));
        WaveWriter.Recover(path);
        using (var check = new WaveReader(path))
            if (check.Frames == 0) throw new InvalidDataException(T("没有可恢复的录音数据。", "There is no recorded audio to recover."));
        return Files.Commit(path, path[..^TempSuffix.Length]);
    }

    private void OpenSegment()
    {
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, $"{_session}-{++_segment:D3}.wav{TempSuffix}");
        _writer = new(path, Rate, Channels, _bits);
        _checkpoint = 0;
        _temporary = path;
    }

    private void CloseSegment(bool keepPartial = false)
    {
        if (_writer == null || _temporary == null) return;
        var writer = _writer;
        var temp = _temporary;
        _writer = null;
        _temporary = null;
        long frames = writer.Frames;
        writer.Dispose();
        if (_cancel || frames == 0 && !keepPartial) { File.Delete(temp); return; }
        if (keepPartial) return;
        // Do not expose completed segments as final files until Stop. A later Cancel
        // must never remove a WAV the user has replaced, moved or already edited.
        var guard = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read);
        _segments.Add((guard, temp, frames));
    }

    private void CommitSegments()
    {
        foreach (var (guard, temp, frames) in _segments)
        {
            try
            {
                guard.Dispose();
                if (_cancel) { File.Delete(temp); continue; }
                string result = Finish(temp, frames);
                lock (_outputs) _outputs.Add(result);
            }
            catch (Exception ex) { Fail(ex); }
        }
        _segments.Clear();
    }

    private string Finish(string temp, long frames)
    {
        using (var check = new WaveReader(temp))
            if (check.Frames != frames || check.Rate != Rate || check.Channels != Channels || check.Bits != _bits)
                throw new InvalidOperationException(T("录音校验失败，保留临时文件以供恢复。",
                    "Recording verification failed. The temporary file was kept for recovery."));
        return Files.Commit(temp, temp[..^TempSuffix.Length]);
    }

    private void Pad(int frames)
    {
        while (frames > 0)
        {
            int count = Math.Min(frames, _silence.Length / Channels);
            Accept(_silence.AsSpan(0, count * Channels));
            frames -= count;
        }
    }

    private void Accept(ReadOnlySpan<float> pcm)
    {
        int count = pcm.Length / Channels;
        if (_history != null)
        {
            lock (_history)
            {
                int first = Math.Min(pcm.Length, _history.Length - _head);
                pcm[..first].CopyTo(_history.AsSpan(_head));
                pcm[first..].CopyTo(_history);
                _head = (_head + pcm.Length) % _history.Length;
                _filled = Math.Min(_history.Length, _filled + pcm.Length);
            }
        }
        else WriteSegmented(pcm);
        Measure(pcm);
        Interlocked.Add(ref _frames, count);
    }

    private void WriteSegmented(ReadOnlySpan<float> pcm)
    {
        long limit = Math.Clamp(SegmentLimitBytes, 64 * 1024, MaxDataBytes) / (Channels * _bits / 8);
        while (pcm.Length > 0)
        {
            if (_writer!.Frames >= limit)
            {
                CloseSegment();
                OpenSegment();
            }
            int n = (int)Math.Min(pcm.Length, (limit - _writer!.Frames) * Channels);
            _writer.Write(pcm[..n]);
            pcm = pcm[n..];
            if (_writer.Frames - _checkpoint >= Rate)
            {
                _writer.Checkpoint();
                _checkpoint = _writer.Frames;
            }
        }
    }

    public async Task<string> SaveHistoryAsync()
    {
        if (_history == null || _stop) throw new InvalidOperationException(T("请先开启回溯录音。", "Enable the replay buffer first."));
        if (Interlocked.Exchange(ref _saving, 1) != 0) throw new InvalidOperationException(T("正在保存回溯录音。", "A replay is already being saved."));
        try
        {
            return await Task.Run(() =>
            {
                float[] copy;
                lock (_history)
                {
                    if (_filled == 0) throw new InvalidOperationException(T("暂时没有可保存的声音。", "There is no audio to save yet."));
                    copy = new float[_filled];
                    int start = (_head - _filled + _history.Length) % _history.Length;
                    int first = Math.Min(_filled, _history.Length - start);
                    _history.AsSpan(start, first).CopyTo(copy);
                    _history.AsSpan(0, _filled - first).CopyTo(copy.AsSpan(first));
                }
                try
                {
                    Directory.CreateDirectory(_directory);
                    var temp = Path.Combine(_directory, $"{_session}-{T("回溯", "Replay")}-{++_segment:D3}.wav{TempSuffix}");
                    using (var writer = new WaveWriter(temp, Rate, Channels, _bits))
                        for (int i = 0; i < copy.Length; i += 8192)
                            writer.Write(copy.AsSpan(i, Math.Min(8192, copy.Length - i)));
                    return Finish(temp, copy.Length / Channels);
                }
                finally { Array.Clear(copy); }
            }).ConfigureAwait(false);
        }
        finally { Volatile.Write(ref _saving, 0); }
    }

    // Keep 5 ms peak / energy buckets, not a second copy of the recording.
    private readonly record struct Bucket(float Left, float Right, double LeftSq, double RightSq);
    private readonly Bucket[] _levels = new Bucket[800];
    private int _bin, _within;
    private float _peakL, _peakR;
    private double _sumL, _sumR;

    private void Measure(ReadOnlySpan<float> pcm)
    {
        for (int i = 0; i < pcm.Length; i += Channels)
        {
            float l = Math.Abs(pcm[i]), r = Math.Abs(pcm[i + Channels - 1]);
            if (!float.IsFinite(l)) l = 0;
            if (!float.IsFinite(r)) r = 0;
            _peakL = Math.Max(l, _peakL);
            _peakR = Math.Max(r, _peakR);
            if (l >= 1 || r >= 1) _clipped = true;
            _sumL += l * l;
            _sumR += r * r;
            if (++_within < Rate / 200) continue;
            lock (_levels)
            {
                _levels[_bin] = new(_peakL, _peakR, _sumL / _within, _sumR / _within);
                _bin = (_bin + 1) % _levels.Length;
            }
            _within = 0;
            _peakL = _peakR = 0;
            _sumL = _sumR = 0;
        }
    }

    public CaptureMeter Meter(int points = 240)
    {
        if (points is < 1 or > 16384)
            throw new ArgumentOutOfRangeException(nameof(points),
                T("波形点数应在 1 到 16384 之间。", "The waveform must have between 1 and 16,384 points."));
        var l = new float[points];
        var r = new float[points];
        double sumL = 0, sumR = 0;
        float peakL = 0, peakR = 0;
        lock (_levels)
        {
            int n = _levels.Length;
            for (int j = 0; j < Math.Max(points, n); j++)
            {
                int i = j * n / Math.Max(points, n);
                int p = j * points / Math.Max(points, n);
                var pair = _levels[(_bin + i) % n];
                l[p] = Math.Max(l[p], pair.Left);
                r[p] = Math.Max(r[p], pair.Right);
            }
            if (!_paused)
                for (int i = 1; i <= 24; i++)
                {
                    var pair = _levels[(_bin + n - i) % n];
                    sumL += pair.LeftSq;
                    sumR += pair.RightSq;
                    peakL = Math.Max(peakL, pair.Left);
                    peakR = Math.Max(peakR, pair.Right);
                }
        }
        return new(l, r, peakL, peakR, (float)Math.Sqrt(sumL / 24), (float)Math.Sqrt(sumR / 24));
    }
}
