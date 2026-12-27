using Microsoft.Win32;
using LilierAudio.Core;
using System.Globalization;
using System.Windows;

namespace LilierAudio.App;

public partial class MainWindow
{
    Editor? editor;
    string editFile = "";
    Selection selection;
    bool settingTime, updatingPan, loop;
    CancellationTokenSource? editing, listening;
    Playback? player;
    Task playbackTask = Task.CompletedTask;
    double previewStart, previewLength;
    (string Zh, string En, bool Warning)? editorNotice;

    void EditorInfo(string zh, string en, bool warning = false)
    {
        editorNotice = (zh, en, warning);
        Info(T(zh, en), warning);
    }

    void RefreshEditorLanguage()
    {
        // Repaint labels only. Reapplying the selection or effects would stop the preview.
        UpdateEditButtons();
        if (editor != null)
        {
            ShowEditInfo(editor);
            ShowRange();
            ShowGainNote();
        }
        if (editorNotice is { } notice && (Message.Text == notice.Zh || Message.Text == notice.En))
            Info(T(notice.Zh, notice.En), notice.Warning);
    }

    void UpdateEditButtons()
    {
        Export.Content = editing != null ? T("取消操作", "Cancel operation") : T("导出选区为 WAV", "Export selection as WAV");
        PlayButton.Content = listening != null ? T("停止试听", "Stop playback") : T("试听选区", "Play selection");
        SeamButton.Content = listening != null && loop ? T("停止循环", "Stop loop") : T("循环接缝", "Loop seam");
    }

    void ShowEditInfo(Editor loaded) => EditInfo.Text =
        $"{Scope.Time(loaded.Duration)}   ·   {loaded.Rate} Hz   ·   {loaded.Channels} ch   ·   {T("峰值", "Peak")} {Level(loaded.Peak)} dBFS";

    static string EnglishFrames(long count) => count == 1 ? "1 frame" : $"{count:N0} frames";

    void ShowRange()
    {
        if (editor == null) return;
        if (selection.Start < 0 || selection.Length <= 0)
        {
            SpanLabel.Text = T("时间无效", "Invalid time");
            RangeInfo.Text = T("拖动选择范围，滚轮缩放", "Drag to select and scroll to zoom");
            return;
        }
        SpanLabel.Text = Scope.Time((double)selection.Length / editor.Rate);
        RangeInfo.Text = T($"{selection.Length:N0} 帧   ·   拖动选区，滚轮缩放",
            $"{EnglishFrames(selection.Length)}   ·   Drag to select, scroll to zoom");
    }

