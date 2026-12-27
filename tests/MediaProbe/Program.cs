using LilierAudio.Core;
using System.Buffers.Binary;
using System.Diagnostics;

var timer = Stopwatch.StartNew();
string folder = Directory.CreateTempSubdirectory("Lilier-MF-").FullName;
int passed = 0, skipped = 0, failed = 0;
Console.WriteLine($"OS {Environment.OSVersion.Version} / .NET {Environment.Version}");
try
{
    try
    {
        SystemCodecs.CheckOgg(folder);
        string path = Path.Combine(folder, "自检 画面.mp4");
        SystemCodecs.MakeVideo(path);
        var result = Conversion.Run([path], folder, new ExportOptions(Bits: 16));
        using var audio = new WaveReader(result.Path);
        Assert(audio.Rate == 48000 && audio.Channels == 1 && Math.Abs(audio.Frames - 96000) < 2048,
            "MP4 format mismatch");
        audio.Seek(24000);
        var samples = new float[48000];
        int index = 0, n, hz = 0;
        while ((n = audio.Read(samples.AsSpan(index))) > 0) index += n;
        for (int i = 1; i < index; i++) if (samples[i - 1] <= 0 && samples[i] > 0) hz++;
        Assert(Math.Abs(hz - 660) <= 2, "MP4 content mismatch");
        Console.WriteLine($"PASS H264+AAC MP4 -> PCM16 WAV, {audio.Frames} frames, {hz} Hz");
        passed++;
    }
    catch (Exception e) when (e is NotSupportedException or DllNotFoundException or EntryPointNotFoundException)
    {
        Console.WriteLine($"SKIP MP4 fixture: {e.Message}");
        skipped++;
    }
    if (args.Contains("--p1")) return 0;
    if (args.Contains("--short"))
    {
        foreach (var ext in new[] { ".aac", ".m4a", ".mp3", ".flac" })
        foreach (var channels in new[] { 1, 2 })
        foreach (var frames in new[] { 4, 1024, 8192, 16384, 48000, 96000 })
        {
            string path = Path.Combine(folder, $"test-{channels}-{frames}" + ext);
            try
            {
                using (var writer = Media.Create(path, 48000, channels, ext == ".flac" ? 0 : 128))
                    writer.Write(Enumerable.Range(0, frames * channels).Select(i => (float)Math.Sin(Math.Tau * 440 * (i / channels) / 48000) * 0.25f).ToArray());
                using var reader = Media.Open(path);
                Console.WriteLine($"{ext} {channels}ch {frames} -> {reader.Channels}ch {reader.Frames} / {reader.Read(new float[200000]) / reader.Channels}");
            }
            catch (Exception e)
            {
                string header = File.Exists(path) ? Convert.ToHexString(File.ReadAllBytes(path).Take(8).ToArray()) : "missing";
                Console.WriteLine($"FAIL {ext} {channels}ch {frames} {e.Message} Header {header}");
                failed++;
            }
        }
        return failed == 0 ? 0 : 1;
    }
    foreach (string ext in args.Contains("--ogg") ? new[] { ".ogg" } : [".mp3", ".m4a", ".aac", ".flac", ".ogg"])
    foreach (int rate in ext switch
    {
        ".mp3" => new[] { 32000, 44100, 48000 },
        ".flac" => [8000, 16000, 22050, 32000, 44100, 48000, 88200, 96000, 192000],
        ".ogg" => [8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000],
        _ => [44100, 48000]
    })
    foreach (int channels in new[] { 1, 2 })
    {
        int[] list = Media.Bitrates(ext, rate, channels);
        string detail = $"{ext} / {rate} Hz / {channels} ch";
        if (list.Length == 0)
        {
            if (ext == ".ogg")
            {
                Console.WriteLine($"FAIL {detail} {Media.UnavailableReason(ext, rate, channels)}");
                failed++;
                continue;
            }
            Console.WriteLine($"SKIP {detail} {Media.UnavailableReason(ext, rate, channels)}");
            skipped++;
            continue;
        }
        Console.WriteLine($"{detail} / {(ext == ".flac" ? "lossless PCM16" : string.Join(",", list) + " kbps")}");
        foreach (int kbps in list)
        {
            try
            {
                RoundTrip(ext, rate, channels, kbps);
                passed++;
            }
            catch (Exception e)
            {
                Console.WriteLine($"FAIL {detail} / {kbps} kbps {e.Message}");
                failed++;
            }
        }
    }
}
finally
{
    foreach (string path in Directory.EnumerateFiles(folder)) File.Delete(path);
    Directory.Delete(folder);
}

