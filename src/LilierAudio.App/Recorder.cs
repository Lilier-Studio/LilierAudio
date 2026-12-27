using LilierAudio.Core;
using System.Windows;
using System.Windows.Media;

namespace LilierAudio.App;

public partial class MainWindow
{
    Core.Capture? capture;
    bool changing, savingHistory, suspend, recovering;
    int historySeconds, autoStop, devicesVersion, ticks;
    DateTimeOffset? scheduled;
    readonly int[] delays = [0, 10, 60, 300, 900, 1800, 3600];
    readonly int[] historyChoices = [0, 15, 30, 60, 300];
    readonly int[] timeChoices = [0, 1, 5, 15, 30, 60, 120];

    // A new instance must retrigger WPF's selected-item presenter after a language change.
    sealed class Choice(AudioDevice source, bool follow)
    {
        public AudioDevice Source { get; } = source;
        public bool Follow { get; } = follow;
        public override string ToString() => Follow ? T("系统默认设备", "System default") : Source.Name;
    }
    int RecordingBits => Depth.SelectedIndex switch { 0 => 16, 2 => 32, _ => 24 };

    string lastPeak = "−∞ dBFS";
    bool lastClipped;

    void RefreshPeakLabel() =>
        ClipText.Text = (lastClipped ? T("削波  ", "Clip  ") : "") + T("峰值   ", "Peak   ") + lastPeak;

    void RefreshRecorderLanguage()
    {
        DeviceLabel.Text = Mic.IsChecked == true ? T("输入设备", "Input device") : T("播放设备", "Playback device");
        // Keep the selected endpoint and the system-default flag, even when they refer to the same hardware.
        int index = Devices.SelectedIndex;
        if (Devices.ItemsSource is IEnumerable<Choice> choices && index >= 0)
        {
            Devices.ItemsSource = choices.Select(c => new Choice(c.Source, c.Follow)).ToArray();
            Devices.SelectedIndex = index;
        }
        else if (Devices.ItemsSource == null)
            Endpoint.Text = T("正在枚举设备…", "Finding devices…");
        else
        {
            Endpoint.Text = T("没有可用设备", "No devices found");
            State(T("无可用设备", "No device"), "Pink");
        }
        LockCapture(false);
        RingChanged(this, new());
        RefreshPeakLabel();
    }

    async void SourceChanged(object sender, RoutedEventArgs e)
    {
        if (ready) await LoadDevices();
    }
    async void RefreshDevices(object sender, RoutedEventArgs e) => await LoadDevices();