    void SetupEdit()
    {
        InMs.TextChanged += (_, _) => StopPlayback();
        OutMs.TextChanged += (_, _) => StopPlayback();
        EditScope.RangeChanged += () =>
        {
            if (editor == null) return;
            long from = (long)Math.Floor(editor.Frames * EditScope.Start);
            long to = (long)Math.Ceiling(editor.Frames * EditScope.End);
            SetSelection(new(from, to));
        };
        EditScope.ViewChanged += () =>
        {
            updatingPan = true;
            ZoomFit.Content = $"{EditScope.Zoom:0.##}×";
            PanBar.Visibility = EditScope.Zoom > 1 ? Visibility.Visible : Visibility.Collapsed;
            PanBar.Maximum = 1 - 1 / EditScope.Zoom;
            PanBar.Value = EditScope.Offset;
            updatingPan = false;
        };
    }
    void Zoom(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        EditScope.SetZoom(sender == ZoomFit ? 1 : EditScope.Zoom * (sender == ZoomIn ? 2 : .5));
    }
    void PanView(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updatingPan) EditScope.Pan(PanBar.Value);
    }
    void SetSelection(Selection value)
    {
        if (editor == null) return;
        StopPlayback();
        selection = value;
        settingTime = true;
        From.Text = Scope.Time((double)value.Start / editor.Rate);
        Until.Text = Scope.Time((double)value.End / editor.Rate);
        settingTime = false;
        RefreshSelection();
    }
    void RefreshSelection()
    {
        if (editor == null) return;
        EditScope.Select((double)selection.Start / editor.Frames, (double)selection.End / editor.Frames);
        ShowRange();
        SplitButton.IsEnabled = selection.Start > 0;
        GainChanged(this, new());
    }
    void TimeChanged(object sender, RoutedEventArgs e)
    {
        if (editor == null || settingTime) return;
        StopPlayback();
        long Parse(string text)
        {
            var parts = text.Trim().Split(':');
            if (parts.Length > 2) return -1;
            if (!double.TryParse(parts[^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds)
                || !double.IsFinite(seconds) || seconds < 0) return -1;
            if (parts.Length == 2)
            {
                if (seconds >= 60 || !int.TryParse(parts[0], out int minutes) || minutes < 0) return -1;
                seconds += minutes * 60d;
            }
            if (seconds > editor.Duration + .001) return -1;
            if (text.Trim() == Scope.Time(editor.Duration) && seconds > 0) return editor.Frames;
            return Math.Min(editor.Frames, (long)Math.Round(seconds * editor.Rate));
        }
        selection = sender == From ? selection with { Start = Parse(From.Text) }
            : selection with { End = Parse(Until.Text) };
        if (selection.Start < 0 || selection.Length <= 0) { ShowRange(); return; }
        RefreshSelection();
    }
    void SelectAllAudio(object sender, RoutedEventArgs e)
    {
        if (editor == null) return;
        SetSelection(editor.All);
        EditScope.SetZoom(1);
    }
    void ResetEditor(object sender, RoutedEventArgs e)
    {
        SelectAllAudio(sender, e);
        Normalize.IsChecked = false;
        InMs.Text = OutMs.Text = Gain.Text = "0";
        PaddingMs.Text = "80";
        Threshold.Text = "-45";
        GainChanged(sender, e);
    }
    void NormalizeChanged(object sender, RoutedEventArgs e)
    {
        if (Gain != null) Gain.IsEnabled = Normalize.IsChecked != true;
        GainChanged(sender, e);
    }

    static double Number(string text, double min, double max, string field)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ||
            !double.IsFinite(n) || n < min || n > max)
            throw new ArgumentException(T($"{field}范围为 {min} 至 {max}。", $"{field} must be between {min} and {max}."));
        return n;
    }

    Effects CurrentEffects() => new(Normalize.IsChecked == true ? 0 : Number(Gain.Text, -96, 60, T("增益", "Gain (dB)")),
        Normalize.IsChecked == true, (int)Number(InMs.Text, 0, 60000, T("淡入时长", "Fade-in duration (ms)")),
        (int)Number(OutMs.Text, 0, 60000, T("淡出时长", "Fade-out duration (ms)")));

    void GainChanged(object sender, RoutedEventArgs e)
    {
        if (editor == null || GainNote == null) return;
        StopPlayback();
        ShowGainNote();
    }

    void ShowGainNote()
    {
        if (editor == null) return;
        bool risky = Normalize.IsChecked != true && double.TryParse(Gain.Text, NumberStyles.Float,
            CultureInfo.InvariantCulture, out var db) && editor.Peak * Math.Pow(10, db / 20) > 1;
        GainNote.SetResourceReference(ForegroundProperty, risky ? "Pink" : "Muted");
        GainNote.Text = risky ? T("可能削波。处理时将按选区峰值限制增益，原样复制保留浮点余量。",
            "Gain is limited to prevent clipping. Unchanged copies keep float headroom.")
            : T($"选区将另存为 {editor.PreferredBits} bit WAV，不改变原件。",
                $"Saves a new {editor.PreferredBits}-bit WAV and keeps the original.");
    }

    async void EditorOpen(object sender, RoutedEventArgs e)
    {
        if (editing == null && OpenAudio(this, false).FirstOrDefault() is { } file)
            await LoadEditor(file);
    }
    async Task EditOperation(string zh, string en, Func<CancellationToken, Task> action)
    {
        if (editing != null) { EditorInfo("请先等待当前任务完成。", "Wait for the current operation to finish."); return; }
        StopPlayback();
        var cancel = editing = new();
        SelectAllButton.IsEnabled = PlayPanel.IsEnabled = EffectPanel.IsEnabled = SelectionPanel.IsEnabled = ChooseEdit.IsEnabled =
            EditScope.IsHitTestVisible = EditEmpty.IsEnabled = false;
        UpdateEditButtons();
        Export.IsEnabled = true;
        EditorInfo(zh, en);
        try { await playbackTask; await action(cancel.Token); }
        catch (OperationCanceledException) { EditorInfo("操作已取消，未提交不完整的文件。", "Canceled. No partial file was saved."); }
        catch (Exception ex) { Fail("editing", ex); }
        finally
        {
            cancel.Dispose();
            editing = null;
            UpdateEditButtons();
            ChooseEdit.IsEnabled = EditScope.IsHitTestVisible = EditEmpty.IsEnabled = true;
            SelectAllButton.IsEnabled = PlayPanel.IsEnabled = EffectPanel.IsEnabled = SelectionPanel.IsEnabled = Export.IsEnabled = editor != null;
        }
    }
    internal Task LoadEditor(string path) => EditOperation("正在解析音频与波形…", "Loading audio and building the waveform…", async token =>
    {
        var loaded = await Task.Run(() => new Editor(path, token));
        try { editor?.Dispose(); }
        catch (Exception ex) { App.Fault("old-preview", ex); }
        editor = loaded;
        editFile = path;
        EditEmpty.Visibility = Visibility.Collapsed;
        EditTitle.Text = Path.GetFileName(path);
        EditTitle.ToolTip = path;
        ShowEditInfo(loaded);
        EditScope.Duration = loaded.Duration;
        EditScope.Update(loaded.Peaks[0], loaded.Peaks[1]);
        ResetEditor(this, new());
        EditorInfo("拖动波形选择保留范围。试听包含增益和淡化，导出前不会修改音频。",
            "Drag to select the audio to keep. Preview gain and fades before exporting to a new file.");
    });

    async void FindSilence(object sender, RoutedEventArgs e)
    {
        if (editor is not { } active) return;
        await EditOperation("正在查找首尾静音…", "Detecting silence at the start and end…", async token =>
        {
            double threshold = Number(Threshold.Text, -120, 0, T("阈值", "Threshold (dB)"));
            int padding = (int)Number(PaddingMs.Text, 0, 60000, T("保留边缘", "Padding (ms)"));
            var range = await Task.Run(() => active.Detect(threshold, padding, token));
            if (range == null)
            {
                EditorInfo("没有高于阈值的声音，原选区已保留。", "No audio exceeded the threshold. The selection is unchanged.", true);
                return;
            }
            SetSelection(range.Value);
            EditScope.SetZoom(1);
            EditorInfo("已预览去除首尾静音后的选区。可试听并调整，确认后点击导出。",
                "The selection excludes silence at both ends. Preview or adjust it before exporting.");
        });
    }
    async void ExportEdit(object sender, RoutedEventArgs e)
    {
        if (editing != null) { editing.Cancel(); return; }
        if (editor is not { } active) return;
        var save = new SaveFileDialog { Filter = T("WAV 音频|*.wav", "WAV audio|*.wav"), AddExtension = true, DefaultExt = ".wav",
            OverwritePrompt = false, Title = T("另存选区 · 同名自动编号", "Save selection · Duplicate names are numbered"),
            FileName = Path.GetFileNameWithoutExtension(editFile) + T(" - 选区.wav", " - Selection.wav") };
        if (Directory.Exists(RecordingDir)) save.InitialDirectory = RecordingDir;
        if (save.ShowDialog(this) != true) return;
        await EditOperation("正在导出选区…", "Exporting selection…", async token =>
        {
            var effects = CurrentEffects();
            string target = Path.ChangeExtension(save.FileName, ".wav");
            var range = selection;
            var result = await Task.Run(() => active.Render(range, effects, target, active.PreferredBits, token));
            AddHistory(result.Path);
            string name = Path.GetFileName(result.Path);
            EditorInfo($"已导出 {name}   ·   {result.Frames:N0} 帧   ·   {(result.Protected ? "防削波，" : "")}实际增益 {result.GainDb:F2} dB",
                $"Exported {name}   ·   {EnglishFrames(result.Frames)}   ·   {(result.Protected ? "Clipping prevented, " : "")}applied gain {result.GainDb:F2} dB");
        });
    }

    async void Split(object sender, RoutedEventArgs e)
    {
        if (editor is not { } active || selection.Start < 1) return;
        var dir = PickFolder(this, RecordingDir);
        if (dir == null) return;
        long cut = selection.Start;
        await EditOperation("正在从选区起点分割…", "Splitting at the start of the selection…", async token =>
        {
            selection.Check(active.Frames);
            string stem = Path.Combine(dir, Path.GetFileNameWithoutExtension(editFile));
            var first = await Task.Run(() => active.Render(new(0, cut), new(), stem + " - 01.wav", active.PreferredBits, token));
            AddHistory(first.Path);
            var last = await Task.Run(() => active.Render(new(cut, active.Frames), new(), stem + " - 02.wav", active.PreferredBits, token));
            AddHistory(last.Path);
            EditorInfo("已从起点分割为两段 WAV。分割不应用选区效果。",
                "Saved two WAV files split at the selection start. Selection effects were skipped.");
        });
    }


    void PreviewAudio(object sender, RoutedEventArgs e) => Preview(false);
    void PreviewSeam(object sender, RoutedEventArgs e) => Preview(true);
    void Preview(bool seam)
    {
        if (listening != null) { StopPlayback(); return; }
        if (editor is not { } active || !playbackTask.IsCompleted || editing != null || changing) return;
        if (capture != null && !Confirm(T("正在录音，试听声音也可能被录入。继续试听？",
            "Recording is in progress and may capture the preview. Play it anyway?"))) return;
        try
        {
            selection.Check(active.Frames);
            var effects = CurrentEffects();
            var cancel = listening = new();
            loop = seam;
            previewStart = (double)selection.Start / active.Rate;
            previewLength = (double)selection.Length / active.Rate;
            UpdateEditButtons();
            EditorInfo("正在准备试听…", "Preparing playback…");
            playbackTask = PlayAsync(active, selection, effects, seam, cancel);
        }
        catch (Exception ex) { Fail("preview", ex); }
    }

    async Task PlayAsync(Editor active, Selection range, Effects effects, bool seam, CancellationTokenSource stop)
    {
        try
        {
            await Task.Run(() =>
            {
                using var output = new Playback(active.Rate, active.Channels, stop.Token);
                active.Play(range, effects, output, stop.Token, seam, (gain, limit) =>
                {
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (listening != stop || stop.IsCancellationRequested) return;
                        player = output;
                        EditorInfo((seam ? "循环试听结尾与开头各最多两秒" : "正在试听选区") +
                            $"   ·   {(limit ? "防削波，" : "")}实际增益 {gain:F2} dB",
                            (seam ? "Looping up to two seconds from each end" : "Playing selection") +
                            $"   ·   {(limit ? "Clipping prevented, " : "")}applied gain {gain:F2} dB");
                    });
                });
            });
            if (!stop.IsCancellationRequested) EditorInfo("试听结束。", "Playback finished.");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) { Fail("playback", ex); }
        finally
        {
            listening = null;
            player = null;
            stop.Dispose();
            EditScope.CursorAt = -1;
            EditScope.InvalidateVisual();
            UpdateEditButtons();
        }
    }
    void UpdatePlayback()
    {
        if (player == null || editor == null) return;
        double pos = (double)player.PlayedFrames / editor.Rate;
        if (loop)
        {
            double edge = Math.Min(2, previewLength);
            pos %= 2 * edge;
            pos = pos < edge ? previewLength - edge + pos : pos - edge;
        }
        EditScope.CursorAt = (previewStart + pos) / editor.Duration;
        EditScope.InvalidateVisual();
    }
    void StopPlayback()
    {
        if (listening == null || listening.IsCancellationRequested) return;
        listening.Cancel();
        EditorInfo("试听已停止。", "Playback stopped.");
    }
}
