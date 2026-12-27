[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

namespace LilierAudio.Core;

/// <summary>Interleaved samples. Frames is an estimate for encoded media.</summary>
public interface IAudioSource : IDisposable
{
    int Rate { get; }
    int Channels { get; }
    long Frames { get; }
    int Read(Span<float> samples);
}

public interface IAudioSink : IDisposable
{
    void Write(ReadOnlySpan<float> samples);
}

public static class Files
{
    public static string Commit(string temporary, string desired)
    {
        string stem = Path.Combine(Path.GetDirectoryName(desired) ?? "", Path.GetFileNameWithoutExtension(desired));
        for (int i = 0; ; i++)
        {
            string path = i == 0 ? desired : $"{stem} ({i}){Path.GetExtension(desired)}";
            try { File.Move(temporary, path, false); return path; }
            catch (IOException) when (File.Exists(path) || Directory.Exists(path)) { }
        }
    }
}