Console.WriteLine($"PASS {passed}, SKIP {skipped} parameter sets, FAIL {failed}, {timer.Elapsed.TotalSeconds:F2} s");
return failed == 0 ? 0 : 1;

void RoundTrip(string ext, int rate, int channels, int kbps)
{
    var path = Path.Combine(folder, $"编码 音轨 🎚 Δ #{Guid.NewGuid():N}{ext}");
    float[] input = new float[rate * channels * 2];
    for (int f = 0; f < rate * 2; f++)
    for (int c = 0; c < channels; c++)
    {
        double s = Math.Sin(Math.Tau * f * (c == 0 ? 440 : 997) / rate);
        input[f * channels + c] = (float)Math.Round(s * 8192) / 32768;
    }

    using (var writer = Media.Create(path, rate, channels, kbps))
    {
        writer.Write(input.AsSpan(0, 31 * channels));
        writer.Write(input.AsSpan(31 * channels));
    }

    long bytes = new FileInfo(path).Length;
    Assert(bytes > 32, "empty output");
    if (ext == ".ogg")
    {
        // Check the actual Vorbis identification packet, independently of the decoder.
        // VBR sizes vary with signal complexity and cannot verify nominal bitrate.
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[58];
        stream.ReadExactly(header);
        Assert(header[..4].SequenceEqual("OggS"u8) && header[5] == 2 && header[26] == 1 && header[27] == 30
            && header[28..35].SequenceEqual("\u0001vorbis"u8), "not Ogg Vorbis");
        Assert(header[39] == channels && BinaryPrimitives.ReadInt32LittleEndian(header[40..]) == rate &&
            BinaryPrimitives.ReadInt32LittleEndian(header[48..]) == kbps * 1000, "wrong Ogg Vorbis header parameters");
    }
    else if (kbps != 0)
    {
        double measured = bytes * 8.0 / 2 / 1000;
        Assert(measured > kbps * 0.77 && measured < kbps * 1.24, $"unexpected size {measured:F1} kbps including headers");
    }

    // Must fail even if the caller accidentally passes the source path as destination.
    try { using var invalid = Media.Create(path, rate, channels, kbps); throw new Exception("overwrote a file"); }
    catch (IOException) { Assert(new FileInfo(path).Length == bytes, "existing file was changed"); }

    using var reader = Media.Open(path);
    Assert(reader.Rate == rate && reader.Channels == channels, "wrong decoded format");
    var decoded = new List<float>();
    var buffer = new float[1019 * channels + channels - 1];
    while (reader.Read(buffer) is int n and > 0)
    {
        Assert(n % channels == 0, "incomplete output frame");
        decoded.AddRange(buffer.AsSpan(0, n));
        Assert(decoded.Count < 4 * rate * channels, "unexpected decoded length");
    }
    int frames = decoded.Count / channels;
    if (ext == ".ogg") Assert(frames == 2 * rate && reader.Frames == frames, "inexact Ogg Vorbis duration");
    Assert(Math.Abs(frames - 2 * rate) <= rate * 0.12, $"decoded {frames} frames");
    if (ext == ".flac") Assert(input.SequenceEqual(decoded), $"FLAC PCM mismatch, {frames} frames");

    float peak = decoded.Max(x => Math.Abs(x));
    Assert(peak is > 0.05f and < 1, $"silent or clipped, peak {peak}");
    int[] crossings = new int[channels];
    for (int c = 0; c < channels; c++)
    {
        for (int f = rate / 2; f < rate + rate / 2; f++)
        {
            int i = f * channels + c;
            if (decoded[i] <= 0 && decoded[i + channels] > 0) crossings[c]++;
        }
        int expected = c == 0 ? 440 : 997;
        Assert(Math.Abs(crossings[c] - expected) <= 3, $"expected {expected} Hz, got {crossings[c]}");
    }
    if (rate == 48000 && channels == 2 && kbps is 0 or 128)
        Console.WriteLine($"  {bytes} bytes, metadata {reader.Frames}, decoded {frames} frames, {string.Join("/", crossings)} Hz, peak {peak:F5}");
}

static void Assert(bool condition, string reason)
{
    if (!condition) throw new InvalidDataException(reason);
}
