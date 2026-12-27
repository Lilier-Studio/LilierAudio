using static LilierAudio.Core.AudioLanguage;
using System.Runtime.InteropServices;

namespace LilierAudio.Core;

// The assembly's default remains System32 for Windows interfaces. Only these
// six entry points can also come from the packaged x64 codec beside Core.
internal static unsafe class OggNative
{
    const string Library = "LilierAudio.Ogg.dll";
    const DllImportSearchPath Search = DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32;
    internal static string Missing => T("缺少 OGG Vorbis 组件或版本不匹配，请完整解压 Windows x64 便携包。",
        "The OGG Vorbis component is missing or incompatible. Extract all files from the Windows x64 portable package.");

    [DefaultDllImportSearchPaths(Search)]
    [DllImport(Library, ExactSpelling = true, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint la_reader_open(string path, out int rate, out int channels, out long frames);

    [DefaultDllImportSearchPaths(Search)]
    [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int la_read(nint reader, float* samples, int frames);

    [DefaultDllImportSearchPaths(Search)]
    [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void la_reader_close(nint reader);

    [DefaultDllImportSearchPaths(Search)]
    [DllImport(Library, ExactSpelling = true, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint la_writer_open(string path, int rate, int channels, int kbps, int serial);

    [DefaultDllImportSearchPaths(Search)]
    [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int la_write(nint writer, float* samples, int frames);

    [DefaultDllImportSearchPaths(Search)]
    [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int la_writer_close(nint writer);

    internal static bool IsVorbis(string path)
    {
        // Vorbis I identification header is one 30-byte packet on the BOS page.
        Span<byte> header = stackalloc byte[35];
        using var file = File.OpenRead(path);
        return file.ReadAtLeast(header, header.Length, false) == header.Length &&
               header[..4].SequenceEqual("OggS"u8) && header[4] == 0 && header[5] == 2 &&
               header[26] == 1 && header[27] == 30 && header[28..].SequenceEqual("\u0001vorbis"u8);
    }
}

internal sealed unsafe class OggReader : IAudioSource
{
    nint handle;
    public int Rate { get; }
    public int Channels { get; }
    public long Frames { get; }

    public OggReader(string path)
    {
        handle = OggNative.la_reader_open(Path.GetFullPath(path), out var rate, out var channels, out var frames);
        if (handle == 0) throw new InvalidDataException(T("无法打开 OGG Vorbis，请检查音频是否完整且只包含一条 Vorbis 音轨。",
            "Could not open the OGG Vorbis file. Check that it is complete and contains a single Vorbis track."));
        (Rate, Channels, Frames) = (rate, channels, frames);
    }

    public int Read(Span<float> samples)
    {
        ObjectDisposedException.ThrowIf(handle == 0, this);
        int wanted = Math.Min(8192, samples.Length / Channels);
        if (wanted == 0) return 0;
        fixed (float* data = samples)
        {
            int frames = OggNative.la_read(handle, data, wanted);
            if ((uint)frames > (uint)wanted) throw new InvalidDataException(T("OGG 音频损坏、不完整或含有多个逻辑流。",
                "The OGG file is damaged, incomplete or contains multiple logical streams."));
            return frames * Channels;
        }
    }

    public void Dispose()
    {
        nint reader = Interlocked.Exchange(ref handle, 0);
        if (reader != 0) OggNative.la_reader_close(reader);
    }
}

internal sealed unsafe class OggWriter : IAudioSink
{
    nint handle;
    readonly int channels;

    public OggWriter(string path, int rate, int channels, int kbps)
    {
        if (channels is not (1 or 2) || rate is < 8000 or > 48000 || kbps is < 8 or > 512)
            throw new ArgumentOutOfRangeException(nameof(rate), T("OGG 输出参数超出范围。", "The OGG output settings are out of range."));
        this.channels = channels;
        handle = OggNative.la_writer_open(Path.GetFullPath(path), rate, channels, kbps, Random.Shared.Next(1, int.MaxValue));
        if (handle == 0) throw new IOException(T("OGG Vorbis 无法以所选码率创建文件，请检查参数、路径和写入权限。",
            "Could not create an OGG Vorbis file at the selected bitrate. Check the settings, file path and write permissions."));
    }

    public void Write(ReadOnlySpan<float> samples)
    {
        ObjectDisposedException.ThrowIf(handle == 0, this);
        if (samples.Length % channels != 0) throw new ArgumentException(T("不完整的 PCM 帧。", "The PCM frame is incomplete."));
        while (!samples.IsEmpty)
        {
            int frames = Math.Min(4096, samples.Length / channels);
            fixed (float* data = samples)
                if (OggNative.la_write(handle, data, frames) != 0) throw new IOException(T("OGG 编码或写入失败。", "OGG encoding or writing failed."));
            samples = samples[(frames * channels)..];
        }
    }

    public void Dispose()
    {
        nint writer = Interlocked.Exchange(ref handle, 0);
        if (writer != 0 && OggNative.la_writer_close(writer) != 0)
            throw new IOException(T("OGG 结束页写入或文件刷新失败。", "Could not write the final OGG page or flush the file to disk."));
    }
}
