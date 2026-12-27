using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using LilierAudio.Core;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.FirstOrDefault() == "--synthetic") return await ConsumerTests.Run();
if (args.FirstOrDefault() == "--playback") return PlaybackTests.Run();
var render = Capture.Devices(false);
var mic = Capture.Devices(true);
Console.WriteLine($"Render={render.Count} Microphone={mic.Count} OS={Environment.OSVersion.Version} runtime={Environment.Version}");
var mode = args.FirstOrDefault() ?? "--devices";
bool Bluetooth(AudioDevice d) => d.Name.Contains("蓝牙") || d.Name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase);
bool Usb(AudioDevice d) => d.Name.Contains("USB", StringComparison.OrdinalIgnoreCase);
Console.WriteLine($"Labeled USB={render.Count(Usb)} Bluetooth={render.Count(Bluetooth)}");
var device = mode switch
{
    "--input-metadata" => mic.FirstOrDefault(d => d.IsDefault),
    "--specific" => render.FirstOrDefault(d => !d.IsDefault && !Bluetooth(d)),
    "--usb" => render.FirstOrDefault(Usb),
    "--bluetooth" => render.FirstOrDefault(Bluetooth),
    _ => render.FirstOrDefault(d => d.IsDefault)
};
if (device == null) { Console.WriteLine("SKIP Requested endpoint not identified"); return 2; }
Console.WriteLine($"Default={device.IsDefault} format={device.Rate} Hz {device.Channels} ch");
if (args.Length < 1 || args[0] == "--devices") return 0;
if (mode == "--input-metadata")
{
    // Input packet counts only. No access to pointed-to sample data. The memory
    // ring only receives zeros, there is no history save or recording file.
    string unused = Path.GetFullPath(Path.Combine(".work", "probe-" + Guid.NewGuid().ToString("N")));
    await using var input = new Capture(device, true, unused, 32,
        followDefault: true, historySeconds: 15, privacySilence: true);
    try { await input.StartAsync(); }
    catch (InvalidOperationException e)
    {
        Console.WriteLine("Input metadata unavailable: " + e.Message);
        return 1;
    }
    var timer = Stopwatch.StartNew();
    await Task.Delay(2000);
    await input.StopAsync();
    timer.Stop();
    Console.WriteLine($"Input metadata only. elapsed={timer.Elapsed.TotalSeconds:F3}s packetFrames={input.PacketFrames} " +
        $"padding={input.SilentFrames} dropped={input.DroppedFrames} discontinuity={input.Discontinuities}");
    if (input.Error != null || input.PacketFrames < device.Rate || input.DroppedFrames > 0 ||
        input.OutputFiles.Count != 0 || Directory.Exists(unused))
    {
        Console.WriteLine(input.Error ?? "FAILED input metadata check");
        return 1;
    }
    Console.WriteLine("PASS input metadata only. No samples read or files saved.");
    return 0;
}
if (mode is not ("--stress" or "--tone" or "--history" or "--cancel" or "--idle" or "--specific" or
    "--usb" or "--bluetooth" or "--recover" or "--interrupt" or "--faults" or "--segments" or "--paused" or
    "--overflow" or "--io-error"))
    throw new ArgumentException("Unknown test option");
