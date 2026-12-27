using LilierAudio.Core;
using System.Reflection;

internal static class ConsumerTests
{
    private delegate void Consume(ReadOnlySpan<float> interleaved);

    // A white-box, hardware-free test. Exercise the actual consumer without
    // constructing a fake COM endpoint or claiming any hardware coverage.
    public static async Task<int> Run()
    {
        const int rate = 48000;
        string dir = Path.GetFullPath(Path.Combine(".work", "consumer-" + Guid.NewGuid().ToString("N")));
        if (Directory.Exists(dir)) throw new IOException("Private test folder collision");
        Directory.CreateDirectory(dir);
        try
        {
            await using var history = new Capture(new("test", "Synthetic", false, rate, 2), false,
                dir, 32, historySeconds: 15);
            var accept = typeof(Capture).GetMethod("Accept", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Consume>(history);
            var pcm = new float[rate * 2];
            for (int i = 0; i < rate; i++)
            {
                pcm[2 * i] = (float)(.75 * Math.Sin(Math.Tau * 1000 * i / rate));
                pcm[2 * i + 1] = (float)(.25 * Math.Sin(Math.Tau * 2000 * i / rate));
            }

            // Evict a leading partial second, so the save has to join two slices.
            accept(new float[rate / 2]);
            for (int i = 0; i < 15; i++) accept(pcm);
            if (Directory.GetFiles(dir).Length != 0 || history.Clipped || history.Bytes != 15 * rate * 2 * 4)
                throw new InvalidDataException("Unexpected history state");
            var meter = history.Meter(800);
            if (Math.Abs(meter.LeftPeak - .75) > 1e-6 || Math.Abs(meter.RightPeak - .25) > 1e-6 ||
                Math.Abs(meter.LeftRms - .75 / Math.Sqrt(2)) > 1e-6 ||
                Math.Abs(meter.RightRms - .25 / Math.Sqrt(2)) > 1e-6 ||
                meter.Left.Any(x => Math.Abs(x - .75) > 1e-6) || meter.Right.Any(x => Math.Abs(x - .25) > 1e-6))
                throw new InvalidDataException("Incorrect stereo peaks or RMS");

            string result = await history.SaveHistoryAsync();
            using var reader = new WaveReader(result);
            if (reader.Frames != 15L * rate || reader.Channels != 2 || !reader.IsFloat)
                throw new InvalidDataException("Wrong snapshot format");
            float[] buffer = new float[4096];
            int n, offset = 0;
            while ((n = reader.Read(buffer)) != 0)
                for (int j = 0; j < n; ++j)
                    if (buffer[j] != pcm[offset++ % pcm.Length])
                        throw new InvalidDataException("Ring wrap corrupted PCM");
            if (offset != 15 * rate * 2) throw new InvalidDataException("Incomplete ring snapshot");

            accept([1.1f, -.01f]);
            if (!history.Clipped) throw new InvalidDataException("Expected clip indication");
            Console.WriteLine($"PASS synthetic only. Exact samples={offset} L/R RMS={meter.LeftRms:F6}/{meter.RightRms:F6}, clipping detected");
            return 0;
        }
        finally
        {
            foreach (string path in Directory.EnumerateFiles(dir)) File.Delete(path);
            Directory.Delete(dir);
        }
    }
}
