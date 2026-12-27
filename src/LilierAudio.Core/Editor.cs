using static LilierAudio.Core.AudioLanguage;

namespace LilierAudio.Core;

public readonly record struct Selection(long Start, long End)
{
    public long Length => End - Start;
    public void Check(long frames)
    {
        if (Start < 0 || End <= Start || End > frames) throw new ArgumentException(T("选区超出音频范围或长度为零。",
            "The selection is empty or extends beyond the audio."));
    }
}

public sealed record Effects(double GainDb = 0, bool Normalize = false, int FadeInMs = 0, int FadeOutMs = 0);
public sealed record EditResult(string Path, double GainDb, bool Protected, long Frames);

/// <summary>Retains an immutable view of the PCM source during editing. Compressed
/// inputs use a temporary float file to allow frame-exact seeks after decoding.</summary>
public sealed class Editor : IDisposable
{
    readonly string source;
    readonly bool temporary;
    readonly int unchangedBits;
    readonly FileStream hold;
    public int Rate { get; }
    public int Channels { get; }
    public long Frames { get; }
    public int PreferredBits { get; }
    public Selection All => new(0, Frames);
    public float[][] Peaks { get; }
    public double Peak { get; }
    public double Duration => (double)Frames / Rate;

    public Editor(string path, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        temporary = !Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase);
        source = temporary ? Path.Combine(Path.GetTempPath(), $"Lilier-Edit-{Guid.NewGuid():N}.wav") : path;
        try
        {
            if (temporary)
            {
                using var decoder = Conversion.Open(path);
                if (decoder.Channels > 2) throw new NotSupportedException(T("请先将多声道音频转换为单声道或立体声。",
                    "Convert multichannel audio to mono or stereo first."));
                using var wave = new WaveWriter(source, decoder.Rate, decoder.Channels, 32);
                var block = new float[8192 * decoder.Channels];
                int n;
                while ((n = decoder.Read(block)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    wave.Write(block.AsSpan(0, n));
                }
            }
            hold = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var input = new WaveReader(source);
            (Rate, Channels, Frames) = (input.Rate, input.Channels, input.Frames);
            if (Channels > 2) throw new NotSupportedException(T("请先在格式转换页输出为单声道或立体声。", "Use Convert to export the audio as mono or stereo first."));
            PreferredBits = input.IsFloat ? 32 : input.Bits == 16 ? 16 : 24;
            unchangedBits = input.IsFloat || input.Bits is 16 or 24 ? input.Bits : -1;
            int bins = (int)Math.Min(Frames, 32768);
            Peaks = [new float[bins], new float[bins]];
            Peak = Analyze(All, 0, Peaks, cancel).peak;
        }
        catch { Dispose(); throw; }
    }

    public Selection? Detect(double thresholdDb, int paddingMs, CancellationToken cancel = default)
    {
        if (!double.IsFinite(thresholdDb) || thresholdDb is < -120 or > 0 || paddingMs is < 0 or > 60000)
            throw new ArgumentOutOfRangeException(null, T("静音阈值应在 -120 至 0 dB 之间，保留时长应在 0 至 60000 毫秒之间。",
                "Set the silence threshold between -120 and 0 dB and the padding between 0 and 60,000 ms."));
        var (_, first, last) = Analyze(All, Math.Pow(10, thresholdDb / 20), null, cancel);
        if (first < 0) return null;
        long padding = (long)paddingMs * Rate / 1000;
        return new(Math.Max(0, first - padding), Math.Min(Frames, last + 1 + padding));
    }

    (double peak, long first, long last) Analyze(Selection range, double threshold, float[][]? bins, CancellationToken cancel)
    {
        using var reader = new WaveReader(source);
        reader.Seek(range.Start);
        var data = new float[8192 * Channels];
        long first = -1, last = -1;
        float peak = 0;
        while (reader.Position < range.End)
        {
            cancel.ThrowIfCancellationRequested();
            long pos = reader.Position;
            int n = reader.Read(data.AsSpan(0, (int)Math.Min(8192, range.End - pos) * Channels));
            for (int i = 0; i < n; i += Channels, pos++)
            {
                float left = Math.Abs(data[i]), right = Math.Abs(data[i + Channels - 1]);
                float value = Math.Max(left, right);
                peak = Math.Max(peak, value);
                if (value >= threshold)
                {
                    if (first == -1) first = pos;
                    last = pos;
                }
                if (bins != null)
                {
                    int b = (int)(pos * bins[0].Length / Frames);
                    bins[0][b] = Math.Max(bins[0][b], left);
                    bins[1][b] = Math.Max(bins[1][b], right);
                }
            }
        }
        return (peak, first, last);
    }

