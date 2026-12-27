namespace LilierAudio.Core;

public static class AudioLanguage
{
    private static volatile bool _english;

    public static bool English
    {
        get => _english;
        set
        {
            if (_english == value) return;
            _english = value;
            Media.ClearProbeErrors();
        }
    }

    public static string T(string zh, string en) => English ? en : zh;
}
