using LilierAudio.Core;
using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace LilierAudio.App;

public partial class MainWindow : Window
{
    readonly Preferences prefs;
    readonly Func<AudioDevice, bool, string, int, bool, int, Core.Capture> makeCapture;
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(70) };
    readonly List<string> recent = [];
    bool ready, exiting, finalClose;
    Task? preparation;
    string RecordingDir => prefs.DirectoryPath;

    public MainWindow() : this(Preferences.Read()) { }

    internal MainWindow(Preferences prefs, Func<AudioDevice, bool, string, int, bool, int, Core.Capture>? factory = null)
    {
        makeCapture = factory ?? ((device, mic, folder, bits, follow, seconds) =>
            new Core.Capture(device, mic, folder, bits, follow, seconds));
        this.prefs = prefs;
        InitializeComponent();
        var area = SystemParameters.WorkArea;
        if (area.Width > 0 && area.Height > 0)
        {
            MinWidth = Math.Min(MinWidth, area.Width);
            MinHeight = Math.Min(MinHeight, area.Height);
            Width = Math.Min(Width, area.Width);
            Height = Math.Min(Height, area.Height);
        }
        SizeChanged += (_, _) =>
        {
            var factor = Math.Min(1, Math.Min(ActualWidth / 1010, ActualHeight / 680));
            if (factor <= 0) return;
            Outer.LayoutTransform = factor == 1 ? Transform.Identity : new ScaleTransform(factor, factor);
            System.Windows.Shell.WindowChrome.GetWindowChrome(this).CaptionHeight = 62 * factor;
        };
        App.Theme(prefs.Theme);
        Depth.SelectedIndex = prefs.Depth;
        recent.AddRange(prefs.Recent);
        UpdateFolders(true);
        DisplayHistory();
        SetupConversion();
        SetupEdit();
        StateChanged += (_, _) => Outer.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
        SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(Messages);
            BindKeys();
        };
        tick.Tick += Tick;
        Loaded += async (_, _) =>
        {
            tick.Start();
            await PrepareAudioAsync();
            if (!exiting) CheckRecovery();
        };
    }

    // The splash and the Loaded handler share one set of capability checks.
    internal Task PrepareAudioAsync()
    {
        ready = true;
        return preparation ??= Task.WhenAll(LoadDevices(), DetectFormats());
    }

    internal static void ShowFolder(string folder)
    {
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("目录不存在。");
        Process.Start(new ProcessStartInfo(Path.GetFullPath(folder)) { UseShellExecute = true });
    }

    internal static string? PickFolder(Window owner, string existing)
    {
        var choose = new OpenFolderDialog { Title = "选择保存目录", Multiselect = false };
        if (Directory.Exists(existing)) choose.InitialDirectory = existing;
        return choose.ShowDialog(owner) == true ? choose.FolderName : null;
    }

    static string[] OpenAudio(Window owner, bool multiple)
    {
        var files = new OpenFileDialog
        {
            Multiselect = multiple,
            Filter = "音频或视频|*.wav;*.mp3;*.m4a;*.aac;*.flac;*.mp4;*.ogg;*.opus|所有文件|*.*",
            Title = "选择本地文件"
        };
        return files.ShowDialog(owner) == true ? files.FileNames : [];
    }

    void Info(string text, bool warning = false)
    {
        Message.Text = text;
        Message.ToolTip = text;
        Message.SetResourceReference(ForegroundProperty, warning ? "Pink" : "Muted");
    }

    void Fail(string context, Exception e)
    {
        App.Fault(context, e);
        Info(e.Message, true);
    }
    bool Confirm(string text) => MessageBox.Show(this, text, "Lilier Audio", MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    void Navigate(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        RecPage.Visibility = RecTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ConvertPage.Visibility = ConvertTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        EditPage.Visibility = EditTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (EditPage.Visibility != Visibility.Visible) StopPlayback();
        if (scheduled != null) Info($"定时录音已启用，预计 {scheduled:HH:mm:ss} 开始。");
        else if (capture != null) Info("录音仍在进行。点击右上角的录音状态可返回录音控制。");
        else if (RecTab.IsChecked == true) Info("录音保存为 WAV，使用设备的原始采样率。");
        else if (ConvertTab.IsChecked == true) Info("拖入多个文件加入转换队列，完成后可打开输出目录。");
        else Info("拖动选择保留范围，试听效果后导出选区。");
    }
    void GoRecord(object sender, RoutedEventArgs e) => RecTab.IsChecked = true;
    void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Quit(object sender, RoutedEventArgs e) => Close();

    void Settings(object sender, RoutedEventArgs e)
    {
        if (!SettingsButton.IsEnabled) return;
        if (capture != null || scheduled != null || changing || savingHistory || recovering) { Info("录音期间参数已锁定，请先停止录音。"); return; }
        if (conversion != null || editing != null) { Info("请在当前任务结束后更改设置。"); return; }
        prefs.Depth = Depth.SelectedIndex;
        var dialog = new SettingsWindow(prefs, available.Select(x => x[1..].ToUpperInvariant()).ToArray()) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        Depth.SelectedIndex = prefs.Depth;
        App.Theme(prefs.Theme);
        Format.SelectedIndex = Math.Max(0, available.IndexOf(prefs.DefaultFormat));
        UpdateFolders(true);
        Info("设置已更新。");
        BindKeys();
        SavePreferences();
        CheckRecovery();
    }
    void SavePreferences()
    {
        prefs.Depth = Depth.SelectedIndex;
        prefs.Recent = prefs.Remember ? [.. recent] : [];
        if (!prefs.Save()) Info("无法写入本地设置，本次更改仅在当前窗口生效。", true);
    }

    void UpdateFolders(bool includeExports)
    {
        RecordFolder.Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(RecordingDir));
        if (RecordFolder.Text.Length == 0) RecordFolder.Text = RecordingDir;
        RecordFolder.ToolTip = RecordingDir;
        if (includeExports)
        {
            outputDir = RecordingDir;
            ShowOutputDir();
        }
        ReadSpace();
    }
    void ChooseRecordingDir(object sender, RoutedEventArgs e)
    {
        if (PickFolder(this, RecordingDir) is not { } dir) return;
        prefs.DirectoryPath = dir;
        UpdateFolders(false);
        SavePreferences();
        CheckRecovery();
    }
    void OpenRecordingDir(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(RecordingDir); ShowFolder(RecordingDir); }
        catch (Exception ex) { Fail("folder", ex); }
    }

    void AddHistory(string path)
    {
        recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        recent.Insert(0, path);
        if (recent.Count > 30) recent.RemoveRange(30, recent.Count - 30);
        DisplayHistory();
        if (prefs.Remember) SavePreferences();
    }
    void DisplayHistory()
    {
        RecentPanel.Visibility = recent.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        NoRecent.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Recent.ItemsSource = recent.Select(Path.GetFileName).ToArray();
        if (recent.Count > 0) Recent.SelectedIndex = 0;
    }
    void ClearRecent(object sender, RoutedEventArgs e)
    {
        recent.Clear();
        DisplayHistory();
        SavePreferences();
        Info("已清空最近记录，磁盘文件保持不变。");
    }
    string? Selected => Recent.SelectedIndex is int i && i >= 0 && i < recent.Count ? recent[i] : null;
    void RecentSelected(object sender, RoutedEventArgs e) => Recent.ToolTip = Selected;
    async void EditRecent(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } file) return;
        EditTab.IsChecked = true;
        await LoadEditor(file);
    }
    async void ConvertRecent(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } file) return;
        ConvertTab.IsChecked = true;
        await AddJobs([file]);
    }
    void LocateRecent(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        try { ShowFolder(Path.GetDirectoryName(Selected)!); }
        catch (Exception ex) { Fail("recent-folder", ex); }
    }

    void FilesOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    async void DropFiles(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
        e.Handled = true;
        if (paths.Length == 1 && EditTab.IsChecked == true) await LoadEditor(paths[0]);
        else
        {
            ConvertTab.IsChecked = true;
            await AddJobs(paths);
        }
    }

    void Shortcut(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat || Keyboard.Modifiers != ModifierKeys.Control || !ready || exiting) return;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.D1: RecTab.IsChecked = true; break;
            case Key.D2: ConvertTab.IsChecked = true; break;
            case Key.D3: EditTab.IsChecked = true; break;
            case Key.R: RecTab.IsChecked = true; Record(this, e); break;
            case Key.P: Pause(this, e); break;
            case Key.S:
                if (capture != null && historySeconds > 0) Record(this, e);
                else Stop(this, e);
                break;
            case Key.OemComma: Settings(this, e); break;
            case Key.O:
                if (EditTab.IsChecked == true) EditorOpen(this, e);
                else { ConvertTab.IsChecked = true; QueueOpen(this, e); }
                break;
            default: e.Handled = false; break;
        }
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd, int id);
    void ReleaseKeys(nint h) { UnregisterHotKey(h, 101); UnregisterHotKey(h, 102); }
    void BindKeys()
    {
        nint h = new WindowInteropHelper(this).Handle;
        ReleaseKeys(h);
        if (!prefs.GlobalKeys) return;
        if (!RegisterHotKey(h, 101, 0x4003, 'R') || !RegisterHotKey(h, 102, 0x4003, 'P'))
        {
            prefs.GlobalKeys = false;
            ReleaseKeys(h);
            MessageBox.Show(this, "全局快捷键被占用或注册失败，已关闭。窗口内快捷键仍可使用。", "快捷键");
        }
    }

    nint Messages(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x312 && IsEnabled && ready && !exiting && prefs.GlobalKeys)
        {
            if (w == 101)
            {
                if (capture != null) Stop(this, new());
                else
                {
                    if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                    RecTab.IsChecked = true;
                    Record(this, new());
                }
            }
            if (w == 102) Pause(this, new());
        }
        if (msg == 0x218 && w == 4 && scheduled != null) ClearSchedule();
        if (msg == 0x218 && w == 4 && capture != null)
        {
            suspend = true;
            _ = EndRecording(false);
        }
        return 0;
    }

    async void ClosingWindow(object? sender, CancelEventArgs e)
    {
        // During splash cancellation this window can exist without ever being
        // shown. No hotkeys, playback or recording can be active in that state.
        if (finalClose || !IsLoaded) return;
        e.Cancel = true;
        if (exiting || changing || savingHistory) return;
        if (scheduled != null && !Confirm("定时录音尚未开始。要取消计划并退出吗？")) return;
        if (capture != null && !Confirm(historySeconds == 0 ? "正在录音。停止并保存后退出？\n选择“否”继续录音。" :
            "正在回溯录音。退出会清空尚未保存的声音，是否退出？")) return;
        if ((conversion != null || editing != null) && !Confirm("仍有音频任务在运行，是否取消任务并退出？")) return;
        exiting = true;
        IsEnabled = false;
        StopPlayback();
        conversion?.Cancel();
        editing?.Cancel();
        await Task.Yield();
        await playbackTask;
        await EndRecording(false);
        while (conversion != null || editing != null || changing || savingHistory || loadingJobs || recovering)
            await Task.Delay(40);
        tick.Stop();
        try { editor?.Dispose(); }
        catch (Exception ex) { App.Fault("cleanup", ex); }
        SavePreferences();
        ReleaseKeys(new WindowInteropHelper(this).Handle);
        finalClose = true;
        Close();
    }
}
