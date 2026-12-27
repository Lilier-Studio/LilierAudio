using LilierAudio.App;
using LilierAudio.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

static class WindowProbe
{
    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/LilierAudio;component/Theme.xaml", UriKind.Relative) });
        app.Resources.MergedDictionaries.Add(App.Strings("zh-CN"));
        if (args.Contains("--icon")) { Brand.Export(); return 0; }
        app.Startup += async (_, _) =>
        {
            try
            {
                if (args.Contains("--splash")) await ProbeSplash();
                else await Probe();
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }

    static async Task Wait(Func<bool> condition)
    {
        for (int i = 0; i < 250; i++)
        {
            if (condition()) return;
            await Task.Delay(80);
        }
        throw new TimeoutException("The UI did not reach the expected state.");
    }

    static readonly string Output = Path.GetFullPath(".work/window-checks");
    static readonly bool EnglishMode = Environment.GetCommandLineArgs().Contains("--english") &&
        !Environment.GetCommandLineArgs().Contains("--splash");
    static readonly bool Ogg = EnglishMode || (Environment.GetCommandLineArgs().Contains("--ogg") &&
        !Environment.GetCommandLineArgs().Contains("--splash"));
    static string SampleFolder => EnglishMode ? "Audio samples" : "音频样本";
    static async Task Shot(Window window, string name)
    {
        if (EnglishMode) name += "-en";
        else if (Ogg) name += "-ogg";
        await Task.Delay(180);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        if (EnglishMode) CheckEnglish(window, name);
        var root = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(Path.Combine(Output, name + ".png"));
        png.Save(fs);
        Console.WriteLine($"Rendered {name} at {bitmap.PixelWidth}x{bitmap.PixelHeight}.");
    }

    static IEnumerable<string> VisibleText(DependencyObject parent)
    {
        if (parent is TextBlock { IsVisible: true } text) yield return text.Text;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
            foreach (string value in VisibleText(VisualTreeHelper.GetChild(parent, i)))
                yield return value;
    }

    static void CheckEnglish(DependencyObject node, string shot)
    {
        if (node is FrameworkElement element)
        {
            if (!element.IsVisible) return;
            void Check(string? value, bool visible = true)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                if (value.Contains(Output, StringComparison.OrdinalIgnoreCase))
                {
                    if (visible) throw new Exception($"Unmasked test path in {shot}.");
                    return; // File-name tooltips contain the original path.
                }
                string remaining = value.Replace("利莉尔文化传媒", "").Replace("利莉尔", "")
                    .Replace("简体中文", "").Replace("中文（简体）", "").Replace("语言 / Language", "");
                var han = new string(remaining.Where(c => c is >= '\u3400' and <= '\u9fff').ToArray());
                if (han.Length > 0)
                    throw new Exception($"Untranslated text in {shot}, {element.GetType().Name} {element.Name}: {han}");
            }
            Check(System.Windows.Automation.AutomationProperties.GetName(element), false);
            Check(element.ToolTip as string, false);
            switch (element)
            {
                case TextBlock block: Check(block.Text); break;
                case AccessText access: Check(access.Text); break;
                case TextBox box: Check(box.Text); break;
                case ContentControl control: Check(control.Content as string); break;
                case ComboBox combo when combo.Name != "Devices":
                    foreach (object item in combo.Items)
                        Check(item is ComboBoxItem c ? c.Content as string : item as string);
                    break;
            }
        }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            CheckEnglish(VisualTreeHelper.GetChild(node, i), shot);
    }

