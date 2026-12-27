using static LilierAudio.Core.AudioLanguage;
using System.Collections.Concurrent;

namespace LilierAudio.Core;

/// <summary>Synchronous local file I/O. Own each reader or writer in one using scope.</summary>
public static class Media
{
    public static IAudioSource Open(string path)
    {
        bool ogg = Path.GetExtension(path).Equals(".ogg", StringComparison.OrdinalIgnoreCase);
        try
        {
            if (ogg && OggNative.IsVorbis(path)) return new OggReader(path);
            return new MediaReader(path);
        }
        catch (Exception e) when (MissingComponent(e))
        { throw new NotSupportedException(ogg ? OggNative.Missing : MediaNative.Missing, e); }
    }

    public static IAudioSink Create(string path, int rate, int channels, int kbps)
    {
        bool ogg = Path.GetExtension(path).Equals(".ogg", StringComparison.OrdinalIgnoreCase);
        try { return ogg ? new OggWriter(path, rate, channels, kbps) : new MediaWriter(path, rate, channels, kbps); }
        catch (Exception e) when (MissingComponent(e))
        { throw new NotSupportedException(ogg ? OggNative.Missing : MediaNative.Missing, e); }
    }

    static bool MissingComponent(Exception error) =>
        error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    sealed record Result(int[] Rates, string Error);
    static readonly ConcurrentDictionary<(string Extension, int Rate, int Channels), Lazy<Result>> Cache = new();

    // Keep confirmed capabilities. Failed and in-flight probes can contain a
    // diagnostic from the previous language, including native error details.
    internal static void ClearProbeErrors()
    {
        foreach (var entry in Cache)
            if (!entry.Value.IsValueCreated || entry.Value.Value.Rates.Length == 0)
                Cache.TryRemove(entry);
    }

    public static int[] Bitrates(string ext, int rate, int channels) => [.. Get(ext, rate, channels).Rates];
    public static string UnavailableReason(string ext, int rate, int channels) => Get(ext, rate, channels).Error;

    static Result Get(string ext, int rate, int channels) =>
        Cache.GetOrAdd((ext.ToLowerInvariant(), rate, channels), static k =>
            new Lazy<Result>(() => Probe(k.Extension, k.Rate, k.Channels))).Value;

    static Result Probe(string ext, int rate, int channels)
    {
        int[] candidates = ext switch
        {
            ".mp3" when rate is 32000 or 44100 or 48000 =>
                [32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320],
            ".aac" or ".m4a" when rate is 44100 or 48000 => [96, 128, 160, 192],
            ".flac" when rate is >= 8000 and <= 192000 => [0],
            ".ogg" when rate is 8000 or 11025 or 12000 or 16000 or 22050 or 24000 or 32000 or 44100 or 48000 =>
                [8, 12, 16, 20, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320],
            _ => []
        };
        if (channels is not (1 or 2) || candidates.Length == 0)
            return new([], T($"不支持 {ext} 的所选参数，请检查采样率和声道数。", $"These settings are unsupported for {ext}. Check the sample rate and channel count."));

        var success = new List<int>();
        string reason = "";
        try
        {
            // Keep MF running between trials. An advertised MFT may have no usable
            // container on this installation, so also write, finalize and decode.
            using var session = ext == ".ogg" ? null : new MediaNative.Session();
            // Very short runs of silence can compress below the ADTS parser's
            // recognition threshold, in particular on mono streams.
            float[] tone = new float[(ext == ".ogg" ? 4096 : 16384) * channels];
            for (int i = 0; i < tone.Length; i++)
                tone[i] = (float)Math.Sin(Math.Tau * 440 * (i / channels) / rate) * 0.25f;
            foreach (int kbps in candidates)
            {
                string path = Path.Combine(Path.GetTempPath(), $"Lilier-{Guid.NewGuid():N}{ext}");
                try
                {
                    using (var encoder = Create(path, rate, channels, kbps)) encoder.Write(tone);
                    if (!CanCopy(path, ext)) throw new InvalidDataException(T("编码器未生成预期容器。",
                        "The encoder did not produce the expected container format."));
                    using var decoder = Open(path);
                    if (decoder.Rate != rate || decoder.Channels != channels || decoder.Read(new float[128]) == 0)
                        throw new InvalidDataException(T("容器回读时采样率、声道或音频数据不匹配。",
                            "Output verification found a mismatch in the sample rate, channel count or audio data."));
                    success.Add(kbps);
                }
                catch (Exception e) when (e is NotSupportedException or IOException or InvalidDataException or UnauthorizedAccessException)
                { reason = e.Message; }
                finally { File.Delete(path); }
            }
        }
        catch (Exception e) when (MissingComponent(e)) { return new([], ext == ".ogg" ? OggNative.Missing : MediaNative.Missing); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { return new([], e.Message); }
        return new(success.ToArray(), success.Count > 0 ? "" : reason);
    }

    // A filename alone doesn't establish that an unchanged copy would satisfy
    // the requested output format. The caller has also opened a decoder.
    internal static bool CanCopy(string path, string ext, IAudioSource? source = null)
    {
        if (ext == ".ogg") return (source == null || source is OggReader) && OggNative.IsVorbis(path);
        Span<byte> header = stackalloc byte[10];
        using var file = File.OpenRead(path);
        if (file.Length < header.Length) return false;
        file.ReadExactly(header);
        if (header.StartsWith("ID3"u8))
        {
            // Skip an optional ID3v2 tag (syncsafe 28-bit size).
            int size = 0;
            foreach (byte b in header[6..])
            {
                if (b > 127) return false;
                size = (size << 7) | b;
            }
            if (header[3] == 4 && (header[5] & 0x10) != 0) size += 10;
            if (file.Length - file.Position < size + header.Length) return false;
            file.Position += size;
            file.ReadExactly(header);
        }
        return ext switch
        {
            ".m4a" => header[4..8].SequenceEqual("ftyp"u8) &&
                      (source == null || source is MediaReader reader && reader.IsAudioOnlyAac()),
            ".mp3" => header[0] == 255 && (header[1] & 0xe6) == 0xe2 && (header[1] & 0x18) != 8,
            ".aac" => header[0] == 255 && (header[1] & 0xf6) == 0xf0,
            ".flac" => header.StartsWith("fLaC"u8),
            _ => false
        };
    }
}
