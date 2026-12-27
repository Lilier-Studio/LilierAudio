using static LilierAudio.Core.MediaNative;

namespace LilierAudio.Core;

internal sealed unsafe class MediaWriter : IAudioSink
{
    readonly Session session;
    readonly Com writer;
    readonly int rate, channels, streamIndex;
    long frames;
    bool disposed, failed;

    public MediaWriter(string path, int rate, int channels, int kbps)
    {
        this.rate = rate;
        this.channels = channels;
        var (codec, container) = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".m4a" => (Aac, new Guid("dc6cd05d-b9d0-40ef-bd35-fa622c1ab28a")),
            ".aac" => (Aac, new Guid("132fd27d-0f02-43de-a301-38fbbbb3834e")),
            ".mp3" => (Mp3, new Guid("e438b912-83f1-4de6-9e3a-9ffbc6dd24d1")),
            ".flac" => (Flac, new Guid("31344aa3-05a9-42b5-901b-8e9d4257f75e")),
            _ => throw new NotSupportedException("未启用该编码格式。")
        };
        if (channels is not (1 or 2) || rate is < 8000 or > 192000 || kbps is < 0 or > 512)
            throw new ArgumentOutOfRangeException(nameof(rate), "目标音频参数超出范围。");

        session = new Session();
        try
        {
            using var output = EncoderType(codec, rate, channels, kbps);
            using var input = AudioType(Pcm, rate, channels);
            using var attrs = new Com(MFCreateAttributes(out var a, 1), a, "创建容器属性");
            attrs.Set(Container, container);
            // MF_OPENMODE_FAIL_IF_EXIST keeps the caller's source safe even on a race.
            using var stream = new Com(MFCreateFile(2, 1, 0, Path.GetFullPath(path), out var b), b, "新建输出文件");
            writer = new Com(MFCreateSinkWriterFromURL(null, stream, attrs, out var w), w, "创建编码容器");
            int index;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int*, int>)writer[3])(writer, output, &index), "添加编码流");
            streamIndex = index;
            Check(((delegate* unmanaged[Stdcall]<nint, int, nint, nint, int>)writer[4])(writer, index, input, 0), "连接 PCM 编码器");
            Check(((delegate* unmanaged[Stdcall]<nint, int>)writer[5])(writer), "启动编码");
        }
        catch
        {
            writer?.Dispose();
            session.Dispose();
            throw;
        }
    }

    public void Write(ReadOnlySpan<float> samples)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (samples.Length % channels != 0) throw new ArgumentException("不完整的 PCM 帧。");
        while (!samples.IsEmpty)
        {
            int size = Math.Min(samples.Length, 8192 * channels);
            try { WriteBlock(samples[..size]); }
            catch { failed = true; throw; }
            samples = samples[size..];
        }
    }

    void WriteBlock(ReadOnlySpan<float> samples)
    {
        int bytes = samples.Length * sizeof(short);
        using var buffer = new Com(MFCreateMemoryBuffer(bytes, out var b), b, "分配编码缓冲");
        var output = new Span<short>(buffer.Lock(out _), samples.Length);
        try
        {
            for (int i = 0; i < output.Length; i++)
                output[i] = float.IsFinite(samples[i])
                    ? (short)Math.Clamp(MathF.Round(samples[i] * 32768f), short.MinValue, short.MaxValue)
                    : (short)0;
        }
        finally { buffer.Unlock(); }
        Check(((delegate* unmanaged[Stdcall]<nint, int, int>)buffer[6])(buffer, bytes), "设置编码缓冲长度");

        using var sample = new Com(MFCreateSample(out var s), s, "创建媒体样本");
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)sample[42])(sample, buffer), "添加媒体数据");
        long next = checked(frames + samples.Length / channels);
        long start = Ticks(frames), end = Ticks(next);
        Check(((delegate* unmanaged[Stdcall]<nint, long, int>)sample[36])(sample, start), "设置时间戳");
        Check(((delegate* unmanaged[Stdcall]<nint, long, int>)sample[38])(sample, end - start), "设置样本时长");
        Check(((delegate* unmanaged[Stdcall]<nint, int, nint, int>)writer[6])(writer, streamIndex, sample), "写入媒体样本");
        frames = next;
    }

    // Absolute timestamps avoid accumulated rounding error on long files.
    long Ticks(long f) => checked((f / rate) * 10_000_000 + f % rate * 10_000_000 / rate);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try
        {
            if (!failed)
                Check(((delegate* unmanaged[Stdcall]<nint, int>)writer[11])(writer), "封装输出文件");
        }
        finally
        {
            writer.Dispose();
            session.Dispose();
        }
    }
}