    static async Task ChooseLanguage(MainWindow w, Preferences prefs, bool english, bool save)
    {
        string prior = prefs.LanguageCode, target = english ? "en-US" : "zh-CN";
        bool InLanguage(string code) => Equals(w.FindResource("RecordPage"), code == "en-US" ? "Record" : "录音");
        if (!InLanguage(prior) || !w.SettingsButton.IsEnabled) throw new Exception("Settings unavailable or stale language.");
        var interaction = w.Dispatcher.InvokeAsync<Task>(async () =>
        {
            var dialog = Application.Current.Windows.OfType<SettingsWindow>().Single(s => s.IsVisible);
            string path = dialog.Location.Text;
            try
            {
                if (dialog.LanguageChoice.SelectedIndex != (prior == "en-US" ? 1 : 0))
                    throw new Exception("Settings did not retain the current language.");
                dialog.LanguageChoice.SelectedIndex = english ? 1 : 0;
                await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                if (!InLanguage(prior) || prefs.LanguageCode != prior)
                    throw new Exception("Language preview leaked into the main window before Apply.");
                if (!Equals(dialog.ApplyButton.Content, english ? "Save" : "保存设置"))
                    throw new Exception("The settings preview did not change language.");
                if (english && save)
                {
                    dialog.Location.ToolTip = dialog.Location.Text = SampleFolder;
                    await Shot(dialog, "settings");
                    dialog.Location.ToolTip = dialog.Location.Text = path;
                }
                if (save) dialog.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else
                {
                    // Invoke WPF's actual IsCancel button, including its built-in modal close behavior.
                    var cancel = ((Panel)dialog.ApplyButton.Parent).Children.OfType<Button>().Single(b => b.IsCancel);
                    var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(cancel)
                        ?? throw new Exception("Cancel button automation peer is missing.");
                    var invoke = (System.Windows.Automation.Provider.IInvokeProvider)
                        peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)!;
                    invoke.Invoke();
                    await Wait(() => !dialog.IsVisible);
                }
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        w.SettingsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await interaction.Task.Unwrap();
        string expected = save ? target : prior;
        await Wait(() => prefs.LanguageCode == expected && InLanguage(expected));
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        if (!VisibleText(w.RecTab).Contains(expected == "en-US" ? "Record" : "录音"))
            throw new Exception("The navigation labels did not update in place.");
        Console.WriteLine($"Language preview {target}, {(save ? "saved" : "cancelled")}, active {expected}.");
    }

    static async Task EnglishSplash()
    {
        foreach (bool preview in new[] { false, true })
        {
            var window = new SplashWindow(preview);
            window.Show();
            try
            {
                await Shot(window, preview ? "splash-preview" : "splash");
                if (!VisibleText(window).Any(t => t.Contains("利莉尔文化传媒")))
                    throw new Exception("Missing studio attribution.");
            }
            finally { window.Close(); }
        }
    }

    static async Task CheckEnglishStartup(string config)
    {
        foreach (string prefix in new[] { "", "Settings." })
        {
            var zh = App.Strings(prefix + "zh-CN");
            var en = App.Strings(prefix + "en-US");
            if (zh.Count != en.Count || zh.Keys.Cast<string>().Any(k => en[k] is not string { Length: > 0 }))
                throw new Exception("Language resources out of sync.");
            Console.WriteLine($"Matched {zh.Count} strings in {prefix}en-US.");
        }
        var restored = Preferences.ReadFrom(config);
        if (restored.LanguageCode != "en-US") throw new Exception("English was not persisted.");
        App.ApplyLanguage(restored.LanguageCode);
        await EnglishSplash();
        var fresh = new MainWindow(new Preferences
        {
            LanguageCode = restored.LanguageCode, DirectoryPath = restored.DirectoryPath, SaveToDisk = false
        }, (_, _, _, _, _, _) => throw new InvalidOperationException("Recording disabled during the language probe."));
        fresh.Show();
        await fresh.PrepareAudioAsync();
        await fresh.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        if (!VisibleText(fresh.RecTab).Contains("Record") || fresh.StartLabel.Text != "Record" ||
            fresh.SampleRate.Items[0] as string != "Original" || !fresh.SettingsButton.IsEnabled)
            throw new Exception("New window did not open in the saved language.");
        fresh.Close();
        await Wait(() => !fresh.IsVisible);
        Console.WriteLine("Opened a new splash and workspace in the saved language.");
    }

    static async Task CheckReturnToChinese(MainWindow w, Preferences preferences)
    {
        var before = (w.From.Text, w.Until.Text, w.SpanLabel.Text, w.EditScope.Start, w.EditScope.End);
        var quality = w.Quality.SelectedItem;
        var queued = w.Queue.Items.Cast<Job>().Select(j => j.File).ToArray();
        await ChooseLanguage(w, preferences, english: false, save: true);
        await Wait(() => w.ConvertButton.IsEnabled);
        if (!Equals(w.Format.SelectedItem, "OGG · Vorbis") || !Equals(quality, w.Quality.SelectedItem) ||
            !w.QueueSummary.Text.Contains("成功 3") || queued.Length != 3 ||
            !queued.SequenceEqual(w.Queue.Items.Cast<Job>().Select(j => j.File)) ||
            w.Queue.Items.Cast<Job>().Any(j => j.Percent != 100 || j.State != "已转换" || !j.Detail.Contains("名义")))
            throw new Exception("Completed conversion results or selected settings were lost when switching back.");
        if (before != (w.From.Text, w.Until.Text, w.SpanLabel.Text, w.EditScope.Start, w.EditScope.End) ||
            !w.EditInfo.Text.Contains("峰值") || !w.RangeInfo.Text.Contains("帧"))
            throw new Exception("Editor selection lost or not translated when switching back.");
        Console.WriteLine("Language round trip preserved the OGG format, bitrate, completed queue and edit range.");
    }

    static async Task ProbeSplash()
    {
        Directory.CreateDirectory(Output);
        App.Theme(0);
        var startup = new SplashWindow();
        startup.Show();
        const string initial = "正在加载音频工作区…", next = "正在检测音频设备和编码器…";
        startup.SetStatus(initial);
        await Wait(() => VisibleText(startup).Any(s => s.Contains(initial)));
        startup.SetStatus(next);
        await Wait(() => VisibleText(startup).Any(s => s.Contains(next)));
        if (VisibleText(startup).Any(s => s.Contains(initial))) throw new Exception("Stale startup status.");
        await Shot(startup, "splash");
        startup.Close();
        await Wait(() => !startup.IsVisible);

        var standalone = new SplashWindow(true);
        standalone.Show();
        standalone.SetStatus(next);
        await Shot(standalone, "splash-preview");
        var reference = VisibleText(standalone).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        if (!reference.Any(s => s.Contains("利莉尔文化传媒") && s.Contains("权益")) ||
            reference.Any(s => s.Contains(next)))
            throw new Exception("Preview did not preserve the brand notice.");
        standalone.Close();
        await Wait(() => !standalone.IsVisible);

        var preferences = new Preferences { DirectoryPath = "音频样本", SaveToDisk = false };
        var settings = new SettingsWindow(preferences, ["WAV", "OGG"]);
        settings.Show();
        await Shot(settings, "settings-brand");
        if (!VisibleText(settings).Any(s => s.Contains("利莉尔文化传媒") && s.Contains("权益")))
            throw new Exception("Missing brand rights in About.");
        if (!settings.PreviewBrand.IsVisible || !settings.PreviewBrand.IsEnabled)
            throw new Exception("Settings preview button is not available.");

        // ShowDialog runs a nested dispatcher loop. Check the real dialog there,
        // before the button handler returns, and always close it on failure.
        bool returned = false;
        var inspect = settings.Dispatcher.InvokeAsync(() =>
        {
            var dialog = Application.Current.Windows.OfType<SplashWindow>().FirstOrDefault(w => w.IsVisible)
                ?? throw new Exception("The settings button did not open a splash preview.");
            try
            {
                dialog.UpdateLayout();
                if (returned || !reference.SequenceEqual(VisibleText(dialog).Where(s => !string.IsNullOrWhiteSpace(s))))
                    throw new Exception("Expected the modal brand preview from settings.");
            }
            finally { dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        settings.PreviewBrand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        returned = true;
        await inspect.Task;
        if (!settings.IsVisible || Application.Current.Windows.OfType<SplashWindow>().Any(w => w.IsVisible))
            throw new Exception("The preview did not close independently.");
        settings.Close();
        Console.WriteLine("Startup status, standalone preview and settings preview passed.");
    }

    static async Task Probe()
    {
        Directory.CreateDirectory(Output);
        string runFolder = Path.Combine(Output, Guid.NewGuid().ToString("N"));
        string config = Path.Combine(runFolder, "settings.json");
        string folder = Path.Combine(runFolder, SampleFolder);
        Directory.CreateDirectory(folder);
        var preferences = new Preferences { DirectoryPath = folder, SaveToDisk = false, LanguageCode = "zh-CN" };
        App.ApplyLanguage(preferences.LanguageCode);
        bool attemptedCapture = false;
        var w = new MainWindow(preferences, (device, mic, dir, bits, follow, seconds) =>
        {
            attemptedCapture = true;
            if (EnglishMode) throw new InvalidOperationException("The language probe must not start recording.");
            return new Capture(device, mic, dir, bits, follow, seconds, privacySilence: true);
        });
        w.Show();
        await Wait(() => w.SettingsButton.IsEnabled);
        if (EnglishMode)
        {
            await w.PrepareAudioAsync();
            await ChooseLanguage(w, preferences, english: true, save: false);
            await ChooseLanguage(w, preferences, english: true, save: true);
            if (preferences.DirectoryPath != folder) throw new Exception("The language switch changed the recording directory.");
            File.WriteAllText(config, "{}");
            if (Preferences.ReadFrom(config).LanguageCode != "zh-CN") throw new Exception("Old profile fallback failed.");
            File.WriteAllText(config, """{"LanguageCode":"unknown"}""");
            if (Preferences.ReadFrom(config).LanguageCode != "zh-CN") throw new Exception("Unknown language fallback failed.");
            if (!preferences.SaveTo(config)) throw new Exception("Could not save test preferences.");
            var restored = Preferences.ReadFrom(config);
            if (restored.LanguageCode != "en-US" || restored.DirectoryPath != folder)
                throw new Exception("Language or directory not persisted.");
            Console.WriteLine("Isolated settings file restored English. Legacy and unknown settings defaulted to Chinese.");
            await Wait(() => w.StartButton.IsEnabled);
            if (w.Devices.SelectedItem?.ToString() == w.Endpoint.Text)
                throw new Exception("Anonymous default device label required for the recorder screenshot.");
        }
        // Mask even generic hardware and path strings, keeping actual system format.
        w.Devices.ToolTip = w.Endpoint.ToolTip = w.Endpoint.Text = EnglishMode ? "Default playback device" : "默认音频播放设备";
        w.Dest.ToolTip = w.Dest.Text = SampleFolder;
        w.RecordFolder.ToolTip = SampleFolder;
        await Shot(w, "record");
        if (w.StartButton.IsEnabled)
        {
            w.DelayStart.SelectedIndex = 2;
            w.StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            try
            {
                await Wait(() => w.StateText.Text.StartsWith(EnglishMode ? "Starting in" : "倒计时"));
                if (w.OnAir.Visibility != Visibility.Visible || !w.Discard.IsEnabled) throw new Exception("No scheduled indicator");
                if (EnglishMode) await Shot(w, "countdown");
            }
            finally { w.ClearSchedule(); }
            w.DelayStart.SelectedIndex = 0;
            w.Ring.SelectedIndex = 1;
            if (w.DelayStart.IsEnabled || w.TimerLimit.IsEnabled) throw new Exception("Timer active in history mode.");
            w.Ring.SelectedIndex = 0;
        }

        const int rate = 48000;
        string[] stems = EnglishMode ? ["Stereo sweep 01", "Pulse test 02", "Silence test 03"] :
            ["立体声扫频 01", "脉冲测试 02", "静音检测 03"];
        var paths = stems.Select(s => Path.Combine(folder, s + ".wav")).ToArray();
        float[] left = new float[800], right = new float[800];
        for (int k = 0; k < paths.Length; k++)
        {
            using var wave = new WaveWriter(paths[k], rate, 2, 24);
            float[] block = new float[9600];
            double phase = 0;
            for (int b = 0; b < 125; b++)
            {
                for (int i = 0; i < block.Length / 2; i++)
                {
                    double t = b * .1 + i / (double)rate;
                    double mod = .34 + .25 * Math.Sin(2.9*t) + .13 * Math.Sin(13*t) + .14 * Math.Sin(43*t);
                    phase += Math.Tau * (200 + t * 77) / rate;
                    float a = t < 1.15 || t > 11.51 ? 0 : (float)(Math.Abs(mod) * Math.Pow(Math.Abs(Math.Cos(t * 3)), .7));
                    float l = a * (float)Math.Sin(phase), r = a * (float)(Math.Cos(phase * 1.5) * (.65 + .35 * Math.Sin(t * 5)));
                    block[2*i] = k == 1 && i == 0 ? .75f : l;
                    block[2*i + 1] = r;
                    if (t is >= 2.5 and < 6.5)
                    {
                        int index = (int)((t - 2.5)*200);
                        left[index] = Math.Max(left[index], Math.Abs(l));
                        right[index] = Math.Max(right[index], Math.Abs(r));
                    }
                }
                wave.Write(block);
            }
        }

        w.ConvertTab.IsChecked = true;
        if (EnglishMode) await Shot(w, "convert-empty");
        await w.AddJobs(paths);
        w.Quality.SelectedIndex = 1;
        w.Channel.SelectedIndex = 1;
        if (w.Quality.SelectedIndex != 1) throw new Exception("The manually selected bit depth was lost.");
        w.Channel.SelectedIndex = 0;
        if (Ogg)
        {
            int index = w.Format.Items.IndexOf("OGG · Vorbis");
            if (index < 0) throw new Exception("Vorbis was not offered in the conversion UI.");
            w.Format.SelectedIndex = index;
            await Wait(() => w.ConvertButton.IsEnabled && w.Quality.IsEnabled);
            string[] expected = [EnglishMode ? "Original" : "保持原始", "8000 Hz", "16000 Hz", "22050 Hz", "32000 Hz", "44100 Hz", "48000 Hz"];
            if (!w.SampleRate.Items.Cast<string>().SequenceEqual(expected) ||
                !w.QualityTitle.Text.Contains(EnglishMode ? "Nominal" : "名义") ||
                !w.CodecInfo.Text.Contains(EnglishMode ? "Local Vorbis" : "本地 Vorbis"))
                throw new Exception("Incorrect Vorbis controls.");
            int bitrate = w.Quality.Items.IndexOf("192 kbps");
            w.Quality.SelectedIndex = bitrate >= 0 ? bitrate : 1;
        }
        else if (w.Format.Items.Count > 1) w.Format.SelectedIndex = 1;
        await Wait(() => w.ConvertButton.IsEnabled);
        w.ConvertButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        string success = EnglishMode ? "Succeeded" : "成功";
        await Wait(() => w.QueueSummary.Text.Contains(success));
        Console.WriteLine("Queue: " + w.QueueSummary.Text);
        if (!w.QueueSummary.Text.Contains(success + " 3")) throw new Exception("Not all three conversion jobs succeeded.");
        if (Ogg)
        {
            foreach (var job in w.Queue.Items.Cast<Job>())
            {
                if (job.Target != "OGG · Vorbis" || job.Percent != 100 || !job.Detail.Contains("VBR") ||
                    !job.Detail.Contains(EnglishMode ? "Nominal" : "名义") || job.Detail.Contains(" bit") ||
                    EnglishMode && job.State != "Converted")
                    throw new Exception("Inaccurate OGG result in queue.");
                string path = Path.ChangeExtension(job.File, ".ogg");
                var header = new byte[64];
                using (var stream = File.OpenRead(path)) stream.ReadExactly(header);
                if (!header.AsSpan().StartsWith("OggS"u8) || header.AsSpan().IndexOf("\u0001vorbis"u8) < 0)
                    throw new InvalidDataException("Expected Ogg container and Vorbis identification packet.");
                using var decoder = Conversion.Open(path);
                if (decoder.Rate != rate || decoder.Channels != 2 || decoder.Read(new float[2048]) <= 0)
                    throw new InvalidDataException("Failed to reopen converted Ogg Vorbis audio.");
            }
            Console.WriteLine("Three Ogg Vorbis outputs identified and decoded.");
        }
        w.QueueDetail.Text = w.QueueDetail.Text.Replace(folder, SampleFolder);
        await Shot(w, "convert");
        w.EditTab.IsChecked = true;
        if (EnglishMode) await Shot(w, "edit-empty");
        if (Ogg)
        {
            await w.LoadEditor(Path.ChangeExtension(paths[0], ".ogg"));
            if (!w.Export.IsEnabled || !w.EditTitle.Text.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
                throw new Exception("OGG could not be loaded in the editor.");
        }
        await w.LoadEditor(paths[0]);
        if (!w.Export.IsEnabled) throw new Exception(w.Message.Text);
        w.DetectButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(() => w.ChooseEdit.IsEnabled);
        if (w.From.Text == "00:00.000" || w.Until.Text == "00:12.500") throw new Exception("Silence selection failed.");
        w.From.Text = "00:01.120";
        w.Until.Text = "00:11.650";
        w.InMs.Text = "120";
        w.OutMs.Text = "250";
        w.Gain.Text = "2.5";
        if (EnglishMode && (!w.EditInfo.Text.Contains("Peak") || !w.RangeInfo.Text.Contains("frames")))
            throw new Exception("Missing English editor metadata.");
        await Shot(w, "edit");
        w.ZoomIn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (w.EditScope.Zoom != 2) throw new Exception("Zoom failed.");
        w.From.Text = "00:00.000";
        w.Until.Text = "00:00.900";
        w.PlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(() => w.EditScope.CursorAt > 0);
        await Wait(() => w.EditScope.CursorAt < 0);
        w.SeamButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(() => w.EditScope.CursorAt > 0);
        w.Gain.Text = "0";
        await Wait(() => w.EditScope.CursorAt < 0);
        w.ZoomFit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        w.From.Text = "00:01.120";
        w.Until.Text = "00:11.650";
        Console.WriteLine("Silence, selection, preview, loop and zoom checks passed.");
        if (!EnglishMode)
        {
            if (Ogg) preferences.DefaultFormat = ".ogg";
            var settings = new SettingsWindow(preferences, Ogg ? ["WAV", "OGG"] : ["WAV"]) { Owner = w };
            if (Ogg && (string)settings.Format.SelectedItem != "OGG · Vorbis")
                throw new Exception("Vorbis default preference was not restored.");
            settings.Location.Text = SampleFolder;
            settings.Show();
            await Shot(settings, "settings");
            settings.Close();
        }

        if (!EnglishMode && Environment.GetCommandLineArgs().Contains("--timed"))
        {
            if (!w.StartButton.IsEnabled) throw new InvalidOperationException("No endpoint for timed UI capture.");
            w.RecTab.IsChecked = true;
            w.DelayStart.SelectedIndex = 1;
            w.TimerLimit.SelectedIndex = 1;
            w.StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Wait(() => w.StateText.Text == "录音中");
            await Task.Delay(1300);
            w.PauseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Wait(() => w.StateText.Text == "已暂停");
            await Task.Delay(350);
            var paused = w.ClockFace.Text + w.Millis.Text;
            await Task.Delay(500);
            if (w.ClockFace.Text + w.Millis.Text != paused) throw new Exception("Paused clock advanced.");
            w.EditTab.IsChecked = true;
            if (w.OnAir.Visibility != Visibility.Visible) throw new Exception("Recording state disappeared.");
            w.RecTab.IsChecked = true;
            w.PauseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Wait(() => w.StateText.Text == "录音中");
            await Shot(w, "recording-silence");
            await Task.Delay(55000);
            await Wait(() => w.StateText.Text == "录音结束");
            var recorded = Path.Combine(folder, (string)w.Recent.SelectedItem);
            using (var read = new WaveReader(recorded))
            {
                double duration = read.Frames / (double)read.Rate;
                if (duration is < 59.9 or > 60.5) throw new Exception("Unexpected timed duration.");
                var data = new float[8192];
                int count;
                while ((count = read.Read(data)) > 0)
                    if (data.AsSpan(0, count).ContainsAnyExcept(0f)) throw new Exception("Unexpected nonzero sample.");
                Console.WriteLine($"Timed UI capture: {read.Frames} frames @ {read.Rate}, {duration:F4} s, all zeros. Pause and resume passed.");
            }
            if (Path.GetFileName(recorded).StartsWith("Lilier-") && Path.GetDirectoryName(recorded) == folder)
                File.Delete(recorded);
            w.EditTab.IsChecked = true;
        }
        w.Width = 1010;
        w.Height = 680;
        await Shot(w, "compact");
        w.Width = w.MinWidth;
        w.Height = w.MinHeight;
        await Shot(w, "small-edit");
        w.ConvertTab.IsChecked = true;
        w.QueueDetail.Text = w.QueueDetail.Text.Replace(folder, SampleFolder);
        await Shot(w, "small-convert");
        w.RecTab.IsChecked = true;
        w.LiveScope.Update(left, right);
        await Shot(w, "small-scope-fixture");
        w.LiveScope.Update([], []);
        if (EnglishMode)
        {
            await CheckReturnToChinese(w, preferences);
            if (attemptedCapture) throw new Exception("Unexpected recording attempt during language switch.");
        }
        w.Close();
        await Wait(() => !w.IsVisible);
        if (EnglishMode)
        {
            await CheckEnglishStartup(config);
            File.Delete(config);
        }
        foreach (string file in paths) {
            File.Delete(file);
            File.Delete(Path.ChangeExtension(file, Ogg ? ".ogg" : ".mp3"));
        }
        if (!Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
            Directory.Delete(runFolder);
        }
        Console.WriteLine("Window checks finished.");
    }
}