bool stress = mode == "--stress", tone = mode == "--tone", history = mode == "--history";
bool cancel = mode == "--cancel", idle = mode is "--idle" or "--specific" or "--usb" or "--bluetooth";
bool split = cancel || mode == "--segments", paused = mode == "--paused";
int duration = stress ? int.Parse(args[1]) : history ? 17 : 3;
string token = (mode == "--interrupt" ? Guid.ParseExact(args[1], "N") : Guid.NewGuid()).ToString("N");
var dir = Path.GetFullPath(Path.Combine(".work", "probe-" + token));
if (mode == "--interrupt")
{
    // The parent supplies a newly created empty directory, and performs cleanup.
    if (!Directory.Exists(dir) || Directory.EnumerateFileSystemEntries(dir).Any()) return 1;
    await using var crash = new Capture(device, false, dir, 16, privacySilence: true);
    await crash.StartAsync();
    await Task.Delay(2450);
    Environment.Exit(42); // Intentional abrupt termination with no Dispose, only in this child.
}
if (Directory.Exists(dir)) throw new IOException("Private test folder collision");
Directory.CreateDirectory(dir);
bool playing = false;
try
{
    if (mode == "--recover")
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(typeof(Program).Assembly.Location);
        info.ArgumentList.Add("--interrupt");
        info.ArgumentList.Add(token);
        using var child = Process.Start(info)!;
        await child.WaitForExitAsync();
        if (child.ExitCode != 42) throw new Exception("Child did not exit at expected checkpoint");
        string partial = Capture.Recoverable(dir).Single();
        long header;
        using (var check = new WaveReader(partial)) header = check.Frames;
        string original = partial[..^".lilier-part".Length];
        File.WriteAllText(original, "collision");
        string restored = Capture.Recover(partial);
        using var reader = new WaveReader(restored);
        if (reader.Frames < reader.Rate * 1.95 || reader.Frames < header || reader.Bits != 16 ||
            File.ReadAllText(original) != "collision" || Capture.Recoverable(dir).Any())
            throw new Exception("Recovery or collision failure");
        Console.WriteLine($"PASS checkpoint={header} recovered={reader.Frames} preservedCollision=true");
        return 0;
    }
    if (mode == "--faults")
    {
        async Task ExpectFailure(Capture test)
        {
            await using var dispose = test;
            try { await test.StartAsync(); }
            catch (InvalidOperationException) when (test.Error != null)
            {
                Console.WriteLine($"Expected rejection: {test.Error}");
                return;
            }
            throw new Exception("Capture unexpectedly started");
        }
        string blocker = Path.Combine(dir, "未授权 空间");
        File.WriteAllText(blocker, "not a folder");
        await ExpectFailure(new Capture(device, false, blocker, 24, privacySilence: true));
        await ExpectFailure(new Capture(device with { Id = "invalid" }, false, dir, 24, privacySilence: true));
        if (render.FirstOrDefault(d => !d.IsDefault) is { } another)
            await ExpectFailure(new Capture(another, false, dir, 24, followDefault: true, privacySilence: true));
        else Console.WriteLine("SKIP No secondary device for default mismatch");
        try
        {
            _ = new Capture(device with { Rate = 384000 }, false, dir, 32, historySeconds: 300, privacySilence: true);
            throw new Exception("History cap was not enforced");
        }
        catch (InvalidOperationException) { Console.WriteLine("History cap enforced"); }
        if (Directory.GetFiles(dir).Length != 1 || File.ReadAllText(blocker) != "not a folder")
            throw new Exception("Unexpected file changes");
        Console.WriteLine("PASS faults");
        return 0;
    }
    if (!idle)
    {
        var signal = Path.Combine(dir, "信号 probe.wav");
        using (var wave = new WaveWriter(signal, 48000, 2, 16))
        {
            float[] samples = new float[48000 * 2];
            if (tone)
                for (int i = 0; i < 48000; i++)
                {
                    samples[2 * i] = (float)(.005 * Math.Sin(Math.Tau * 997 * i / 48000));
                    samples[2 * i + 1] = (float)(.005 * Math.Sin(Math.Tau * 1499 * i / 48000));
                }
            for (int i = 0; i < 4; ++i) wave.Write(samples);
        }
        playing = PlaySound(signal, IntPtr.Zero, 0x20000 | 1 | 2 | 8);
        if (!playing) throw new InvalidOperationException("Cannot play generated test signal");
        await Task.Delay(150);
    }
    using var self = Process.GetCurrentProcess();
    var cpuStart = self.TotalProcessorTime;
    var capture = new Capture(device, false, dir, stress ? 32 : 24,
        followDefault: !idle, historySeconds: history ? 15 : 0, privacySilence: !tone)
        { SegmentLimitBytes = split ? 65536 : 3_800_000_000L };
    await using var cleanup = capture;
    await capture.StartAsync();
    var watch = Stopwatch.StartNew();
    Console.WriteLine($"Started={DateTime.UtcNow:O} mode={args[0]} scrub={!tone}");
    if (mode == "--overflow")
    {
        // Injection belongs exclusively in the probe. Simulate a consumer stall
        // at its metering step without delaying the capture thread or the OS.
        object gate = typeof(Capture).GetField("_levels",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(capture)!;
        lock (gate)
        {
            if (!SpinWait.SpinUntil(() => capture.DroppedFrames > 0 || capture.Error != null, TimeSpan.FromSeconds(8)))
                throw new Exception("Stall did not trigger overflow");
        }
        await capture.Completion.WaitAsync(TimeSpan.FromSeconds(8));
        using var check = new WaveReader(capture.OutputFiles.Single());
        if (capture.DroppedFrames <= 0 || capture.Error?.Contains("溢出") != true ||
            check.Frames != capture.Frames || check.Frames <= 0)
            throw new Exception("Unreported loss or incomplete queue drain");
        Console.WriteLine($"PASS overflow reported dropped={capture.DroppedFrames} saved={check.Frames}");
        return 0;
    }
    if (mode == "--io-error")
    {
        // A lock in this test file causes an actual OS write failure beyond
        // two seconds of good data. No machine settings or quotas are changed.
        string partial = Directory.EnumerateFiles(dir, "*.lilier-part").Single();
        long offset = 44L + 2 * device.Rate * device.Channels * 3;
        using (var obstacle = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            obstacle.Lock(offset, 8 * 1024 * 1024);
            try { await capture.Completion.WaitAsync(TimeSpan.FromSeconds(8)); }
            finally { obstacle.Unlock(offset, 8 * 1024 * 1024); }
        }
        if (capture.Error == null || capture.OutputFiles.Count != 0 || Capture.Recoverable(dir).Single() != partial)
            throw new Exception("Write failure not reported or partial recording not retained");
        using var recovered = new WaveReader(Capture.Recover(partial));
        if (recovered.Frames < device.Rate) throw new Exception("Earlier audio lost");
        Console.WriteLine($"PASS expected failure {capture.Error} recovered={recovered.Frames}");
        return 0;
    }
    if (tone || paused)
    {
        await Task.Delay(850);
        capture.Pause(true);
        await Task.Delay(700);
        if (!paused) capture.Pause(false);
    }
    void Log()
    {
        self.Refresh();
        double cpu = (self.TotalProcessorTime - cpuStart).TotalSeconds;
        double seconds = watch.Elapsed.TotalSeconds;
        Console.WriteLine($"elapsed={seconds:F3}s audio={capture.Seconds:F4}s output={capture.Frames} packets={capture.PacketFrames} " +
            $"padding={capture.SilentFrames} dropped={capture.DroppedFrames} discontinuity={capture.Discontinuities} " +
            $"WS={self.WorkingSet64 / 1048576.0:F2}MiB peakWS={self.PeakWorkingSet64 / 1048576.0:F2}MiB " +
            $"CPU={cpu:F3}s singleCore={100 * cpu / seconds:F3}%");
    }
    int next = 1;
    while (watch.Elapsed.TotalSeconds < duration && !capture.Completion.IsCompleted)
    {
        await Task.Delay(50);
        _ = capture.Meter();
        if (watch.Elapsed.TotalSeconds >= next)
        {
            Log();
            next = next == 1 ? 60 : next + 60;
        }
    }
    if (history && Directory.GetFiles(dir).Length != 1) throw new Exception("Unwanted history write");
    if (split && (Directory.GetFiles(dir, "*.lilier-part").Length < 2 || Capture.Recoverable(dir).Any()))
        throw new Exception("Incorrect staging or exposed live temporary files");
    string? saved = history ? await capture.SaveHistoryAsync() : null;
    await capture.StopAsync(cancel);
    watch.Stop();
    Log();
    if (capture.Error != null) { Console.WriteLine("FAIL " + capture.Error); return 1; }
    if (cancel)
    {
        if (capture.OutputFiles.Count != 0 || Directory.GetFiles(dir).Length != 1)
            throw new Exception("Cancelled recording left files");
        Console.WriteLine("PASS cancelled");
        return 0;
    }
    var outputs = saved != null ? new[] { saved } : capture.OutputFiles;
    if (split && outputs.Count < 2 || Directory.GetFiles(dir, "*.lilier-part").Length != 0)
        throw new Exception("Incorrect segment count or incomplete output");
    long frames = 0;
    foreach (var file in outputs)
    {
        using var reader = new WaveReader(file);
        Console.WriteLine($"Read-back {reader.Rate} Hz {reader.Channels} ch {reader.Bits} bit {reader.Frames} frames");
        if (reader.Rate != device.Rate || reader.Channels != device.Channels || reader.Bits != (stress ? 32 : 24))
            throw new Exception("Format mismatch");
        frames += reader.Frames;
        float[] buffer = new float[8192];
        int count;
        long offset = 0;
        double[] sin = new double[2], cos = new double[2];
        float peak = 0;
        while ((count = reader.Read(buffer)) != 0)
        {
            if (!tone && buffer.AsSpan(0, count).ContainsAnyExcept(0f)) throw new Exception("Expected silence");
            if (tone)
                for (int i = 0; i < count; i++, offset++)
                {
                    int c = (int)(offset % reader.Channels);
                    double phase = Math.Tau * (c == 0 ? 997 : 1499) * (offset / reader.Channels) / reader.Rate;
                    sin[c] += buffer[i] * Math.Sin(phase);
                    cos[c] += buffer[i] * Math.Cos(phase);
                    peak = Math.Max(peak, Math.Abs(buffer[i]));
                }
        }
        if (tone)
        {
            for (int c = 0; c < reader.Channels; c++)
            {
                double level = Math.Sqrt(sin[c] * sin[c] + cos[c] * cos[c]) * 2 / reader.Frames;
                Console.WriteLine($"Generated tone ch={c + 1} frequency={(c == 0 ? 997 : 1499)} Hz amplitude={level:F7} peak={peak:F7}");
                if (level < 0.000005 || peak >= 1) throw new Exception("Expected tone missing or clipped");
            }
        }
    }
    double expected = history ? 15 : paused ? 0.85 : watch.Elapsed.TotalSeconds - (tone ? 0.7 : 0);
    double diff = frames / (double)device.Rate - expected;
    Console.WriteLine($"delta={diff:F6}s clips={capture.Clipped} total={frames}");
    if (!history && frames != capture.Frames || Math.Abs(diff) > Math.Max(0.12, duration * 0.0003) ||
        capture.DroppedFrames != 0 || capture.Clipped || !idle && capture.PacketFrames == 0) return 1;
    Console.WriteLine("PASS");
    return 0;
}
finally
{
    if (playing) PlaySound(null, IntPtr.Zero, 0);
    foreach (var f in Directory.EnumerateFiles(dir)) File.Delete(f);
    Directory.Delete(dir);
}

[DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)]
static extern bool PlaySound(string? name, IntPtr module, int flags);