    async Task LoadDevices()
    {
        bool microphone = Mic.IsChecked == true;
        int version = ++devicesVersion;
        DeviceLabel.Text = microphone ? T("输入设备", "Input device") : T("播放设备", "Playback device");
        Devices.ItemsSource = null;
        StartButton.IsEnabled = false;
        Endpoint.Text = T("正在枚举设备…", "Finding devices…");
        try
        {
            var list = await Task.Run(() => Core.Capture.Devices(microphone));
            if (devicesVersion != version) return;
            var choices = list.Select(d => new Choice(d, false)).ToList();
            if (list.FirstOrDefault(d => d.IsDefault) is { } def) choices.Insert(0, new(def, true));
            Devices.ItemsSource = choices;
            if (choices.Count == 0) throw new InvalidOperationException(T("没有可用端点，请检查连接及权限并刷新设备。", "No audio devices found. Check your connections and permissions, then refresh."));
            Devices.SelectedIndex = 0;
            Info(microphone ? T("仅录制选定输入。请确保 Windows 允许桌面应用访问麦克风。", "Only the selected input is recorded. Allow desktop apps to use the microphone in Windows settings.") :
                T("系统内录使用所选设备的原始采样率。默认设备变更时会停止并保留录音。", "Records at the device’s native sample rate. A default device change stops and saves the recording."));
        }
        catch (Exception ex)
        {
            if (devicesVersion != version) return;
            Devices.ItemsSource = Array.Empty<Choice>();
            Fail("endpoints", ex);
            Endpoint.Text = T("没有可用设备", "No devices found");
            State(T("无可用设备", "No device"), "Pink");
        }
    }
    void DeviceChanged(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        if (Devices.SelectedItem is not Choice c)
        {
            StartButton.IsEnabled = false;
            NativeFormat.Text = "—";
            Estimate.Text = "";
            return;
        }
        StartButton.IsEnabled = capture == null && !changing;
        Endpoint.ToolTip = Endpoint.Text = c.Source.Name;
        Devices.ToolTip = c.Source.Name;
        NativeFormat.Text = $"{c.Source.Rate:N0} Hz  ·  {(c.Source.Channels == 1 ? T("单声道", "Mono") : T("立体声", "Stereo"))}";
        State(T("准备就绪", "Ready"), "Mint");
        UpdateEstimate(sender, e);
    }
    void UpdateEstimate(object sender, RoutedEventArgs e)
    {
        if (ready && Devices.SelectedItem is Choice c)
            Estimate.Text = T($"约 {c.Source.Rate * c.Source.Channels * (RecordingBits / 8) * 60d / 1e6:F1} MB / 分钟", $"≈ {c.Source.Rate * c.Source.Channels * (RecordingBits / 8) * 60d / 1e6:F1} MB / min");
    }
    void RingChanged(object sender, RoutedEventArgs e)
    {
        if (!ready || Ring.SelectedIndex < 0) return;
        bool ring = Ring.SelectedIndex > 0;
        StartLabel.Text = ring ? T("开启回溯", "Start buffer") : DelayStart.SelectedIndex > 0 ? T("定时录音", "Schedule") : T("开始录音", "Record");
        DelayStart.IsEnabled = TimerLimit.IsEnabled = !ring;
        StopButton.ToolTip = ring ? T("停止并清空缓存，先按 Ctrl+S 保存回溯", "Stop and clear the buffer. Press Ctrl+S first to save a replay.") : T("保存并停止  Ctrl+S", "Stop and save  Ctrl+S");
        StartButton.ToolTip = ring ? T("开启内存缓冲", "Start the in-memory replay buffer") : T("开始录音  Ctrl+R", "Start recording  Ctrl+R");
        RingInfo.Text = ring ? T("仅缓存在内存中，需主动保存。停止时清空未保存的声音。", "Held in memory only. Save a replay before stopping or the audio will be lost.") : T("常规录音将实时保存到磁盘。", "Recordings are saved to disk as you go.");
    }

