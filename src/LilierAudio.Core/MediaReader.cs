using static LilierAudio.Core.AudioLanguage;
using static LilierAudio.Core.MediaNative;

namespace LilierAudio.Core;

internal sealed unsafe class MediaReader : IAudioSource
{
    const int FirstAudio = -3;
    readonly Session session;
    readonly Com reader;
    readonly bool asFloat;
    bool ended, disposed;
    float[] block = [];
    int offset, count;

    public int Rate { get; }
    public int Channels { get; }
    public long Frames { get; }

    public MediaReader(string path)
    {
        session = new Session();
        try
        {
            // Pass a byte stream rather than letting a string select a URL handler.
            using var stream = new Com(MFCreateFile(1, 0, 0, Path.GetFullPath(path), out var b), b, T("打开输入文件", "Opening the input file"));
            reader = new Com(MFCreateSourceReaderFromByteStream(stream, 0, out var r), r, T("识别媒体容器", "Identifying the media container"));
            var select = (delegate* unmanaged[Stdcall]<nint, int, int, int>)reader[4];
            Check(select(reader, -2, 0), T("取消视频等非音频流", "Deselecting non-audio streams"));
            Check(select(reader, FirstAudio, 1), T("选择首条音轨", "Selecting the first audio track"));
            asFloat = SetFormat(Float) >= 0;
            if (!asFloat) Check(SetFormat(Pcm), T("加载音频解码器", "Loading the audio decoder"));
            (Rate, Channels) = CurrentFormat();
            Frames = ReadDuration();
        }
        catch
        {
            reader?.Dispose();
            session.Dispose();
            throw;
        }
    }

    int SetFormat(Guid subtype)
    {
        using var requested = AudioType(subtype);
        if (subtype == Pcm) requested.Set(BitsKey, 16);
        return ((delegate* unmanaged[Stdcall]<nint, int, nint, nint, int>)reader[7])(reader, FirstAudio, 0, requested);
    }

    internal bool IsAudioOnlyAac()
    {
        // A .m4a source can also contain ALAC, or be a renamed MP4 video.
        // Query the native stream before allowing a direct AAC copy.
        var get = (delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)reader[5];
        nint p;
        if (get(reader, -4, 0, &p) >= 0) // MF_SOURCE_READER_FIRST_VIDEO_STREAM
        {
            using var video = new Com(0, p, T("读取视频格式", "Reading the video format"));
            return false;
        }
        if (get(reader, FirstAudio, 0, &p) < 0) return false;
        using var audio = new Com(0, p, T("读取音轨格式", "Reading the audio track format"));
        return audio.GetGuid(Sub) == Aac;
    }

    (int, int) CurrentFormat()
    {
        nint p;
        using var type = new Com(((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)reader[6])(reader, FirstAudio, &p), p, T("读取解码后格式", "Reading the decoded format"));
        int rate = type.Get(RateKey), channels = type.Get(ChannelsKey);
        if (rate is < 1000 or > 768000 || channels is < 1 or > 32 ||
            type.GetGuid(Sub) != (asFloat ? Float : Pcm) || type.Get(BitsKey) != (asFloat ? 32 : 16))
            throw new NotSupportedException(T("解码后的音频格式超出支持范围。", "The decoded audio format is unsupported."));
        return (rate, channels);
    }

    long ReadDuration()
    {
        Guid key = Duration;
        long* value = stackalloc long[3]; // PROPVARIANT, VT_UI8
        value[0] = value[1] = value[2] = 0;
        try
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, int, Guid*, long*, int>)reader[12])(reader, -1, &key, value);
            return hr >= 0 && *(ushort*)value == 21 && value[1] > 0
                ? (long)Math.Round(value[1] * (double)Rate / 10_000_000) : 0;
        }
        finally { PropVariantClear(value); }
    }

    public int Read(Span<float> samples)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        samples = samples[..(samples.Length - samples.Length % Channels)];
        int written = 0, emptyReads = 0;
        while (!samples.IsEmpty)
        {
            if (offset == count)
            {
                if (ended) break;
                ReadBlock();
                if (count == 0)
                {
                    if (++emptyReads > 1024) throw new InvalidDataException(T("解码器连续返回空数据。", "The decoder repeatedly returned empty samples."));
                    continue;
                }
                emptyReads = 0;
            }
            int n = Math.Min(count - offset, samples.Length);
            block.AsSpan(offset, n).CopyTo(samples);
            offset += n;
            samples = samples[n..];
            written += n;
        }
        return written;
    }

    void ReadBlock()
    {
        count = offset = 0;
        int flags;
        nint p, b;
        Check(((delegate* unmanaged[Stdcall]<nint, int, int, int*, int*, long*, nint*, int>)reader[9])
            (reader, FirstAudio, 0, null, &flags, null, &p), T("解码媒体样本", "Decoding a media sample"));
        using var sample = p == 0 ? null : new Com(0, p, T("读取样本", "Reading a media sample"));
        if ((flags & 1) != 0) throw new InvalidDataException(T("源文件损坏或缺少解码器。", "The source file is damaged or a required decoder is missing."));
        if ((flags & 0x20) != 0 && CurrentFormat() != (Rate, Channels))
            throw new NotSupportedException(T("音轨中途切换了音频格式，已停止处理。", "Processing stopped because the audio format changed during the track."));
        ended = (flags & 2) != 0;
        if (sample is null) return;

        using var buffer = new Com(((delegate* unmanaged[Stdcall]<nint, nint*, int>)sample[41])(sample, &b), b, T("读取解码缓冲", "Reading the decoded audio buffer"));
        var data = buffer.Lock(out int bytes);
        try
        {
            int width = asFloat ? 4 : 2;
            if (bytes < 0 || bytes > 16 * 1024 * 1024 || bytes % (Channels * width) != 0)
                throw new InvalidDataException(T("解码器返回了异常缓冲长度。", "The decoder returned an invalid buffer length."));
            count = bytes / width;
            if (block.Length < count) block = new float[count];
            if (asFloat)
            {
                new ReadOnlySpan<float>(data, count).CopyTo(block);
                for (int i = 0; i < count; i++)
                    if (!float.IsFinite(block[i])) block[i] = 0;
            }
            else
            {
                var pcm = new ReadOnlySpan<short>(data, count);
                for (int i = 0; i < count; i++) block[i] = pcm[i] / 32768f;
            }
        }
        finally { buffer.Unlock(); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        reader.Dispose();
        session.Dispose();
    }
}
