using static LilierAudio.Core.AudioLanguage;

namespace LilierAudio.Core;

public sealed record ExportOptions(string Extension = ".wav", int Rate = 0, int Channels = 0,
    int Bits = 0, int Kbps = 0, bool CopyUnchanged = true);

public sealed record ExportResult(string Path, long Frames, int Rate, int Channels, bool Copied, long Overload, int Bits = 0, int Kbps = 0);

public static class Conversion
{
    public static IAudioSource Open(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException(T("找不到源文件。", "The source file was not found."));
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".wav" => new WaveReader(path),
            ".mp3" or ".m4a" or ".aac" or ".mp4" or ".flac" or ".ogg" or ".opus" => Media.Open(path),
            _ => throw new NotSupportedException(T("不支持此文件类型。", "This file type is unsupported."))
        };
    }

    public static ExportResult Run(IReadOnlyList<string> paths, string directory, ExportOptions options,
        CancellationToken cancel = default, Action<double>? progress = null)
    {
        cancel.ThrowIfCancellationRequested();
        if (paths.Count == 0) throw new ArgumentException(T("请先添加文件。", "Add files first."));
        string ext = options.Extension.ToLowerInvariant();
        if (ext is not (".wav" or ".mp3" or ".m4a" or ".aac" or ".flac" or ".ogg"))
            throw new NotSupportedException(T("无可用的封装器。", "No muxer is available for this format."));
        using var first = Open(paths[0]);
        var wave = first as WaveReader;
        int rate = options.Rate == 0 ? first.Rate : options.Rate;
        int channels = options.Channels == 0 ? first.Channels : options.Channels;
        int bits = options.Bits == 0
            ? (wave is { Bits: 16 or 24 } || wave is { IsFloat: true } ? wave.Bits : 24)
            : options.Bits;

        Directory.CreateDirectory(directory);
        string target = Path.Combine(directory, Path.GetFileNameWithoutExtension(paths[0]) +
            (paths.Count > 1 ? T(" - 拼接", " - Joined") : "") + ext);
        string temp = Path.Combine(directory, $".lilier-{Guid.NewGuid():N}.tmp{ext}");
        try
        {
            if (paths.Count == 1 && options.CopyUnchanged &&
                Path.GetExtension(paths[0]).Equals(ext, StringComparison.OrdinalIgnoreCase) &&
                rate == first.Rate && channels == first.Channels &&
                (wave != null ? options.Bits == 0 || bits == wave.Bits && (bits != 32 || wave.IsFloat) : options.Kbps == 0 && Media.CanCopy(paths[0], ext, first)))
            {
                if (first is OggReader vorbis) VerifyOgg(vorbis, first.Frames, cancel);
                Copy(paths[0], temp, cancel, progress);
                cancel.ThrowIfCancellationRequested();
                return new(Files.Commit(temp, target), first.Frames, rate, channels, true, 0, wave?.Bits ?? 0);
            }
            if (channels is not (1 or 2)) throw new NotSupportedException(T("多声道源请明确选择单声道或立体声。", "For multichannel input, select mono or stereo."));
            int kbps = options.Kbps;
            if (ext != ".wav")
            {
                int[] supported = Media.Bitrates(ext, rate, channels);
                if (supported.Length == 0) throw new NotSupportedException(Media.UnavailableReason(ext, rate, channels));
                if (kbps == 0)
                {
                    int preferred = ext == ".ogg" && channels == 1 ? 96 : 192;
                    kbps = supported.Contains(preferred) ? preferred : supported[^1];
                }
                if (!supported.Contains(kbps)) throw new NotSupportedException(T("此文件不支持所选码率。请选择自动码率。",
                    "This file does not support the selected bitrate. Choose Auto."));
            }

            long total = 0, overloaded = 0;
            using (IAudioSink output = ext == ".wav" ? new WaveWriter(temp, rate, channels, bits)
                       : Media.Create(temp, rate, channels, kbps))
            {
                for (int i = 0; i < paths.Count; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    using var next = i == 0 ? null : Open(paths[i]);
                    var input = next ?? first;
                    if ((options.Rate == 0 && input.Rate != rate) || (options.Channels == 0 && input.Channels != channels))
                        throw new InvalidDataException(T("拼接的采样率或声道不同，请指定统一输出参数。",
                            "The files have different sample rates or channel counts. Choose common output settings to join them."));
                    var result = Pump(input, output, rate, channels, cancel, part => progress?.Invoke((i + part) / paths.Count));
                    if (result.Written == 0) throw new InvalidDataException(T("未能解码出有效音频。", "No valid audio could be decoded."));
                    total += result.Written;
                    overloaded += result.Overload;
                }
            }
            cancel.ThrowIfCancellationRequested();
            using (var verify = Open(temp))
            {
                if (verify.Rate != rate || verify.Channels != channels ||
                    (verify is WaveReader w && (w.Frames != total || w.Bits != bits)) ||
                    (ext == ".ogg" ? verify is not OggReader : verify.Read(new float[512]) == 0))
                    throw new InvalidDataException(T("输出回读验证失败，已保留原件。", "Output verification failed. The original file was kept."));
                if (verify is OggReader vorbis) VerifyOgg(vorbis, total, cancel);
            }
            cancel.ThrowIfCancellationRequested();
            return new(Files.Commit(temp, target), total, rate, channels, false, overloaded,
                ext switch { ".wav" => bits, ".ogg" => 0, _ => 16 }, kbps);
        }
        catch (Exception) when (cancel.IsCancellationRequested) { throw new OperationCanceledException(cancel); }
        finally { File.Delete(temp); }
    }

    static void VerifyOgg(OggReader input, long expected, CancellationToken token)
    {
        long frames = 0;
        var buffer = new float[4096 * input.Channels];
        int count;
        while ((count = input.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            frames += count / input.Channels;
        }
        if (frames == 0 || frames != expected || frames != input.Frames)
            throw new InvalidDataException(T("OGG 回读帧数不匹配，已保留原件。", "The OGG frame count failed verification. The original file was kept."));
    }

    internal static void Copy(string path, string temp, CancellationToken token, Action<double>? progress)
    {
        using var source = File.OpenRead(path);
        using var sink = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        byte[] chunk = new byte[131072];
        int count;
        while ((count = source.Read(chunk)) != 0)
        {
            token.ThrowIfCancellationRequested();
            sink.Write(chunk, 0, count);
            progress?.Invoke(source.Position / (double)source.Length);
        }
        sink.Flush(true);
    }

    static (long Written, long Overload) Pump(IAudioSource source, IAudioSink output, int rate,
        int channels, CancellationToken token, Action<double>? progress)
    {
        int sc = source.Channels;
        float[] raw = new float[4096 * sc], mapped = new float[4096 * channels];
        var resampler = rate == source.Rate ? null : new Resampler(source.Rate, rate, channels);
        long read = 0, written = 0, high = 0;
        void Send(ReadOnlySpan<float> segment)
        {
            token.ThrowIfCancellationRequested();
            foreach (float sample in segment) if (Math.Abs(sample) > 1) high++;
            output.Write(segment);
            written += segment.Length / channels;
        }

        while (true)
        {
            token.ThrowIfCancellationRequested();
            int n = source.Read(raw);
            if (n == 0) break;
            if (n % sc != 0) throw new InvalidDataException(T("无效的声道边界。", "The sample count does not match the channel layout."));
            int frames = n / sc;
            if (sc == channels) raw.AsSpan(0,n).CopyTo(mapped);
            else
                for (int i = 0; i < frames; i++)
                {
                    if (sc == 1) mapped[2*i] = mapped[2*i+1] = raw[i];
                    else if (channels == 1)
                    {
                        double sum = 0;
                        for (int ch = 0; ch < sc; ch++) sum += raw[i*sc+ch];
                        mapped[i] = (float)(sum / sc);
                    }
                    else
                    {
                        // For unknown masks, split the first two channels, blend the others equally.
                        double extra = 0;
                        for (int ch = 2; ch < sc; ch++) extra += raw[i*sc+ch];
                        mapped[2*i] = (float)((raw[i*sc]*2 + extra)/sc);
                        mapped[2*i+1] = (float)((raw[i*sc+1]*2 + extra)/sc);
                    }
                }
            if (resampler == null) Send(mapped.AsSpan(0, frames * channels));
            else resampler.Push(mapped.AsSpan(0, frames * channels), false, Send);
            read += frames;
            if (source.Frames > 0) progress?.Invoke(Math.Min(.999, read / (double)source.Frames));
        }
        resampler?.Push([], true, Send);
        return (written, high);
    }
}

