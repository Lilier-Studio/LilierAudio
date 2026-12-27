using static LilierAudio.Core.AudioLanguage;
using System.Buffers.Binary;
using System.Text;

namespace LilierAudio.Core;

/// <summary>PCM16/24 or IEEE float32. Checkpoints keep the recovery boundary at the complete frame.</summary>
public sealed class WaveWriter : IAudioSink
{
    readonly FileStream file;
    readonly int rate, channels, bits, stride;
    readonly byte[] buffer = new byte[49152];
    bool closed;
    public long Frames { get; private set; }
    public long ClippedSamples { get; private set; }

    public WaveWriter(string path, int rate, int channels, int bits)
    {
        Validate(rate, channels, bits);
        (this.rate, this.channels, this.bits, stride) = (rate, channels, bits, channels * bits / 8);
        file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
        try { Checkpoint(); }
        catch { file.Dispose(); throw; }
    }

    static void Validate(int rate, int channels, int bits)
    {
        if (rate is < 1000 or > 768000 || channels is < 1 or > 32 || bits is not (16 or 24 or 32))
            throw new InvalidDataException(T("不支持此 WAV 参数。", "These WAV settings are unsupported."));
    }

    public void Write(ReadOnlySpan<float> samples)
    {
        if (samples.Length % channels != 0) throw new ArgumentException(T("音频帧不完整。", "The audio frame is incomplete."));
        long frames = Frames + samples.Length / channels;
        if (frames * stride > uint.MaxValue - 37)
            throw new IOException(T("超出 RIFF 容量，请缩短选区或分段导出。", "The audio exceeds the RIFF size limit. Shorten the selection or export in parts."));
        while (!samples.IsEmpty)
        {
            int n = Math.Min(samples.Length, buffer.Length / (bits / 8));
            var dest = buffer.AsSpan();
            for (int i = 0; i < n; i++)
            {
                float value = float.IsFinite(samples[i]) ? samples[i] : 0;
                if (Math.Abs(value) > 1) ClippedSamples++;
                if (bits == 32)
                    BinaryPrimitives.WriteSingleLittleEndian(dest[(i * 4)..], value);
                else if (bits == 16)
                    BinaryPrimitives.WriteInt16LittleEndian(dest[(i * 2)..], (short)Math.Clamp(MathF.Round(value * 32768), -32768, 32767));
                else
                {
                    int q = (int)Math.Clamp(MathF.Round(value * 8388608), -8388608, 8388607);
                    dest[3*i] = (byte)q;
                    dest[3*i+1] = (byte)(q >> 8);
                    dest[3*i+2] = (byte)(q >> 16);
                }
            }
            file.Write(buffer, 0, n * (bits / 8));
            samples = samples[n..];
        }
        Frames = frames;
    }

    public void Checkpoint() => Header(file, rate, channels, bits, Frames * stride);

    static void Header(FileStream stream, int rate, int channels, int bits, long size)
    {
        int stride = channels * bits / 8;
        long end = 44 + size;
        stream.Position = end;
        if ((size & 1) != 0) stream.WriteByte(0);
        stream.Position = 0;
        using var writer = new BinaryWriter(stream, Encoding.ASCII, true);
        writer.Write("RIFF"u8);
        writer.Write(checked((uint)(36 + size + (size & 1))));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((ushort)(bits == 32 ? 3 : 1));
        writer.Write((ushort)channels);
        writer.Write(rate);
        writer.Write(rate * stride);
        writer.Write((ushort)stride);
        writer.Write((ushort)bits);
        writer.Write("data"u8);
        writer.Write((uint)size);
        stream.Position = end;
        stream.Flush(true);
    }

    // Only called for our own unfinished segments. Never use this on ordinary imports.
    public static void Recover(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Span<byte> h = stackalloc byte[44];
        stream.ReadExactly(h);
        int channels = BinaryPrimitives.ReadUInt16LittleEndian(h[22..]);
        int rate = BinaryPrimitives.ReadInt32LittleEndian(h[24..]);
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(h[34..]);
        Validate(rate, channels, bits);
        int stride = channels * bits / 8;
        if (!h[..4].SequenceEqual("RIFF"u8) || !h[8..16].SequenceEqual("WAVEfmt "u8) ||
            !h[36..40].SequenceEqual("data"u8) || BinaryPrimitives.ReadInt32LittleEndian(h[16..]) != 16 ||
            BinaryPrimitives.ReadUInt16LittleEndian(h[20..]) != (bits == 32 ? 3 : 1) ||
            BinaryPrimitives.ReadUInt16LittleEndian(h[32..]) != stride ||
            BinaryPrimitives.ReadInt32LittleEndian(h[28..]) != rate * stride)
            throw new InvalidDataException(T("未识别的临时文件，已保留原件。", "The temporary file was not recognized. The original file was kept."));
        long size = (stream.Length - 44) / stride * stride;
        if (size == 0 || size > uint.MaxValue - 37) throw new InvalidDataException(T("没有可恢复的有效音频帧或文件过大。",
            "There are no valid audio frames to recover or the file is too large."));
        Header(stream, rate, channels, bits, size);
        stream.SetLength(44 + size + (size & 1));
        stream.Flush(true);
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        try { Checkpoint(); }
        finally { file.Dispose(); }
    }
}

