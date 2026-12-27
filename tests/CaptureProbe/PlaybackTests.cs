using System.Diagnostics;
using LilierAudio.Core;

internal static class PlaybackTests
{
    public static int Run()
    {
        using var process = Process.GetCurrentProcess();
        foreach (int rate in new[] { 44100, 48000 })
        {
            foreach (int channels in new[] { 1, 2 })
            {
                using var output = new Playback(rate, channels, CancellationToken.None);
                float[] block = new float[1237 * channels];
                long sent = 0, previous = 0, max = 0;
                var clock = Stopwatch.StartNew();
                for (int i = 0; i < 20; i++)
                {
                    output.Write(block);
                    sent += 1237;
                    long done = output.PlayedFrames;
                    if (done < previous || done > sent) throw new Exception("Unexpected progress");
                    previous = done;
                    max = Math.Max(max, sent - done);
                }
                if (max > 4 * (rate / 50)) throw new Exception("Excessive queue depth");
                output.Drain();
                output.Write(new float[7 * channels]);
                sent += 7;
                output.Drain();
                var elapsed = clock.Elapsed.TotalSeconds;
                if (output.PlayedFrames != sent || elapsed < sent / (double)rate - .1)
                    throw new Exception("Incomplete or premature playback");
                Console.WriteLine($"PASS waveOut {rate}Hz {channels}ch {sent} frames maxQueued={max} elapsed={elapsed:F3}s");
            }
        }
        var data = new float[48000 * 2];
        using (var cancel = new CancellationTokenSource())
        {
            var watch = Stopwatch.StartNew();
            try
            {
                using var output = new Playback(48000, 2, cancel.Token);
                watch.Restart();
                cancel.CancelAfter(150);
                output.Write(data);
                throw new Exception("Expected playback cancellation");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                Console.WriteLine($"PASS cancelled during Write, including release: {watch.ElapsedMilliseconds}ms");
                if (watch.ElapsedMilliseconds > 700) throw new Exception("Slow playback cancellation");
            }
        }
        using (var output = new Playback(48000, 2, CancellationToken.None))
        {
            var worker = Task.Run(() =>
            {
                try { output.Write(data); throw new Exception("Expected interruption by Dispose"); }
                catch (ObjectDisposedException) { }
            });
            Thread.Sleep(80);
            output.Dispose();
            if (!worker.Wait(700)) throw new Exception("Disposed output did not stop");
            Console.WriteLine("PASS concurrent Dispose while writing");
        }
        // Include a warm-up pass before comparing process handle counts.
        int baseline = 0;
        for (int i = 0; i < 32; ++i)
        {
            using (var cancel = new CancellationTokenSource())
            using (var output = new Playback(44100, 2, cancel.Token))
            {
                output.Write(data.AsSpan(0, 2 * 2500));
                cancel.Cancel();
                try { output.Drain(); throw new Exception("Expected drain cancellation"); }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            }
            if (i == 7) { process.Refresh(); baseline = process.HandleCount; }
        }
        process.Refresh();
        if (process.HandleCount - baseline > 8) throw new Exception("Unexpected handle growth");
        Console.WriteLine($"PASS 32 repeated drain cancellations, warm handles={baseline}, final handles={process.HandleCount}");
        EditorPreview();
        return 0;
    }

    private static void EditorPreview()
    {
        string dir = Path.GetFullPath(Path.Combine(".work", "preview-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(dir);
        string input = Path.Combine(dir, "静音选区 空格.wav");
        try
        {
            using (var source = new WaveWriter(input, 48000, 2, 24))
                source.Write(new float[48000 * 2]);
            using var editor = new Editor(input);
            using (var output = new Playback(editor.Rate, editor.Channels, CancellationToken.None))
            {
                double gain = 0;
                var range = new Selection(15, 13579);
                editor.Play(range, new(-6, false, 30, 25), output, CancellationToken.None, false,
                    (db, _) => gain = db);
                if (output.PlayedFrames != range.Length || Math.Abs(gain + 6) > .001)
                    throw new Exception("Editor played wrong range or gain");
                Console.WriteLine($"PASS edited preview, {output.PlayedFrames} frames, gain={gain:F2}");
            }
            using var cancel = new CancellationTokenSource();
            using var loop = new Playback(editor.Rate, editor.Channels, cancel.Token);
            cancel.CancelAfter(480);
            try
            {
                editor.Play(new(150, 3347), new(), loop, cancel.Token, true);
                throw new Exception("Expected seam loop cancellation");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            if (loop.PlayedFrames <= 4 * 3197 || Directory.GetFiles(dir).Length != 1)
                throw new Exception("No seam repetition or extra preview file");
            Console.WriteLine($"PASS cancelled repeated seam, {loop.PlayedFrames} frames completed, no extra files");
        }
        finally { File.Delete(input); Directory.Delete(dir); }
    }
}
