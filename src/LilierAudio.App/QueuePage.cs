using LilierAudio.Core;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace LilierAudio.App;

internal enum JobStage { Waiting, ReadFailed, Converting, Copied, Joined, Converted, Failed, Canceled }

internal sealed class Job(string path) : INotifyPropertyChanged
{
    ExportResult? result;
    string? error;
    bool unreadable;

    public string File { get; } = path;
    public string Name => Path.GetFileName(File);
    public string Source => Rate > 0
        ? $"{Path.GetExtension(File)[1..].ToUpperInvariant()} · {Rate / 1000d:0.###}k · {Channels}ch"
        : unreadable ? T("无法读取", "Unreadable") : T("读取中…", "Reading…");
    public string Target { get; set; } = "WAV";
    public JobStage Stage { get; private set; }
    public string State => (Stage switch
    {
        JobStage.ReadFailed => T("读取失败", "Read failed"),
        JobStage.Converting => $"{Percent}%",
        JobStage.Copied => T("已直接复制", "Copied"),
        JobStage.Joined => T("已拼接", "Joined"),
        JobStage.Converted => T("已转换", "Converted"),
        JobStage.Failed => T("失败", "Failed"),
        JobStage.Canceled => T("已取消", "Canceled"),
        _ => T("等待", "Waiting")
    }) + (result?.Overload > 0 ? T(" · 超峰", " · OVER") : "");
    public int Percent { get; private set; }
    public string Detail
    {
        get
        {
            if (result is { } output)
            {
                string quality = output.Kbps > 0
                    ? Path.GetExtension(output.Path).Equals(".ogg", StringComparison.OrdinalIgnoreCase)
                        ? $"   ·   {T("名义", "Nominal")} {output.Kbps} kbps · VBR" : $"   ·   {output.Kbps} kbps"
                    : output.Bits > 0 ? $"   ·   {output.Bits} bit" : "";
                string unit = T("声道", output.Channels == 1 ? "channel" : "channels");
                string peak = output.Overload > 0 ? T("   ·   峰值超过 0 dBFS", "   ·   Peak above 0 dBFS") : "";
                return $"{State}   ·   {output.Rate} Hz   ·   {output.Channels} {unit}{quality}{peak}\n{output.Path}";
            }
            return Stage switch
            {
                JobStage.ReadFailed or JobStage.Failed => $"{State}   ·   {error}",
                JobStage.Converting => T("正在转换", "Converting") + "   ·   " + Name,
                JobStage.Canceled => T("未提交不完整文件。", "No partial file was saved."),
                _ => T("待转换", "Waiting to convert") + "   ·   " + Name
            };
        }
    }
    public Brush Ink { get; private set; } = Brushes.LightSteelBlue;
    public int Rate { get; private set; }
    public int Channels { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    public void Describe(int rate, int channels)
    {
        Rate = rate;
        Channels = channels;
        Report(JobStage.Waiting);
    }

    public void Report(JobStage stage, int percent = 0, ExportResult? output = null, string? message = null)
    {
        Stage = stage;
        Percent = percent;
        result = output;
        error = message;
        bool failed = stage is JobStage.ReadFailed or JobStage.Failed;
        if (failed && Rate == 0) unreadable = true;
        Ink = failed ? Brushes.LightSalmon : percent == 100 ? Brushes.Aquamarine : Brushes.LightSteelBlue;
        RefreshText();
    }

    public void RefreshText() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

public partial class MainWindow
{
    readonly ObservableCollection<Job> jobs = [];
    readonly List<string> available = [".wav"];
    string outputDir = "";
    internal const string OggLabel = "OGG · Vorbis";
    int[] rates = [0], qualities = [0];
    bool loadingJobs, probing, resetting, formatsDetected, unsupportedParams, probeFailed;
    int? fallbackKbps;
    (int Success, int Failed, int Canceled)? queueResult;
    (int Processed, int Percent)? queueProgress;
    string? queueNotice;
    int settingsVersion;
    readonly Dictionary<string, int> preferredQuality = [];
    CancellationTokenSource? conversion;
    string TargetFormat => Format.SelectedIndex >= 0 ? available[Format.SelectedIndex] : ".wav";
    static string QueueTarget(string ext) => ext == ".ogg" ? OggLabel : ext[1..].ToUpperInvariant();
    static string FormatLabel(string ext) => ext switch
    {
        ".mp3" => "MP3",
        ".aac" => "AAC    ·    ADTS",
        ".m4a" => "M4A    ·    AAC",
        ".flac" => "FLAC    ·    16 bit",
        ".ogg" => OggLabel,
        _ => "WAV    ·    PCM / Float"
    };

    void SetupConversion()
    {
        Queue.ItemsSource = jobs;
        Format.ItemsSource = new[] { FormatLabel(".wav") };
        Format.SelectedIndex = 0;
        UpdateFormatHint();
        UpdateQueue();
        SettingsButton.IsEnabled = false;
    }

    async Task DetectFormats()
    {
        foreach (string ext in SystemFormats.Append(".ogg"))
        {
            // A missing Windows media feature must not disable the local Vorbis path.
            bool ok = false;
            try
            {
                ok = await Task.Run(() =>
                    new[] { (48000, 2), (44100, 2), (48000, 1), (44100, 1) }
                    .Any(p => Core.Media.Bitrates(ext, p.Item1, p.Item2).Length > 0));
            }
            catch (Exception ex) { App.Fault("codec-probe", ex); }
            if (ok) available.Add(ext);
        }
        formatsDetected = true;
        UpdateFormatHint();
        FormatPanel.IsEnabled = SettingsButton.IsEnabled = true;
        Format.ItemsSource = available.Select(FormatLabel).ToArray();
        Format.SelectedIndex = Math.Max(0, available.IndexOf(prefs.DefaultFormat));
    }

    static readonly string[] SystemFormats = [".mp3", ".m4a", ".aac", ".flac"];

    void UpdateFormatHint()
    {
        string missing = string.Join(T("、", ", "), SystemFormats.Except(available).Select(QueueTarget));
        string hint = missing.Length == 0 ? "" : T($"系统媒体组件未提供 {missing} 编码。", $"Windows encoders unavailable for {missing}. ");
        if (!available.Contains(".ogg")) hint += T("本地 Vorbis 组件不可用。", "Local Vorbis encoder unavailable.");
        FormatHint.ToolTip = FormatHint.Text = !formatsDetected
            ? T("正在检测系统编码器及本地 Vorbis 组件…", "Checking Windows and local Vorbis encoders…")
            : hint.Length > 0 ? hint.TrimEnd()
            : T("同名自动编号。MP4 可提取首条音轨。", "Duplicate names are numbered. MP4 uses the first audio track.");
    }

    void SetRateOptions(int index)
    {
        SampleRate.ItemsSource = rates.Select(r => r == 0 ? T("保持原始", "Original") : $"{r} Hz").ToArray();
        SampleRate.SelectedIndex = index;
    }

    void RefreshQueueLanguage()
    {
        // Only relabel the controls. SelectionChanged must not trigger another probe or clear results.
        resetting = true;
        try
        {
            SetRateOptions(SampleRate.SelectedIndex);
            SetQualityOptions(Quality.SelectedIndex);
        }
        finally { resetting = false; }
        UpdateFormatHint();
        UpdateCodecText();
        foreach (var job in jobs) job.RefreshText();
        UpdateQueue();
        if (queueResult != null && Message.Text == queueNotice) ShowQueueResult();
    }

    void FormatChanged(object sender, RoutedEventArgs e)
    {
        if (resetting || Format?.SelectedIndex is null or < 0) return;
        resetting = true;
        queueResult = null;
        string ext = TargetFormat;
        rates = ext switch
        {
            ".mp3" => [0, 32000, 44100, 48000],
            ".aac" or ".m4a" => [0, 44100, 48000],
            ".flac" => [0, 44100, 48000, 88200, 96000, 192000],
            ".ogg" => [0, 8000, 16000, 22050, 32000, 44100, 48000],
            _ => [0, 8000, 16000, 22050, 32000, 44100, 48000, 88200, 96000, 192000]
        };
        SetRateOptions(0);
        foreach (var job in jobs)
        {
            job.Target = QueueTarget(ext);
            if (job.Rate > 0) job.Report(JobStage.Waiting);
            else job.RefreshText();
        }
        resetting = false;
        ParamsChanged(sender, e);
    }

    void SetQualityOptions(int index)
    {
        string ext = TargetFormat;
        Quality.ItemsSource = qualities.Select(q => ext switch
        {
            ".wav" => q == 0 ? T("自动 · 保留或 24 bit PCM", "Auto · Original or 24-bit PCM")
                : q == 32 ? "32 bit Float" : $"{q} bit PCM",
            ".flac" => T("16 bit PCM 输入", "16-bit PCM input"),
            _ => q == 0 ? T("自动 · 按文件选择", "Auto · Per file") : $"{q} kbps"
        }).ToArray();
        Quality.SelectedIndex = index;
    }

    void UpdateCodecText()
    {
        string ext = TargetFormat;
        QualityTitle.Text = ext switch
        {
            ".wav" => T("WAV 位深", "WAV bit depth"),
            ".flac" => T("编码精度", "Encoder bit depth"),
            ".ogg" => T("名义码率 · VBR", "Nominal bitrate · VBR"),
            _ => T("音频码率", "Audio bitrate")
        };
        if (probing) CodecInfo.Text = T("正在检测可用参数…", "Checking available settings…");
        else if (probeFailed) CodecInfo.Text = T("无法检测可用参数。请更改设置后重试。", "Could not check the encoder. Change the settings and try again.");
        else if (fallbackKbps is { } requested)
            CodecInfo.Text = T($"当前参数不支持原选的 {requested} kbps，已改用自动码率。", $"{requested} kbps is unavailable with these settings. Switched to Auto.");
        else if (unsupportedParams)
            CodecInfo.Text = T("部分文件不支持原始参数。可指定 44.1 / 48 kHz 和立体声后重试。",
                "Some inputs need different settings. Try stereo at 44.1 or 48 kHz.");
        else CodecInfo.Text = ext switch
        {
            ".wav" => T("保留可直接输出的 WAV 位深。其他输入默认使用 24 bit PCM。",
                "Keeps supported WAV bit depths. Other inputs default to 24-bit PCM."),
            ".ogg" => T("本地 Vorbis 编码。实际码率随音频内容变化，重复有损转换会降低音质。",
                "Local Vorbis encoder. Bitrate varies by content. Re-encoding can reduce quality."),
            ".flac" => T("系统编码器输入为 16 bit，较高位深会量化。",
                "The Windows encoder converts higher bit depths to 16-bit PCM."),
            _ => T("只列出队列中各文件共同支持的码率。重复有损编码会损失音质。",
                "Only bitrates supported by all files are listed. Re-encoding can reduce quality.")
        };
    }

    async void ParamsChanged(object sender, RoutedEventArgs e)
    {
        if (resetting || SampleRate?.SelectedIndex is null or < 0 || Format?.SelectedIndex is null or < 0) return;
        int version = ++settingsVersion;
        probing = true;
        unsupportedParams = probeFailed = false;
        fallbackKbps = null;
        UpdateQueue();
        string ext = TargetFormat;
        int rate = rates[SampleRate.SelectedIndex], channel = Channel.SelectedIndex;
        Quality.IsEnabled = false;
        try
        {
            if (ext == ".wav")
            {
                qualities = [0, 16, 24, 32];
            }
            else
            {
                qualities = [0];
                SetQualityOptions(-1);
                UpdateCodecText();
                var matrix = jobs.Where(j => j.Rate > 0)
                    .Select(j => (r: rate == 0 ? j.Rate : rate, c: channel == 0 ? j.Channels : channel))
                    .DefaultIfEmpty((r: rate == 0 ? 48000 : rate, c: channel == 0 ? 2 : channel)).Distinct().ToArray();
                var probes = await Task.Run(() => matrix.Select(p => Core.Media.Bitrates(ext, p.r, p.c)).ToArray());
                if (settingsVersion != version) return;
                int[] shared = probes.Aggregate((a, b) => a.Intersect(b).ToArray());
                qualities = ext == ".flac" ? [0] : [0, .. shared];
                unsupportedParams = probes.Any(p => p.Length == 0);
            }
            int requested = preferredQuality.GetValueOrDefault(ext);
            int selected = Array.IndexOf(qualities, requested);
            if (selected < 0) fallbackKbps = requested;
            SetQualityOptions(Math.Max(0, selected));
            Quality.IsEnabled = qualities.Length > 1;
        }
        catch (Exception ex)
        {
            if (settingsVersion != version) return;
            probeFailed = true;
            Fail("capabilities", ex);
        }
        finally
        {
            if (settingsVersion == version)
            {
                probing = false;
                UpdateCodecText();
                UpdateQueue();
            }
        }
    }
    void QualityChanged(object sender, RoutedEventArgs e)
    {
        if (!ready || probing || resetting || Quality.SelectedIndex < 0 || Quality.SelectedIndex >= qualities.Length) return;
        preferredQuality[TargetFormat] = qualities[Quality.SelectedIndex];
        fallbackKbps = null;
        UpdateCodecText();
        UpdateQueue();
    }

    void UpdateQueueSummary()
    {
        if (queueResult is { } result)
            QueueSummary.Text = T($"成功 {result.Success}   ·   失败 {result.Failed}   ·   取消 {result.Canceled}",
                $"Succeeded {result.Success}   ·   Failed {result.Failed}   ·   Canceled {result.Canceled}");
        else if (queueProgress is { } progress)
            QueueSummary.Text = T($"处理进度   {progress.Processed} / {jobs.Count}     ·     当前 {progress.Percent}%",
                $"Processed {progress.Processed} / {jobs.Count}   ·   Current {progress.Percent}%");
        else QueueSummary.Text = jobs.Count == 0 ? T("等待添加音频", "Waiting for files")
            : T($"已添加 {jobs.Count} 个文件", jobs.Count == 1 ? "1 file added" : $"{jobs.Count} files added");
    }

    void UpdateQueue()
    {
        CountLabel.Text = T($"{jobs.Count} 个文件", jobs.Count == 1 ? "1 file" : $"{jobs.Count} files");
        DropHint.Visibility = jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ConvertButton.IsEnabled = conversion != null || (FormatPanel.IsEnabled && !loadingJobs && jobs.Count > 0 && !probing && Quality.SelectedIndex >= 0);
        ConvertButton.Content = conversion == null ? T("开始转换", "Start conversion")
            : conversion.IsCancellationRequested ? T("正在取消…", "Canceling…") : T("取消转换", "Cancel conversion");
        QueueTools.IsEnabled = !loadingJobs && conversion == null;
        UpdateQueueSummary();
        QueueSelect(this, new());
    }

    async void QueueOpen(object sender, RoutedEventArgs e)
    {
        if (loadingJobs || conversion != null) return;
        await AddJobs(OpenAudio(this, true));
    }

    internal async Task AddJobs(string[] paths)
    {
        if (paths.Length == 0) return;
        if (conversion != null || loadingJobs) { Info(T("正在处理队列，请稍后添加。", "Wait for the current operation to finish before adding files.")); return; }
        queueResult = null;
        loadingJobs = true;
        UpdateQueue();
        try
        {
            foreach (string path in paths)
            {
                if (exiting) break;
                var job = new Job(path) { Target = QueueTarget(TargetFormat) };
                jobs.Add(job);
                Queue.SelectedItem = job;
                UpdateQueue();
                try
                {
                    var data = await Task.Run(() =>
                    {
                        using var input = Conversion.Open(path);
                        return (input.Rate, input.Channels);
                    });
                    job.Describe(data.Rate, data.Channels);
                }
                catch (Exception ex)
                {
                    job.Report(JobStage.ReadFailed, message: ex.Message);
                    App.Fault("inspect", ex);
                }
            }
        }
        finally
        {
            loadingJobs = false;
            ParamsChanged(this, new());
            UpdateQueue();
        }
    }
    void QueueRemove(object sender, RoutedEventArgs e)
    {
        if (Queue.SelectedItems.Count == 0) return;
        queueResult = null;
        foreach (Job selected in Queue.SelectedItems.Cast<Job>().ToArray()) jobs.Remove(selected);
        ParamsChanged(sender, e);
    }
    void QueueClear(object sender, RoutedEventArgs e)
    {
        queueResult = null;
        jobs.Clear();
        ParamsChanged(sender, e);
    }
    void QueueSelect(object sender, RoutedEventArgs e)
    {
        if (QueueDetail != null)
            QueueDetail.Text = (Queue.SelectedItem as Job)?.Detail
                ?? T("选择文件可查看详情，所有输出均会自动避让同名文件。", "Select a file for details. Existing files are never overwritten.");
    }
    void ShowOutputDir()
    {
        Dest.ToolTip = Dest.Text = outputDir;
        Dest.ScrollToEnd();
    }
    void ChooseConvertDir(object sender, RoutedEventArgs e)
    {
        outputDir = PickFolder(this, outputDir) ?? outputDir;
        ShowOutputDir();
    }
    void QueueFolder(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(outputDir); ShowFolder(outputDir); }
        catch (Exception ex) { Fail("output-dir", ex); }
    }

    void ShowQueueResult()
    {
        queueNotice = T("转换队列", "Conversion queue") + "   " + QueueSummary.Text;
        Info(queueNotice, queueResult?.Failed > 0);
    }

    async void ConvertStart(object sender, RoutedEventArgs e)
    {
        if (conversion != null) { conversion.Cancel(); UpdateQueue(); return; }
        if (!ConvertButton.IsEnabled) return;
        int q = qualities[Quality.SelectedIndex];
        var options = new ExportOptions(TargetFormat, rates[SampleRate.SelectedIndex], Channel.SelectedIndex,
            TargetFormat == ".wav" ? q : 0, TargetFormat == ".wav" ? 0 : q, CopySame.IsChecked == true);
        var cancel = conversion = new();
        bool join = Join.IsChecked == true;
        string directory = outputDir;
        FormatPanel.IsEnabled = false;
        queueResult = null;
        int success = 0, fail = 0;
        try
        {
            foreach (Job j in jobs) j.Report(JobStage.Waiting);
            Job[][] groups = join ? [jobs.ToArray()] : jobs.Select(x => new[] { x }).ToArray();
            foreach (var group in groups)
            {
                if (cancel.IsCancellationRequested) break;
                foreach (var job in group) job.Report(JobStage.Converting);
                Queue.SelectedItem = group[0];
                Queue.ScrollIntoView(group[0]);
                queueProgress = (success + fail, 0);
                UpdateQueue();
                var paths = group.Select(x => x.File).ToArray();
                try
                {
                    int previous = -1;
                    var progress = new Progress<int>(value =>
                    {
                        if (conversion != cancel || group[0].Stage != JobStage.Converting) return;
                        foreach (var j in group) j.Report(JobStage.Converting, value);
                        queueProgress = (success + fail, value);
                        UpdateQueueSummary();
                    });
                    var result = await Task.Run(() => Conversion.Run(paths, directory, options, cancel.Token, p =>
                    {
                        int now = (int)(Math.Clamp(p, 0, .99) * 100);
                        if (previous == now) return;
                        previous = now;
                        ((IProgress<int>)progress).Report(now);
                    }));
                    var state = result.Copied ? JobStage.Copied : join ? JobStage.Joined : JobStage.Converted;
                    foreach (var j in group) j.Report(state, 100, result);
                    success += group.Length;
                    AddHistory(result.Path);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    App.Fault("convert", ex);
                    fail += group.Length;
                    foreach (var j in group) j.Report(JobStage.Failed, message: ex.Message);
                }
                QueueSelect(this, e);
            }
            if (cancel.IsCancellationRequested)
                foreach (var j in jobs.Where(x => x.Stage is JobStage.Waiting or JobStage.Converting))
                    j.Report(JobStage.Canceled);
        }
        finally
        {
            queueResult = (success, fail, jobs.Count - success - fail);
            queueProgress = null;
            cancel.Dispose();
            conversion = null;
            FormatPanel.IsEnabled = true;
            UpdateQueue();
            ShowQueueResult();
        }
    }
}
