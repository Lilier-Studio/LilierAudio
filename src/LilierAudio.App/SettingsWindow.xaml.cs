using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LilierAudio.App;

public partial class SettingsWindow : Window
{
    readonly Preferences prefs;
    readonly string[] formats;
    public const string Repository = "https://github.com/Lilier-Studio/LilierAudio";

    internal SettingsWindow(Preferences prefs, string[] formats)
    {
        InitializeComponent();
        this.prefs = prefs;
        this.formats = formats;
        var work = SystemParameters.WorkArea;
        if (work.Height > 0 && work.Width > 0 && (Height > work.Height || Width > work.Width))
        {
            double factor = Math.Min(work.Height / Height, work.Width / Width);
            Width *= factor;
            Height *= factor;
            ((FrameworkElement)Content).LayoutTransform = new System.Windows.Media.ScaleTransform(factor, factor);
        }
        Location.Text = prefs.DirectoryPath;
        Location.ToolTip = Location.Text;
        Depth.ItemsSource = new[] { "WAV · 16 bit PCM", "WAV · 24 bit PCM", "WAV · 32 bit Float" };
        Depth.SelectedIndex = prefs.Depth;
        Format.ItemsSource = formats.Select(f => f == "OGG" ? MainWindow.OggLabel : f).ToArray();
        Format.SelectedIndex = Math.Max(0, Array.IndexOf(formats, prefs.DefaultFormat.TrimStart('.').ToUpperInvariant()));
        Remember.IsChecked = prefs.Remember;
        Hotkeys.IsChecked = prefs.GlobalKeys;
        LanguageChoice.SelectedIndex = prefs.LanguageCode == "en-US" ? 1 : 0;
    }

    // This dialog owns its preview. Cancelling leaves the working session untouched.
    bool InEnglish => LanguageChoice.SelectedIndex == 1;
    string L(string zh, string en) => InEnglish ? en : zh;

    void PreviewLanguage(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageChoice?.SelectedIndex is null or < 0) return;
        var strings = App.Strings(L("Settings.zh-CN", "Settings.en-US"));
        var localResources = Resources.MergedDictionaries;
        if (localResources.Count == 0) localResources.Add(strings);
        else localResources[0] = strings;
        int theme = Theme.SelectedIndex < 0 ? prefs.Theme : Theme.SelectedIndex;
        Theme.ItemsSource = new[] { L("冰蓝深色", "Ice blue"), L("石墨深色", "Graphite") };
        Theme.SelectedIndex = theme;
        string local = formats.Contains("OGG") ? L(" + 本地 Vorbis", " + Vorbis") : "";
        Platform.Text = $"Windows {Environment.OSVersion.Version.Build} · .NET {Environment.Version} · x64 · WASAPI / Media Foundation{local}\n" +
            ProcessBoundary();
    }

    string ProcessBoundary()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348))
            return L("此系统低于 Build 20348，仅提供设备内录。", "Windows builds below 20348 support device capture only.");
        if (NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "Mmdevapi.dll"), out var library))
        {
            try
            {
                if (NativeLibrary.TryGetExport(library, "ActivateAudioInterfaceAsync", out _))
                    return L("系统存在异步音频接口。本版未验证应用隔离，仅提供设备内录。", "This version supports device capture only. App isolation is unverified.");
            }
            finally { NativeLibrary.Free(library); }
        }
        return L("未检测到应用内录所需接口，仅提供设备内录。", "Per-app capture is unavailable. Choose a device instead.");
    }
    void Folder(object sender, RoutedEventArgs e)
    {
        string? dir = MainWindow.PickFolder(this, Location.Text, InEnglish);
        if (dir != null) Location.ToolTip = Location.Text = dir;
    }
    void Apply(object sender, RoutedEventArgs e)
    {
        prefs.DirectoryPath = Location.Text;
        prefs.Theme = Theme.SelectedIndex;
        prefs.LanguageCode = L("zh-CN", "en-US");
        prefs.Depth = Depth.SelectedIndex;
        prefs.DefaultFormat = "." + formats[Format.SelectedIndex].ToLowerInvariant();
        prefs.GlobalKeys = Hotkeys.IsChecked == true;
        prefs.Remember = Remember.IsChecked == true;
        DialogResult = true;
    }
    void MoveWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
    void Notices(object sender, RoutedEventArgs e)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "licenses");
        if (Directory.Exists(folder)) MainWindow.ShowFolder(folder);
        else MessageBox.Show(this, L("开发版本请查看源码中的 licenses 文件夹及 THIRD_PARTY_NOTICES.md。",
            "See the licenses folder and THIRD_PARTY_NOTICES.md in the source tree."), L("第三方许可", "Third-party licenses"));
    }
    void ShowBrand(object sender, RoutedEventArgs e) => new SplashWindow(preview: true, english: InEnglish) { Owner = this }.ShowDialog();
    void Repo(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(Repository) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, L("无法打开浏览器", "Could not open the browser")); }
    }
}