public sealed class WaveReader : IAudioSource
{
    readonly FileStream stream;
    readonly byte[] buffer = new byte[65536];
    readonly int stride;
    public long DataOffset { get; }
    public int Rate { get; }
    public int Channels { get; }
    public int Bits { get; }
    public bool IsFloat { get; }
    public long Frames { get; }
    public long Position { get; private set; }

    public WaveReader(string path)
    {
        stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
        try
        {
            using var r = new BinaryReader(stream, Encoding.ASCII, true);
            if (r.ReadUInt32() != 0x46464952) throw new InvalidDataException(T("不是 RIFF WAV。", "This is not a RIFF WAV file."));
            long end = r.ReadUInt32() + 8L;
            if (r.ReadUInt32() != 0x45564157 || end > stream.Length) throw new InvalidDataException(T("WAV 已损坏或未写完。", "The WAV file is damaged or incomplete."));
            while (stream.Position + 8 <= end)
            {
                uint tag = r.ReadUInt32(), size = r.ReadUInt32();
                long next = stream.Position + size;
                if (next > end) throw new InvalidDataException(T("WAV 数据块被截断。", "A WAV chunk is truncated."));
                if (tag == 0x20746d66 && size >= 16) // fmt
                {
                    int codec = r.ReadUInt16();
                    Channels = r.ReadUInt16();
                    Rate = r.ReadInt32();
                    _ = r.ReadUInt32();
                    stride = r.ReadUInt16();
                    Bits = r.ReadUInt16();
                    if (codec == 65534 && size >= 40)
                    {
                        if (r.ReadUInt16() < 22) throw new InvalidDataException(T("扩展格式不完整。", "The extended format data is incomplete."));
                        _ = r.ReadUInt16();
                        _ = r.ReadUInt32();
                        var subtype = new Guid(r.ReadBytes(16));
                        if (subtype == new Guid("00000001-0000-0010-8000-00aa00389b71")) codec = 1;
                        if (subtype == new Guid("00000003-0000-0010-8000-00aa00389b71")) codec = 3;
                    }
                    IsFloat = codec == 3;
                    if (Rate is < 1000 or > 768000 || Channels is < 1 or > 32 || stride != Channels * Bits / 8 ||
                        !(codec == 1 && Bits is 8 or 16 or 24 or 32 || IsFloat && Bits == 32))
                        throw new InvalidDataException(T("仅支持 8/16/24/32 位 PCM 或 32 位浮点 WAV。",
                            "Only 8-, 16-, 24- or 32-bit PCM and 32-bit floating-point WAV files are supported."));
                }
                if (tag == 0x61746164 && stride > 0)
                {
                    if (size % stride != 0 || size == 0) throw new InvalidDataException(T("WAV 数据为空或音频帧不完整。",
                        "The WAV data is empty or contains an incomplete audio frame."));
                    DataOffset = stream.Position;
                    Frames = size / stride;
                    return;
                }
                stream.Position = next + (size & 1);
            }
            throw new InvalidDataException(T("找不到 WAV 音频数据。", "No WAV audio data was found."));
        }
        catch { stream.Dispose(); throw; }
    }

    public void Seek(long frame)
    {
        if (frame < 0 || frame > Frames)
            throw new ArgumentOutOfRangeException(nameof(frame), T("指定的帧超出音频范围。", "The requested frame is outside the audio range."));
        stream.Position = DataOffset + frame * stride;
        Position = frame;
    }

    public int Read(Span<float> samples)
    {
        int frames = (int)Math.Min(Frames - Position, Math.Min(buffer.Length / stride, samples.Length / Channels));
        int count = frames * Channels;
        stream.ReadExactly(buffer.AsSpan(0, frames * stride));
        for (int i = 0; i < count; i++)
        {
            var b = buffer.AsSpan(i * (Bits / 8));
            float value = Bits switch
            {
                8 => (b[0] - 128) / 128f,
                16 => BinaryPrimitives.ReadInt16LittleEndian(b) / 32768f,
                24 => ((b[0] << 8) | (b[1] << 16) | (b[2] << 24)) / 2147483648f,
                _ when IsFloat => BinaryPrimitives.ReadSingleLittleEndian(b),
                _ => BinaryPrimitives.ReadInt32LittleEndian(b) / 2147483648f
            };
            samples[i] = float.IsFinite(value) ? value : 0;
        }
        Position += frames;
        return count;
    }

    public void Dispose() => stream.Dispose();
}
