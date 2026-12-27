global using static LilierAudio.Core.AudioLanguage;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("WindowProbe")]
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

namespace LilierAudio.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // WPF clears MainWindow before raising Closed. Let it terminate on the
        // active primary window throughout startup, including an early Alt+F4.
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        try
        {
            var settings = Preferences.Read();
            ApplyLanguage(settings.LanguageCode);
            var splash = new SplashWindow();
            MainWindow = splash;
            splash.Show();
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            if (!splash.IsVisible) return;
            var minimum = Task.Delay(1350);
            var limit = Task.Delay(2000);
            var studio = new MainWindow(settings);
            splash.SetStatus(T("正在检测音频设备和编码器…", "Checking devices and codecs…"));
            var initialization = studio.PrepareAudioAsync();
            // A slow endpoint or codec can continue probing inside the workspace.
            await Task.WhenAny(initialization, limit);
            if (initialization.IsCompletedSuccessfully) splash.SetStatus(T("正在打开录音工作区…", "Opening the recorder…"));
            await minimum;
            if (!splash.IsVisible) return;
            MainWindow = studio;
            studio.Show();
            splash.Close();
        }
        catch (OperationCanceledException) when (Dispatcher.HasShutdownStarted) { }
        catch (Exception ex)
        {
            Fault("startup", ex);
            MessageBox.Show(T("无法启动 Lilier Audio。请确认便携包已完整解压。",
                "Lilier Audio could not start. Make sure you extracted the entire ZIP file."), "Lilier Audio",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    internal static readonly string Data = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "LilierAudio");

    internal static ResourceDictionary Strings(string name) => new()
    {
        Source = new Uri($"/LilierAudio;component/Resources/{name}.xaml", UriKind.Relative)
    };

    internal static void ApplyLanguage(string code)
    {
        code = code == "en-US" ? "en-US" : "zh-CN";
        var dictionaries = Current.Resources.MergedDictionaries;
        var previous = dictionaries.FirstOrDefault(d =>
            d.Source?.OriginalString.EndsWith("Resources/zh-CN.xaml", StringComparison.OrdinalIgnoreCase) == true ||
            d.Source?.OriginalString.EndsWith("Resources/en-US.xaml", StringComparison.OrdinalIgnoreCase) == true);
        if (previous?.Source?.OriginalString.EndsWith($"/{code}.xaml", StringComparison.OrdinalIgnoreCase) == true)
        {
            English = code == "en-US";
            return;
        }
        var strings = Strings(code);
        English = code == "en-US";
        if (previous == null) dictionaries.Add(strings);
        else dictionaries[dictionaries.IndexOf(previous)] = strings;
    }

    internal static void Fault(string context, Exception e)
    {
        // No exception message or stack here: both may contain user paths.
        try
        {
            Directory.CreateDirectory(Data);
            string log = Path.Combine(Data, "errors.log");
            if (File.Exists(log) && new FileInfo(log).Length > 256 * 1024) File.Move(log, log + ".old", true);
            File.AppendAllText(log, $"{DateTimeOffset.Now:u} {context} {e.GetType().Name} 0x{e.HResult:X8}\n");
        }
        catch (Exception) { /* Logging must never block recovery. */ }
    }

    internal static void Theme(int id)
    {
        string[] keys = ["Base", "Surface", "Line", "Field", "Accent", "Focus", "Hover", "Muted"];
        string[] colors = id == 1
            ? ["#090A0D","#17181F","#343541","#101116","#9CC4FF","#253654","#2A3346","#A9B3C5"]
            : ["#0B1018","#121B27","#263445","#0D1520","#6DD8FF","#18374B","#22364B","#97AAC2"];
        for (int i = 0; i < keys.Length; i++)
            Current.Resources[keys[i]] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
    }
}

internal sealed class Preferences
{
    public string DirectoryPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic, Environment.SpecialFolderOption.DoNotVerify), "Lilier Audio");
    public string DefaultFormat { get; set; } = ".wav";
    public int Depth { get; set; } = 1;
    public int Theme { get; set; }
    public string LanguageCode { get; set; } = "zh-CN";
    public bool GlobalKeys { get; set; }
    public bool Remember { get; set; }
    public List<string> Recent { get; set; } = [];

    static string Location => Path.Combine(App.Data, "settings.json");
    public static Preferences Read() => ReadFrom(Location);

    internal static Preferences ReadFrom(string file)
    {
        try
        {
            if (File.Exists(file) && new FileInfo(file).Length < 524288 &&
                JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file)) is { } p)
            {
                if (!Path.IsPathFullyQualified(p.DirectoryPath)) return new();
                if (p.DefaultFormat is not (".mp3" or ".m4a" or ".aac" or ".flac" or ".ogg" or ".wav")) p.DefaultFormat = ".wav";
                p.Depth = Math.Clamp(p.Depth, 0, 2);
                p.Theme = Math.Clamp(p.Theme, 0, 1);
                if (p.LanguageCode != "en-US") p.LanguageCode = "zh-CN";
                p.Recent = p.Remember ? (p.Recent ?? []).Where(Path.IsPathFullyQualified).Take(30).ToList() : [];
                return p;
            }
        }
        catch (Exception e) { App.Fault("read-settings", e); }
        return new();
    }
    internal bool SaveToDisk { get; init; } = true;

    public bool Save() => !SaveToDisk || SaveTo(Location);

    internal bool SaveTo(string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, file, true);
            return true;
        }
        catch (Exception e) { App.Fault("save-settings", e); return false; }
    }
}
