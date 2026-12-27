using System.Buffers.Binary;
using LilierAudio.Core;

// Hardware-independent regression suite. Generated, private fixtures only.
var root = Directory.CreateTempSubdirectory("Lilier 样本 Δ 🎧 ");
int passed = 0, failed = 0, skipped = 0;
Console.WriteLine($"Windows {Environment.OSVersion.Version} / .NET {Environment.Version} / {(Environment.Is64BitProcess ? "x64" : "x86")}");
try
{
    Test("AudioLanguage refreshes cached codec guidance and preserves device identity", () =>
    {
        bool original = AudioLanguage.English;
        try
        {
            var device = new AudioDevice("endpoint-测试", "", true, 48000, 2);
            foreach (bool english in new[] { true, false, true })
            {
                AudioLanguage.English = english;
                // Three output channels are rejected before any system codec is loaded.
                Require(Media.Bitrates(".mp3", 48000, 3).Length == 0);
                string reason = Media.UnavailableReason(".mp3", 48000, 3);
                Require(reason.Contains(".mp3"));
                Require(reason.Contains(english ? "sample rate" : "采样率"));
                Require(reason.Contains(english ? "channel count" : "声道数"));
                Require(device.Name == (english ? "Audio device" : "音频设备"));
                Require(device.Id == "endpoint-测试" && device.IsDefault);
            }
        }
        finally { AudioLanguage.English = original; }
    });

    foreach (int bits in new[] { 16, 24, 32 })
    {
        Test($"PCM {bits} round trip, checkpoint and exact copy", () =>
        {
            string path = Local($"文件 空格 テスト 🎵 {bits}.wav");
            float[] values = [-1, 0.125f, -0.0625f, -0.75f, 0.5f, 0.875f];
            using (var writer = new WaveWriter(path, 48000, 2, bits))
            {
                writer.Write(values.AsSpan(0, 4));
                writer.Checkpoint();
                writer.Write(values.AsSpan(4));
                Require(writer.Frames == 3 && writer.ClippedSamples == 0);
                Throws<ArgumentException>(() => writer.Write([0]));
            }
            byte[] file = File.ReadAllBytes(path);
            Require(file.Length == 44 + values.Length * bits / 8);
            Require(BitConverter.ToInt32(file, 4) == file.Length - 8);
            Require(BitConverter.ToInt16(file, 20) == (bits == 32 ? 3 : 1));
            Require(BitConverter.ToInt32(file, 28) == 48000 * 2 * bits / 8);
            using var reader = new WaveReader(path);
            Require(reader.Rate == 48000 && reader.Bits == bits && reader.Channels == 2 && reader.Frames == 3);
            Require(reader.IsFloat == (bits == 32));
            float[] samples = new float[6];
            Require(reader.Read(samples) == samples.Length && samples.SequenceEqual(values));
            Require(reader.Read(samples) == 0);
            reader.Seek(1);
            Require(reader.Read(samples.AsSpan(0, 3)) == 2 && samples[0] == values[2] && samples[1] == values[3]);
            Throws<ArgumentOutOfRangeException>(() => reader.Seek(4));
            var copy = ConvertFile(path, new());
            Require(copy.Copied && copy.Path != path && File.ReadAllBytes(copy.Path).SequenceEqual(file));
            var encoded = ConvertFile(path, new(CopyUnchanged: false));
            Require(!encoded.Copied && File.ReadAllBytes(encoded.Path).SequenceEqual(file));
            Require(File.ReadAllBytes(path).SequenceEqual(file));
        });
    }

    Test("24-bit mono odd length padding and checkpoint continuation", () =>
    {
        string path = Local("odd.wav");
        using (var writer = new WaveWriter(path, 44100, 1, 24))
        {
            writer.Write([0.5f]);
            writer.Checkpoint();
            writer.Write([-0.75f, 0.125f]);
        }
        byte[] file = File.ReadAllBytes(path);
        Require(file.Length == 54 && file[^1] == 0 && BitConverter.ToUInt32(file, 40) == 9);
        Require(Read(path).SequenceEqual([0.5f, -0.75f, 0.125f]));
    });

    Test("integer saturation, clipping count and nonfinite samples", () =>
    {
        string path = Local("over.wav");
        using (var writer = new WaveWriter(path, 8000, 1, 16))
        {
            writer.Write([-2, 3, float.NaN, float.PositiveInfinity]);
            Require(writer.ClippedSamples == 2);
        }
        Require(Read(path).SequenceEqual([-1f, 32767 / 32768f, 0f, 0f]));
        var pcm = Save("float-over", [1.5f, -1.5f, 0f]);
        var converted = ConvertFile(pcm, new(Bits: 16));
        Require(converted.Overload == 2 && Read(converted.Path).SequenceEqual([32767 / 32768f, -1f, 0f]));
    });

    Test("unsigned PCM8 with odd JUNK chunk and signed PCM32", () =>
    {
        foreach (int bits in new[] { 8, 32 })
        {
            string path = Local($"pcm-int{bits}.wav");
            using (var writer = new BinaryWriter(File.Create(path)))
            {
                int data = bits / 2;
                writer.Write("RIFF"u8); writer.Write(36 + 10 + data); writer.Write("WAVE"u8);
                writer.Write("JUNK"u8); writer.Write(1); writer.Write((ushort)0);
                writer.Write("fmt "u8); writer.Write(16); writer.Write((ushort)1); writer.Write((ushort)1);
                writer.Write(16000); writer.Write(16000 * bits / 8); writer.Write((ushort)(bits / 8)); writer.Write((ushort)bits);
                writer.Write("data"u8); writer.Write(data);
                if (bits == 8) writer.Write(new byte[] { 0, 64, 128, 192 });
                else foreach (int x in new[] { int.MinValue, -1073741824, 0, 1073741824 }) writer.Write(x);
            }
            Require(Read(path).SequenceEqual([-1f, -0.5f, 0f, 0.5f]));
            var copied = ConvertFile(path, new());
            Require(copied.Copied && File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(copied.Path)));
        }
    });

    Test("WAV recovery with stale sizes, partial frame and occupied destination", () =>
    {
        string path = Local("Lilier-断电.wav.lilier-part");
        float[] expected = [0.5f, -0.75f, 0.25f, 0f];
        using (var w = new WaveWriter(path, 48000, 2, 24))
        {
            w.Write(expected);
            Require(!Capture.Recoverable(root.FullName).Contains(path));
        }
        byte[] file = [.. File.ReadAllBytes(path), 1, 2, 3];
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 36);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(40), 0);
        File.WriteAllBytes(path, file);
        File.WriteAllText(Local("Lilier-断电.wav"), "keep");
        Require(Capture.Recoverable(root.FullName).Contains(path));
        string recovered = Capture.Recover(path);
        Require(!File.Exists(path) && File.ReadAllText(Local("Lilier-断电.wav")) == "keep");
        Require(Read(recovered).SequenceEqual(expected));
        Throws<InvalidDataException>(() => Capture.Recover(recovered));
    });

    Test("truncated, invalid and mislabeled WAV input", () =>
    {
        byte[] valid = File.ReadAllBytes(Save("raw", [0f, 0.125f, -0.25f]));
        var path = Local("bad.wav");
        foreach (int index in new[] { 0, 4, 20, 32, 36, 40 })
        {
            byte[] broken = valid.ToArray();
            broken[index] ^= 255;
            File.WriteAllBytes(path, broken);
            Throws<InvalidDataException>(() => new WaveReader(path).Dispose());
        }
        File.WriteAllBytes(path, valid[..^1]);
        Throws<InvalidDataException>(() => ConvertFile(path, new()));
        File.WriteAllBytes(path, new byte[48]);
        Throws<InvalidDataException>(() => WaveWriter.Recover(path));
        Require(File.ReadAllBytes(path).SequenceEqual(new byte[48]));
        Throws<FileNotFoundException>(() => ConvertFile(Local("missing.wav"), new()));
        Throws<NotSupportedException>(() => ConvertFile(path, new(".mkv")));
    });

    Test("48 kHz stereo to 44.1 kHz mono, duration, frequency and RMS", () =>
    {
        string path = Save("frequency", Sine(48000, 48000, 1000, 0.5, 2), 48000, 2);
        var progress = new List<double>();
        var result = Conversion.Run([path], root.FullName, new(Rate: 44100, Channels: 1, Bits: 24), progress: progress.Add);
        Require(result.Frames == 44100 && result.Rate == 44100 && result.Channels == 1 && !result.Copied);
        Require(progress.Count > 2 && progress.SequenceEqual(progress.Order()) && progress.All(p => p is >= 0 and <= 1));
        var data = Read(result.Path);
        int hz = Crossings(data);
        double rms = Rms(data);
        Console.WriteLine($"  {data.Length} frames, {hz} Hz, RMS {rms:F6}");
        Require(Math.Abs(hz - 1000) <= 1 && Math.Abs(rms - Math.Sqrt(0.125)) < 0.001);
    });

    Test("resample 44.1 to 48 kHz, fractional tail and mono duplication", () =>
    {
        string path = Save("tail", Sine(44100, 44117, 880, 0.3), 44100);
        var result = ConvertFile(path, new(Rate: 48000, Channels: 2));
        Require(result.Frames == (long)Math.Round(44117 * 48000.0 / 44100));
        var data = Read(result.Path);
        for (int i = 0; i < data.Length; i += 2) Require(data[i] == data[i + 1]);
    });

    Test("downsampling rejects out-of-band alias and keeps an in-band sweep", () =>
    {
        var path = Save("alias", Sine(48000, 48000, 18000, 0.5));
        var data = Read(ConvertFile(path, new(Rate: 16000)).Path);
        Require(data.Length == 16000 && Rms(data[100..^100]) < 0.001);
        // 250 Hz to 5250 Hz in 1 s. Compare samples to the analytic phase.
        static float Chirp(double t) => (float)Math.Sin(Math.Tau * (250 * t + 2500 * t * t)) * 0.5f;
        var sweep = Save("sweep", Enumerable.Range(0, 48000).Select(i => Chirp(i / 48000.0)).ToArray());
        var output = Read(ConvertFile(sweep, new(Rate: 16000)).Path);
        double error = Enumerable.Range(100, 15800).Max(i => Math.Abs(output[i] - Chirp(i / 16000.0)));
        Console.WriteLine($"  sweep max error {error:F7}");
        Require(error < 0.001);
    });

    Test("stereo cancellation and mixed-rate join", () =>
    {
        var inverse = Save("pan", [0.25f, -0.25f, -0.125f, 0.125f], 48000, 2);
        var mono = Save("mono", [0.5f, 0.375f, -0.5f], 24000);
        Require(Read(ConvertFile(inverse, new(Channels: 1)).Path).SequenceEqual([0f, 0f]));
        Throws<InvalidDataException>(() => Conversion.Run([inverse, mono], root.FullName, new()));
        var joined = Conversion.Run([inverse, mono], root.FullName, new(Rate: 48000, Channels: 1));
        Require(joined.Frames == 8 && Read(joined.Path)[2] > 0.4f);
        var exact = Conversion.Run([mono, mono], root.FullName, new());
        Require(Read(exact.Path).SequenceEqual(Read(mono).Concat(Read(mono))));
    });

    Test("copy and conversion cancellation leave no partial output", () =>
    {
        var source = Save("cancel", Sine(48000, 96000, 440, 0.25));
        foreach (bool copy in new[] { true, false })
        {
            var before = Directory.GetFiles(root.FullName);
            using var cts = new CancellationTokenSource();
            Throws<OperationCanceledException>(() => Conversion.Run([source], root.FullName, new(CopyUnchanged: copy),
                cts.Token, _ => cts.Cancel()));
            Require(cts.IsCancellationRequested && before.Order().SequenceEqual(Directory.GetFiles(root.FullName).Order()));
        }
    });

    Test("atomic same-name commit from multiple jobs", () =>
    {
        string desired = Local("busy.wav");
        Directory.CreateDirectory(desired);
        try
        {
            var outputs = Enumerable.Range(0, 8).AsParallel().Select(i =>
            {
                string tmp = Local($"busy-{i}.tmp");
                File.WriteAllText(tmp, i.ToString());
                return Files.Commit(tmp, desired);
            }).ToArray();
            Require(outputs.Distinct().Count() == 8);
            Require(outputs.Select(path => int.Parse(File.ReadAllText(path))).Order().SequenceEqual(Enumerable.Range(0, 8)));
        }
        finally { Directory.Delete(desired); }
    });

    Test("destination blocked by existing file leaves source intact", () =>
    {
        var source = Save("no-folder", [0.375f]);
        byte[] data = File.ReadAllBytes(source);
        Throws<IOException>(() => Conversion.Run([source], source, new()));
        Require(File.ReadAllBytes(source).SequenceEqual(data));
        Throws<IOException>(() => new WaveWriter(source, 48000, 1, 16).Dispose());
        Require(File.ReadAllBytes(source).SequenceEqual(data));
    });

    Test("silence threshold, both channels, padding and waveform bins", () =>
    {
        float[] impulse = new float[96000];
        impulse[2 * 1234 + 1] = -0.125f;
        impulse[2 * 44444] = 0.75f;
        string source = Save("edges", impulse, 48000, 2);
        using var editor = new Editor(source);
        Require(editor.Peak == 0.75 && editor.Peaks[0].Max() == 0.75f && editor.Peaks[1].Max() == 0.125f);
        Require(editor.Detect(-20, 0) == new Selection(1234, 44445));
        Require(editor.Detect(-20, 10) == new Selection(754, 44925));
        Require(editor.Detect(-10, 0) == new Selection(44444, 44445));
        Require(editor.Detect(-20, 5000) == editor.All);
        Require(editor.Detect(0, 0) is null);
        Throws<ArgumentOutOfRangeException>(() => editor.Detect(-121, 0));
        Throws<ArgumentOutOfRangeException>(() => editor.Detect(double.NaN, 0));
        Throws<ArgumentOutOfRangeException>(() => editor.Detect(-20, -1));
    });

    Test("silence detection and normalization on empty-sounding signal", () =>
    {
        using var editor = new Editor(Save("silence", new float[8193]));
        Require(editor.Detect(-100, 5) is null && editor.Peak == 0);
        var output = editor.Render(editor.All, new(Normalize: true), Local("mute.wav"), 24);
        Require(double.IsFinite(output.GainDb) && Read(output.Path).All(x => x == 0));
    });

    Test("frame exact crop, non-destructive export and split", () =>
    {
        float[] original = Sine(48000, 10001, 880, 0.75, 2);
        string path = Save("crop", original, 48000, 2);
        using var editor = new Editor(path);
        foreach (var invalid in new[] { new Selection(-1, 1), new(0, 0), new(5, 2), new(0, editor.Frames + 1) })
            Throws<ArgumentException>(() => editor.Render(invalid, new(), path, 32));
        var one = editor.Render(new(editor.Frames - 1, editor.Frames), new(), path, 32);
        Require(one.Path != path && one.Frames == 1 && Read(one.Path).SequenceEqual(original[^2..]));
        var left = editor.Render(new(0, 8193), new(), path, 32);
        var right = editor.Render(new(8193, editor.Frames), new(), path, 32);
        Require(Read(left.Path).Concat(Read(right.Path)).SequenceEqual(original));
        Require(Read(path).SequenceEqual(original));
    });

    Test("gain in dB and protected peak balance", () =>
    {
        using var editor = new Editor(Save("balance", [0.25f, -0.5f, 0.5f, -0.75f], 48000, 2));
        var down = editor.Render(editor.All, new(GainDb: -6.020599913), Local("down.wav"), 32);
        Require(!down.Protected && Math.Abs(Read(down.Path)[3] + 0.375) < 0.00001);
        var hot = editor.Render(editor.All, new(GainDb: 24), Local("protect.wav"), 32);
        var protectedSamples = Read(hot.Path);
        Require(hot.Protected && hot.GainDb < 24 && protectedSamples.Max(Math.Abs) < 1);
        Require(Math.Abs(protectedSamples[0] * 2 + protectedSamples[1]) < 0.00001);
        Throws<ArgumentOutOfRangeException>(() => editor.Render(editor.All, new(double.NaN), Local("nan.wav"), 32));
    });

    Test("selection normalization at -1 dBFS and fade endpoints", () =>
    {
        using var editor = new Editor(Save("fade", [1f, .. Enumerable.Repeat(0.125f, 10000), 1f], 10000));
        var result = editor.Render(new(1, 10001), new(Normalize: true, FadeInMs: 100, FadeOutMs: 200), Local("faded.wav"), 32);
        var data = Read(result.Path);
        double target = Math.Pow(10, -0.05);
        Require(data.Length == 10000 && data[0] == 0 && data[^1] == 0);
        Require(Math.Abs(data[999] - target) < 1e-6 && Math.Abs(data[8000] - target) < 1e-6);
        Require(Math.Abs(data[500] - target * 500 / 999) < 1e-6);
        Require(Math.Abs(data[9000] - target * 999 / 1999) < 1e-6);
    });

    Test("loop audition emits tail then head", () =>
    {
        float[] wave = Enumerable.Range(0, 50000).Select(i => i / 100000f).ToArray();
        using var editor = new Editor(Save("loop", wave, 10000));
        var result = editor.Render(editor.All, new(), Local("seam.wav"), 32, seam: true);
        Require(result.Frames == 40000 && Read(result.Path).SequenceEqual(wave[^20000..].Concat(wave[..20000])));
        var progress = new List<double>();
        var tiny = editor.Render(new(0, 1024), new(), Local("tiny.wav"), 32, seam: true, progress: progress.Add);
        Require(tiny.Frames == 2048 && progress.Count > 0 && progress.All(x => x is > 0 and <= 1) && progress[^1] == 1);
    });

    Test("cancel editor analysis and render", () =>
    {
        string path = Save("stop", new float[16384]);
        using var cancel = new CancellationTokenSource();
        using var editor = new Editor(path);
        Throws<OperationCanceledException>(() => editor.Render(editor.All, new(), Local("interrupted.wav"), 16,
            cancel.Token, progress: _ => cancel.Cancel()));
        Require(!File.Exists(Local("interrupted.wav")));
        Throws<OperationCanceledException>(() => editor.Detect(-60, 0, cancel.Token));
        Throws<OperationCanceledException>(() => new Editor(path, cancel.Token).Dispose());
    });

    foreach (string ext in new[] { ".mp3", ".m4a", ".aac", ".flac", ".ogg" })
    {
        var rates = Media.Bitrates(ext, 48000, 2);
        if (rates.Length == 0)
        {
            if (ext == ".ogg") throw new InvalidOperationException(Media.UnavailableReason(ext, 48000, 2));
            Console.WriteLine($"SKIP {ext} {Media.UnavailableReason(ext, 48000, 2)}");
            skipped++;
            continue;
        }
        Test($"{ext} encode, decode, direct copy, edit and cancel", () =>
        {
            int kbps = rates.Contains(128) ? 128 : rates[0];
            string source = Save("测试 " + ext[1..], Sine(48000, 48000, 440, 0.25, 2), 48000, 2, 16);
            var target = new ExportOptions(ext, Kbps: kbps);
            var encoded = ConvertFile(source, target);
            Require(!encoded.Copied && File.Exists(encoded.Path));
            var disguised = Local("mislabeled" + ext);
            File.Copy(source, disguised);
            // The system may reject mislabeled input before conversion.
            bool readable = false;
            try { using var probe = Conversion.Open(disguised); readable = true; }
            catch (IOException e) when ((uint)e.HResult == 0xC00D36C4)
            { Console.WriteLine($"  {ext} mislabeled input rejected by container parser"); }
            catch (InvalidDataException) when (ext == ".ogg") { }
            if (readable) Require(!ConvertFile(disguised, new(ext)).Copied);
            var copy = ConvertFile(encoded.Path, new(ext));
            Require(copy.Copied && File.ReadAllBytes(copy.Path).SequenceEqual(File.ReadAllBytes(encoded.Path)));
            var decoded = ConvertFile(encoded.Path, new(Bits: 16));
            var samples = Read(decoded.Path);
            Require(decoded.Rate == 48000 && decoded.Channels == 2 && Math.Abs(decoded.Frames - 48000) < 4800);
            // Measure the steady signal, excluding codec priming and trailing
            // padding. Tiny ringing around silence can create zero crossings.
            var middle = Enumerable.Range(12000, 24000).Select(i => samples[2 * i]).ToArray();
            int hz = Crossings(middle) * 2;
            Console.WriteLine($"  {ext} {decoded.Frames} frames, {hz} Hz, peak {samples.Max(Math.Abs):F6}");
            Require(Math.Abs(hz - 440) <= 2 && samples.Max(Math.Abs) is > 0.05f and < 1);
            if (ext == ".flac") Require(samples.SequenceEqual(Read(source)));
            using var editor = new Editor(encoded.Path);
            Require(editor.Frames == decoded.Frames);
            var excerpt = editor.Render(new(5000, 6000), new(), Local("excerpt.wav"), 16);
            Require(Read(excerpt.Path).Length == 2000);
            // Some Windows encoders produce no complete packet for a very
            // short clip. Either a validated output or a clean failure is safe.
            string tiny = Save("tiny-" + ext[1..], [0.25f, 0f, 0f, -0.25f, 0f, 0f, 0f, 0f], 48000, 2, 16);
            byte[] original = File.ReadAllBytes(tiny);
            try
            {
                var shortResult = ConvertFile(tiny, target);
                using var shortAudio = Conversion.Open(shortResult.Path);
                Require(shortAudio.Read(new float[16]) > 0);
            }
            catch (IOException e) when ((uint)e.HResult is 0xC00D36C4 or 0xC00D4A44)
            {
                Require(!File.Exists(Path.ChangeExtension(tiny, ext)));
                Console.WriteLine($"  {ext} unsafe short output rejected before commit");
            }
            Require(File.ReadAllBytes(tiny).SequenceEqual(original));
            using var cts = new CancellationTokenSource();
            Throws<OperationCanceledException>(() => Conversion.Run([source], root.FullName, target, cts.Token, _ => cts.Cancel()));
        });
    }
    Test("OGG transcode, resample, mono downmix and exact frame counts", () =>
    {
        var input = Save("小音效 🎙", Sine(48000, 24000, 900, 0.25, 2), 48000, 2);
        var single = ConvertFile(input, new(".ogg", 44100, 1));
        Require(single.Frames == 22050 && single.Kbps > 0 && single.Bits == 0 && !single.Copied);
        var stereo = ConvertFile(single.Path, new(".OGG", 48000, 2, Kbps: 128));
        Require(stereo.Frames == 24000 && stereo.Kbps == 128 && !stereo.Copied);
        var back = ConvertFile(stereo.Path, new());
        Require(back.Rate == 48000 && back.Channels == 2 && back.Frames == 24000);
        foreach (int n in new[] { 1, 4, 1024, 4097 })
        {
            var tiny = Save("极短 " + n, Sine(44100, n, 440, .25), 44100);
            var ogg = ConvertFile(tiny, new(".ogg"));
            Require(ConvertFile(ogg.Path, new()).Frames == n);
        }
    });
    Test("OGG refuses damaged or chained audio before direct copy or decoding", () =>
    {
        var input = Save("损坏测试", Sine(48000, 48000 * 8, 440, 0.25, 2), 48000, 2);
        var encoded = ConvertFile(input, new(".ogg"));
        var good = File.ReadAllBytes(encoded.Path);
        var damaged = good.ToArray();
        damaged[damaged.Length / 2] ^= 1;
        foreach (var bytes in new byte[][] { good[..^1], damaged, [.. good, .. good] })
        {
            string bad = Local("损坏.ogg");
            File.WriteAllBytes(bad, bytes);
            Throws<InvalidDataException>(() => ConvertFile(bad, new(".ogg")));
            Throws<InvalidDataException>(() => ConvertFile(bad, new()));
            Require(File.ReadAllBytes(bad).SequenceEqual(bytes));
            Require(!File.Exists(Local("损坏 (1).ogg")) && !File.Exists(Local("损坏.wav")));
        }
    });
    Test("unmodified editor export preserves IEEE float headroom and exact bytes", () =>
    {
        string path = Save("super-unity", [0f, 1.25f, -1.125f, float.Epsilon, .25f]);
        byte[] original = File.ReadAllBytes(path);
        using var editor = new Editor(path);
        var copy = editor.Render(editor.All, new(), path, 32);
        Require(copy.Path != path && !copy.Protected && copy.GainDb == 0);
        Require(File.ReadAllBytes(copy.Path).SequenceEqual(original));
        Require(File.ReadAllBytes(path).SequenceEqual(original));
    });
    Test("temporary files removed after failure and cancellation", () =>
        Require(!Directory.EnumerateFiles(root.FullName).Any(p => Path.GetFileName(p).StartsWith(".lilier-", StringComparison.Ordinal))));
}
finally
{
    foreach (var file in root.EnumerateFiles()) file.Delete();
    root.Delete();
}
Console.WriteLine($"PASS {passed}, FAIL {failed}, SKIP {skipped}");
return failed == 0 ? 0 : 1;