    // Limit the whole gain, avoiding hard clipping and preserving stereo balance.
    // Normalization targets -1 dBFS sample peak, before applying the two fades.
    (double gain, bool protect, long written) Process(Selection range, Effects effects, IAudioSink output,
        CancellationToken cancel, bool seam, bool repeat, Action<double>? progress, Action<double, bool>? levels)
    {
        range.Check(Frames);
        if (!double.IsFinite(effects.GainDb) || effects.GainDb is < -96 or > 60 ||
            effects.FadeInMs is < 0 or > 60000 || effects.FadeOutMs is < 0 or > 60000)
            throw new ArgumentOutOfRangeException(nameof(effects), T("增益或淡化时长超出范围。", "The gain or fade duration is out of range."));
        cancel.ThrowIfCancellationRequested();
        var peak = range == All || !effects.Normalize && Peak <= 1 && effects.GainDb <= 0
            ? Peak : Analyze(range, 0, null, cancel).peak;
        double gain = effects.Normalize && peak > 0 ? Math.Pow(10, -.05) / peak : Math.Pow(10, effects.GainDb / 20);
        bool protect = gain * peak > 1;
        if (protect) gain = Math.Pow(10, -.005) / peak;
        long attack = Math.Min(range.Length, (long)effects.FadeInMs * Rate / 1000);
        long release = Math.Min(range.Length, (long)effects.FadeOutMs * Rate / 1000);
        levels?.Invoke(20 * Math.Log10(gain), protect);
        long written = 0;
        using var reader = new WaveReader(source);
        var samples = new float[8192 * Channels];
        void Slice(long start, long end)
        {
            reader.Seek(start);
            while (reader.Position < end)
            {
                cancel.ThrowIfCancellationRequested();
                long pos = reader.Position - range.Start;
                int count = reader.Read(samples.AsSpan(0, (int)Math.Min(8192, end - reader.Position) * Channels));
                for (int i = 0; i < count; i += Channels, pos++)
                {
                    double scale = gain;
                    if (pos < attack) scale *= pos / (double)Math.Max(1, attack - 1);
                    long remaining = range.Length - 1 - pos;
                    if (remaining < release) scale *= remaining / (double)Math.Max(1, release - 1);
                    for (int c = 0; c < Channels; c++) samples[i + c] = (float)(samples[i + c] * scale);
                }
                output.Write(samples.AsSpan(0, count));
                written += count / Channels;
                progress?.Invoke((double)written / (seam ? 2 * Math.Min(range.Length, Rate * 2L) : range.Length));
            }
        }
        if (seam)
        {
            long edge = Math.Min(range.Length, Rate * 2L);
            do
            {
                Slice(range.End - edge, range.End);
                Slice(range.Start, range.Start + edge);
            } while (repeat && !cancel.IsCancellationRequested);
        }
        else Slice(range.Start, range.End);
        cancel.ThrowIfCancellationRequested();
        return (gain, protect, written);
    }

    public void Play(Selection range, Effects effects, Playback playback, CancellationToken token, bool seam,
        Action<double, bool>? levels = null)
    {
        Process(range, effects, playback, token, seam, seam, null, levels);
        playback.Drain();
    }

    public EditResult Render(Selection range, Effects effects, string desired, int bits,
        CancellationToken cancel = default, bool seam = false, Action<double>? progress = null)
    {
        range.Check(Frames);
        string dir = Path.GetDirectoryName(Path.GetFullPath(desired))!;
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, $".lilier-{Guid.NewGuid():N}.tmp.wav");
        try
        {
            // Retain all source bytes on a no-op WAV save, even metadata, padding,
            // float headroom and subnormal values a sample round trip could change.
            if (!temporary && !seam && effects == new Effects() && range == All && bits == unchangedBits)
            {
                Conversion.Copy(source, tmp, cancel, progress);
                cancel.ThrowIfCancellationRequested();
                return new(Files.Commit(tmp, desired), 0, false, Frames);
            }
            double gain;
            bool protect;
            long written;
            using (var output = new WaveWriter(tmp, Rate, Channels, bits))
                (gain, protect, written) = Process(range, effects, output, cancel, seam, false, progress, null);
            cancel.ThrowIfCancellationRequested();
            using (var verify = new WaveReader(tmp))
                if (verify.Frames != written) throw new IOException(T("处理后的 WAV 校验失败。", "The edited WAV file failed verification."));
            return new(Files.Commit(tmp, desired), 20 * Math.Log10(gain), protect, written);
        }
        finally { File.Delete(tmp); }
    }

    public void Dispose()
    {
        hold?.Dispose();
        if (temporary) File.Delete(source);
    }
}