// Windowed sinc low-pass. Keep a bounded overlap between blocks and derive each
// input position from the absolute output frame to avoid fractional clock drift.
internal sealed class Resampler
{
    const int Phases = 1024;
    readonly int inputRate, outputRate, channels, radius;
    readonly float[][] filters = new float[Phases][];
    readonly float[] input, output;
    long start, end, written;

    internal Resampler(int inputRate, int outputRate, int channels)
    {
        if (outputRate is < 8000 or > 192000)
            throw new ArgumentOutOfRangeException(nameof(outputRate),
                T("输出采样率应在 8000 至 192000 Hz 之间。", "The output sample rate must be between 8,000 and 192,000 Hz."));
        (this.inputRate, this.outputRate, this.channels) = (inputRate, outputRate, channels);
        double cutoff = .95 * Math.Min(1, (double)outputRate / inputRate);
        radius = Math.Min(512, (int)Math.Ceiling(24 / cutoff));
        input = new float[(4096 + 2 * radius + 1) * channels];
        output = new float[4096 * channels];
        for (int p = 0; p < Phases; p++)
        {
            var weights = filters[p] = new float[2 * radius];
            double sum = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                double x = i - radius + 1 - p / (double)Phases;
                double t = Math.PI * x / radius;
                double sinc = x == 0 ? cutoff : Math.Sin(Math.PI * x * cutoff) / (Math.PI * x);
                double w = sinc * (.42 + .5 * Math.Cos(t) + .08 * Math.Cos(2 * t));
                sum += w;
                weights[i] = (float)w;
            }
            for (int i = 0; i < weights.Length; i++) weights[i] /= (float)sum;
        }
    }

    internal void Push(ReadOnlySpan<float> block, bool last, Action<ReadOnlySpan<float>> send)
    {
        block.CopyTo(input.AsSpan((int)(end - start) * channels));
        end += block.Length / channels;
        long target = (end * outputRate + inputRate / 2) / inputRate;
        int n = 0;
        while (written < target)
        {
            long position = written * inputRate;
            long center = position / outputRate;
            if (!last && center + radius >= end) break;
            var weights = filters[(int)(position % outputRate * Phases / outputRate)];
            long first = center - radius + 1;
            for (int ch = 0; ch < channels; ch++)
            {
                double sum = 0;
                for (int i = 0; i < weights.Length; i++)
                {
                    long absolute = Math.Clamp(first + i, 0, end - 1);
                    sum += weights[i] * input[(int)(absolute - start) * channels + ch];
                }
                output[n++] = (float)sum;
            }
            written++;
            if (n == output.Length) { send(output); n = 0; }
        }
        if (n > 0) send(output.AsSpan(0, n));
        long keep = Math.Clamp(written * inputRate / outputRate - radius, start, end);
        input.AsSpan((int)(keep - start)*channels, (int)(end - keep)*channels).CopyTo(input);
        start = keep;
    }
}