void Test(string name, Action action)
{
    try { action(); Console.WriteLine("PASS " + name); passed++; }
    catch (Exception e)
    {
        Console.Error.WriteLine($"FAIL {name} [{e.GetType().Name}] {e.Message}{Environment.NewLine}{e.StackTrace}");
        failed++;
    }
}
string Local(string name) => Path.Combine(root.FullName, name);
ExportResult ConvertFile(string path, ExportOptions options) => Conversion.Run([path], root.FullName, options);
string Save(string name, float[] data, int rate = 48000, int channels = 1, int bits = 32)
{
    string path = Local(name + ".wav");
    using var writer = new WaveWriter(path, rate, channels, bits);
    writer.Write(data);
    return path;
}
static float[] Read(string path)
{
    using var reader = new WaveReader(path);
    var data = new float[reader.Frames * reader.Channels];
    int i = 0, n;
    while ((n = reader.Read(data.AsSpan(i))) > 0) i += n;
    Require(i == data.Length);
    return data;
}
static float[] Sine(int rate, int frames, double hz, double amplitude, int channels = 1) =>
    Enumerable.Range(0, frames * channels).Select(i => (float)(Math.Sin(Math.Tau * (i / channels) * hz / rate) * amplitude)).ToArray();
static double Rms(float[] samples) => Math.Sqrt(samples.Average(x => (double)x * x));
static int Crossings(float[] samples)
{
    int count = 0;
    for (int i = 1; i < samples.Length; i++) if (samples[i - 1] <= 0 && samples[i] > 0) count++;
    return count;
}
static void Require(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expression = null)
{
    if (!ok) throw new InvalidOperationException(expression);
}
static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException("Expected " + typeof(T).Name);
}