    void State(string label, string color)
    {
        StateText.Text = label;
        StateText.SetResourceReference(ForegroundProperty, color);
        StateLight.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, color);
    }
    void ReadSpace()
    {
        try
        {
            string root = Path.GetPathRoot(RecordingDir)!;
            FreeSpace.Text = Path.IsPathFullyQualified(RecordingDir) && !root.StartsWith(@"\\")
                ? $"{T("可用空间", "Free space")}   {new DriveInfo(root).AvailableFreeSpace / 1e9:F1} GB" : T("无法查询网络卷容量", "Network space unavailable");
        }
        catch { FreeSpace.Text = T("暂时无法查询空间", "Free space unavailable"); }
    }
    void LockCapture(bool active)
    {
        InputPanel.IsEnabled = RecOptions.IsEnabled = DirectoryPanel.IsEnabled = !active;
        RecoverButton.IsEnabled = !active && !recovering;
        PauseButton.IsEnabled = StopButton.IsEnabled = active && !changing;
        Discard.IsEnabled = active && !changing && historySeconds == 0;
        StartButton.IsEnabled = Devices.SelectedItem != null && (!active || historySeconds > 0) && !changing && !savingHistory;
        StopLabel.Text = active && historySeconds > 0 ? T("清空", "Clear") : T("停止", "Stop");
        StartLabel.Text = historySeconds > 0 ? (active ? T("保存回溯", "Save replay") : T("开启回溯", "Start buffer")) : T("开始录音", "Record");
        StartButton.ToolTip = historySeconds > 0 ? (active ? T("将最近的声音另存为 WAV", "Save the latest audio as WAV") : T("开启内存缓冲", "Start the in-memory replay buffer")) : T("开始录音  Ctrl+R", "Start recording  Ctrl+R");
        OnAir.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (!active)
        {
            PauseLabel.Text = T("暂停", "Pause");
            PauseIcon.Data = Geometry.Parse("M0,0 H4 V13 H0 Z M8,0 H12 V13 H8 Z");
            Title = "Lilier Audio";
        }
    }

    internal void ClearSchedule()
    {
        scheduled = null;
        LockCapture(false);
        State(T("准备就绪", "Ready"), "Mint");
        RingChanged(this, new());
        Info(T("定时录音已取消。", "Scheduled recording canceled."));
    }

    void Record(object sender, RoutedEventArgs e) => Begin(false);

    async void Begin(bool timer)
    {
        if (scheduled != null)
        {
            if (Confirm(T("取消尚未开始的定时录音？", "Cancel the upcoming recording?"))) ClearSchedule();
            return;
        }
        if (changing || recovering || savingHistory || exiting || Devices.SelectedItem is not Choice c) return;
        if (capture != null)
        {
            if (historySeconds == 0) return;
            savingHistory = true;
            StartButton.IsEnabled = false;
            try
            {
                var path = await capture.SaveHistoryAsync();
                AddHistory(path);
                Info(T($"已保存回溯音频   {Path.GetFileName(path)}", $"Replay saved   {Path.GetFileName(path)}"));
            }
            catch (Exception ex) { Fail("history", ex); }
            finally { savingHistory = false; LockCapture(capture != null); }
            return;
        }
        if (!timer && Ring.SelectedIndex == 0 && DelayStart.SelectedIndex > 0)
        {
            historySeconds = 0;
            scheduled = DateTimeOffset.Now.AddSeconds(delays[DelayStart.SelectedIndex]);
            LockCapture(true);
            PauseButton.IsEnabled = StopButton.IsEnabled = false;
            Discard.IsEnabled = true;
            State(T("等待录音", "Scheduled"), "Accent");
            StartLabel.Text = T("等待开始", "Waiting");
            Title = T($"定时录音 {scheduled:HH:mm:ss}   ·   Lilier Audio", $"Scheduled for {scheduled:HH:mm:ss}   ·   Lilier Audio");
            OnAir.Content = $"◷  {scheduled:HH:mm:ss}";
            string source = Mic.IsChecked == true ? T("麦克风", "microphone") : T("系统声音", "system audio");
            Info(T($"计划 {scheduled:HH:mm:ss} 开始录制{source}，请保持窗口开启。按取消解除定时。",
                $"Scheduled to record {source} at {scheduled:HH:mm:ss}. Keep this window open. Click Cancel to clear the timer."));
            return;
        }
        StopPlayback();
        changing = true;
        suspend = false;
        historySeconds = historyChoices[Ring.SelectedIndex];
        autoStop = historySeconds == 0 ? timeChoices[TimerLimit.SelectedIndex] * 60 : 0;
        LockCapture(true);
        State(T("连接中", "Connecting"), "Accent");
        OnAir.Content = T("连接中", "Connecting");
        try
        {
            await playbackTask;
            capture = makeCapture(c.Source, Mic.IsChecked == true, RecordingDir, RecordingBits, c.Follow, historySeconds);
            await capture.StartAsync();
            changing = false;
            LockCapture(true);
            RefreshState();
            Info(historySeconds > 0 ? T($"回溯已开启，仅在内存保留最近 {historySeconds} 秒。停止前请点击“保存回溯”。", $"Holding the last {historySeconds} seconds in memory. Click Save replay before stopping.") :
                T($"正在录制   ·   WAV {RecordingBits} bit   ·   {NativeFormat.Text}", $"Recording   ·   WAV {RecordingBits} bit   ·   {NativeFormat.Text}") +
                (autoStop > 0 ? T($"   ·   {autoStop / 60} 分钟后停止", $"   ·   Stop after {autoStop / 60} min") : ""));
        }
        catch (Exception ex)
        {
            if (capture != null) await capture.DisposeAsync();
            capture = null;
            changing = false;
            LockCapture(false);
            RingChanged(this, new());
            State(T("启动失败", "Start failed"), "Pink");
            Fail("start", ex);
            CheckRecovery();
        }
    }
    void RefreshState()
    {
        if (capture == null) return;
        string status = capture.Paused ? (historySeconds > 0 ? T("回溯暂停", "Buffer paused") : T("已暂停", "Paused")) :
            historySeconds > 0 ? T("回溯中", "Buffering") : T("录音中", "Recording");
        State(status, capture.Paused ? "Accent" : "Pink");
        Title = $"● {status}   ·   Lilier Audio";
        OnAir.Content = $"●  {status}";
    }
    void Pause(object sender, RoutedEventArgs e)
    {
        if (changing || capture == null) return;
        capture.Pause(!capture.Paused);
        PauseLabel.Text = capture.Paused ? T("继续", "Resume") : T("暂停", "Pause");
        PauseIcon.Data = Geometry.Parse(capture.Paused ? "M0,0 L12,7 0,14 Z" : "M0,0 H4 V13 H0 Z M8,0 H12 V13 H8 Z");
        RefreshState();
    }
    async void Stop(object sender, RoutedEventArgs e)
    {
        if (capture == null || changing || savingHistory) return;
        if (historySeconds > 0 && !Confirm(T("停止回溯并清空尚未保存的声音？\n如需保留，请先按 Ctrl+S 保存回溯。", "Stop buffering and discard unsaved audio?\nTo keep it, press Ctrl+S before stopping."))) return;
        await EndRecording(false);
    }
    async void CancelRecording(object sender, RoutedEventArgs e)
    {
        if (scheduled != null)
        {
            if (Confirm(T("取消定时录音？", "Cancel the scheduled recording?"))) ClearSchedule();
            return;
        }
        var current = capture;
        if (current != null && !changing && Confirm(T("取消并丢弃本次录音的全部分段？\n此操作无法撤销。", "Discard every part of this recording?\nThis cannot be undone.")) && current == capture)
            await EndRecording(true);
    }

    async Task EndRecording(bool cancel)
    {
        if (capture == null || changing) return;
        changing = true;
        var active = capture;
        State(T("正在停止", "Stopping"), "Accent");
        LockCapture(true);
        try
        {
            await active.StopAsync(cancel);
            foreach (string path in active.OutputFiles) AddHistory(path);
            RefreshMeter(active);
            bool broken = active.Error != null || suspend;
            bool glitch = active.DroppedFrames > 0 || active.Discontinuities > 0;
            string summary = cancel ? T("已取消录音", "Recording canceled") : historySeconds > 0 ? T("回溯已停止，内存缓存已清空", "Replay stopped. Buffer cleared.") :
                T($"已保存 {active.OutputFiles.Count} 个 WAV   ·   {active.Seconds:F3} 秒", $"WAV files saved: {active.OutputFiles.Count}   ·   {active.Seconds:F3} s");

            if (broken)
            {
                summary = (active.Error ?? T("系统正在挂起，录音已停止。", "Windows is suspending. Recording stopped.")) + T($"  已保留 {active.OutputFiles.Count} 个文件。", $"  Files retained: {active.OutputFiles.Count}.");
                App.Fault("capture", new IOException());
            }
            if (glitch) summary += T($"   ·   缓冲丢帧 {active.DroppedFrames}   ·   设备不连续 {active.Discontinuities} 次", $"   ·   Dropped frames: {active.DroppedFrames}   ·   Device gaps: {active.Discontinuities}");
            State(broken ? T("意外停止", "Interrupted") : cancel ? T("已取消", "Cancelled") : historySeconds > 0 ? T("已停止", "Stopped") : T("录音结束", "Saved"), broken ? "Pink" : "Mint");
            Info(summary, broken || glitch);
            if (cancel || historySeconds > 0) { LiveScope.Update([], []); ShowTime(0, 0); }
            if (broken && !exiting) { RecTab.IsChecked = true; MessageBox.Show(this, summary, T("录音中断", "Recording interrupted")); }
        }
        catch (Exception ex) { Fail("stop", ex); }
        finally
        {
            capture = null;
            changing = false;
            suspend = false;
            LockCapture(false);
            RingChanged(this, new());
            MeterL.Value = MeterR.Value = 0;
            CheckRecovery();
        }
    }

    static double Db(double value) => Math.Max(-60, 20 * Math.Log10(Math.Max(1e-9, value)));
    static string Level(double value) => value < .00001 ? "−∞" : $"{20 * Math.Log10(value):F1}";
    void ShowTime(double seconds, long bytes)
    {
        var t = TimeSpan.FromSeconds(seconds);
        ClockFace.Text = $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
        Millis.Text = $".{t.Milliseconds:000}";
        SizeText.Text = bytes >= 1e9 ? $"{bytes / 1e9:F2} GB" : $"{bytes / 1e6:F2} MB";
    }
    void RefreshMeter(Core.Capture current)
    {
        ShowTime(current.Seconds, current.Bytes);
        var m = current.Meter(800);
        LiveScope.Update(m.Left, m.Right);
        MeterL.Value = 60 + Db(m.LeftPeak);
        MeterR.Value = 60 + Db(m.RightPeak);
        RmsText.Text = $"RMS   {Level(m.LeftRms)} / {Level(m.RightRms)} dBFS";
        lastPeak = $"{Level(m.LeftPeak)} / {Level(m.RightPeak)} dBFS";
        lastClipped = current.Clipped;
        RefreshPeakLabel();
        ClipText.SetResourceReference(ForegroundProperty, current.Clipped ? "Pink" : "Muted");
    }
    async void Tick(object? sender, EventArgs e)
    {
        if (++ticks % 70 == 0) ReadSpace();
        UpdatePlayback();
        if (scheduled is { } target && !exiting && IsEnabled)
        {
            var left = target - DateTimeOffset.Now;
            if (left.TotalSeconds < -3)
            {
                ClearSchedule();
                Info(T("已错过计划时间。请重新设置定时录音。", "Scheduled start missed. Set a new timer."), true);
            }
            else if (left.TotalSeconds <= 0)
            {
                scheduled = null;
                DelayStart.SelectedIndex = 0;
                Begin(true);
            }
            else
            {
                State(T($"倒计时 {Math.Ceiling(left.TotalSeconds)} 秒", $"Starting in {Math.Ceiling(left.TotalSeconds)} s"), "Accent");
                ShowTime(0, 0);
            }
        }
        if (capture == null || changing) return;
        RefreshMeter(capture);
        if (capture.Completion.IsCompleted || autoStop > 0 && capture.Seconds >= autoStop || suspend)
            await EndRecording(false);
    }

    void CheckRecovery()
    {
        try
        {
            int count = Core.Capture.Recoverable(RecordingDir).Count();
            RecoverButton.Content = count > 0 ? T($"恢复录音 ({count})", $"Recover ({count})") : T("恢复录音", "Recover recordings");
            if (count > 0) Info(T($"检测到 {count} 个未完成分段。点击“恢复录音”修复并另存。", $"Found {count} unfinished segments. Click Recover to repair and save them."), true);
        }
        catch (Exception ex) { Fail("check-recovery", ex); }
    }
    async void Recovery(object sender, RoutedEventArgs e)
    {
        if (recovering || capture != null) return;
        try
        {
            string[] paths = Core.Capture.Recoverable(RecordingDir).ToArray();
            if (paths.Length == 0) { Info(T("当前保存目录中没有可恢复的录音。", "No recoverable recordings in this folder.")); return; }
            if (!Confirm(T($"尝试恢复当前目录中 {paths.Length} 个未完成的录音分段？", $"Try to recover {paths.Length} unfinished segments in this folder?"))) return;
            recovering = true;
            RecoverButton.IsEnabled = StartButton.IsEnabled = DirectoryPanel.IsEnabled = false;
            int success = 0;
            foreach (var path in paths)
            {
                try { AddHistory(await Task.Run(() => Core.Capture.Recover(path))); success++; }
                catch (Exception ex) { Fail("recovery", ex); }
            }
            CheckRecovery();
            Info(T($"已恢复 {success} / {paths.Length} 个录音分段。未能恢复的原件将保留。", $"Recovered {success} of {paths.Length} segments. Unrecovered originals were kept."), success < paths.Length);
        }
        catch (Exception ex) { Fail("recovery", ex); }
        finally { recovering = false; LockCapture(capture != null); RingChanged(this, e); }
    }
}
