using LilierAudio.Core;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LilierAudio.App;

internal sealed class Job(string path) : INotifyPropertyChanged
{
    public string File { get; } = path;
    public string Name => Path.GetFileName(File);
    public string Source { get; private set; } = "读取中…";
    public string Target { get; set; } = "WAV";
    public string State { get; private set; } = "等待";
    public int Percent { get; private set; }
    public string Detail { get; private set; } = "";
    public Brush Ink { get; private set; } = Brushes.LightSteelBlue;
    public int Rate { get; private set; }
    public int Channels { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    public void Describe(int rate, int channels)
    {
        Rate = rate;
        Channels = channels;
        Source = $"{Path.GetExtension(File)[1..].ToUpperInvariant()} · {rate / 1000d:0.###}k · {channels}ch";
        Report("等待", 0, "待转换   ·   " + Name);
    }
    public void Report(string status, int percent, string detail, bool failed = false)
    {
        State = status;
        Percent = percent;
        Detail = detail;
        if (failed && Rate == 0) Source = "无法读取";
        Ink = failed ? Brushes.LightSalmon : percent == 100 ? Brushes.Aquamarine : Brushes.LightSteelBlue;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}

public partial class MainWindow
{
    readonly ObservableCollection<Job> jobs = [];
    readonly List<string> available = [".wav"];
    string outputDir = "";
    internal const string OggLabel = "OGG · Vorbis";
    int[] rates = [0], qualities = [0];
    bool loadingJobs, probing, resetting;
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
        CountLabel.Text = "0 个文件";
        FormatHint.Text = "正在检测系统编码器及本地 Vorbis 组件…";
        SettingsButton.IsEnabled = false;
    }

    async Task DetectFormats()
    {
        var absent = new List<string>();
        foreach (string ext in new[] { ".mp3", ".m4a", ".aac", ".flac", ".ogg" })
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
            else if (ext != ".ogg") absent.Add(ext[1..].ToUpperInvariant());
        }
        string hint = absent.Count > 0 ? $"系统媒体组件未提供 {string.Join("、", absent)} 编码。" : "";
        if (!available.Contains(".ogg")) hint += "本地 Vorbis 组件不可用。";
        FormatHint.Text = hint.Length > 0 ? hint : "同名自动编号。MP4 可提取首条音轨。";
        FormatPanel.IsEnabled = SettingsButton.IsEnabled = true;
        Format.ItemsSource = available.Select(FormatLabel).ToArray();
        Format.SelectedIndex = Math.Max(0, available.IndexOf(prefs.DefaultFormat));
    }

    void FormatChanged(object sender, RoutedEventArgs e)
    {
        if (Format?.SelectedIndex is null or < 0) return;
        resetting = true;
        string ext = TargetFormat;
        rates = ext switch
        {
            ".mp3" => [0, 32000, 44100, 48000],
            ".aac" or ".m4a" => [0, 44100, 48000],
            ".flac" => [0, 44100, 48000, 88200, 96000, 192000],
            ".ogg" => [0, 8000, 16000, 22050, 32000, 44100, 48000],
            _ => [0, 8000, 16000, 22050, 32000, 44100, 48000, 88200, 96000, 192000]
        };
        SampleRate.ItemsSource = rates.Select(r => r == 0 ? "保持原始" : $"{r} Hz").ToArray();
        SampleRate.SelectedIndex = 0;
        foreach (var job in jobs)
        {
            job.Target = QueueTarget(ext);
            if (job.Rate > 0) job.Report("等待", 0, job.Name);
            else job.Report(job.State, job.Percent, job.Detail, true);
        }
        resetting = false;
        ParamsChanged(sender, e);
    }

    async void ParamsChanged(object sender, RoutedEventArgs e)
    {
        if (resetting || SampleRate?.SelectedIndex is null or < 0 || Format?.SelectedIndex is null or < 0) return;
        int version = ++settingsVersion;
        probing = true;
        UpdateQueue();
        string ext = TargetFormat;
        int rate = rates[SampleRate.SelectedIndex], channel = Channel.SelectedIndex;
        Quality.IsEnabled = false;
        try
        {
            if (ext == ".wav")
            {
                QualityTitle.Text = "WAV 位深";
                qualities = [0, 16, 24, 32];
                Quality.ItemsSource = new[] { "自动 · 保留或 24 bit PCM", "16 bit PCM", "24 bit PCM", "32 bit Float" };
                CodecInfo.Text = "保留可直接输出的 WAV 位深。其他输入默认使用 24 bit PCM。";
                Quality.IsEnabled = true;
            }
            else
            {
                QualityTitle.Text = ext switch
                {
                    ".flac" => "编码精度",
                    ".ogg" => "名义码率 · VBR",
                    _ => "音频码率"
                };
                CodecInfo.Text = "正在检测可用参数…";
                var matrix = jobs.Where(j => j.Rate > 0)
                    .Select(j => (r: rate == 0 ? j.Rate : rate, c: channel == 0 ? j.Channels : channel))
                    .DefaultIfEmpty((r: rate == 0 ? 48000 : rate, c: channel == 0 ? 2 : channel)).Distinct().ToArray();
                var probes = await Task.Run(() => matrix.Select(p => Core.Media.Bitrates(ext, p.r, p.c)).ToArray());
                if (settingsVersion != version) return;
                int[] shared = probes.Aggregate((a, b) => a.Intersect(b).ToArray());
                bool lossless = ext == ".flac";
                qualities = lossless ? [0] : [0, .. shared];
                Quality.ItemsSource = qualities.Select(q => lossless ? "16 bit PCM 输入" : q == 0 ? "自动 · 按文件选择" : $"{q} kbps").ToArray();
                Quality.IsEnabled = qualities.Length > 1;
                CodecInfo.Text = probes.Any(p => p.Length == 0) ?
                    "部分文件不支持原始参数。可指定 44.1 / 48 kHz 和立体声后重试。" :
                    ext == ".ogg" ? "本地 Vorbis 编码。实际码率随音频内容变化，重复有损转换会降低音质。" :
                    lossless ? "系统编码器输入为 16 bit，较高位深会量化。" : "只列出队列中各文件共同支持的码率。重复有损编码会损失音质。";
            }
            int requested = preferredQuality.GetValueOrDefault(ext);
            int selected = Array.IndexOf(qualities, requested);
            if (selected < 0) CodecInfo.Text = $"当前参数不支持原选的 {requested} kbps，已改用自动码率。";
            Quality.SelectedIndex = Math.Max(0, selected);
            FormatHint.ToolTip = FormatHint.Text;
        }
        catch (Exception ex) { Fail("capabilities", ex); }
        finally
        {
            if (settingsVersion == version) { probing = false; UpdateQueue(); }
        }
    }
    void QualityChanged(object sender, RoutedEventArgs e)
    {
        if (ready && !probing && !resetting && Quality.SelectedIndex >= 0 && Quality.SelectedIndex < qualities.Length)
            preferredQuality[TargetFormat] = qualities[Quality.SelectedIndex];
        if (ready) UpdateQueue();
    }

    void UpdateQueue()
    {
        CountLabel.Text = $"{jobs.Count} 个文件";
        DropHint.Visibility = jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ConvertButton.IsEnabled = conversion != null || (FormatPanel.IsEnabled && !loadingJobs && jobs.Count > 0 && !probing && Quality.SelectedIndex >= 0);
        QueueTools.IsEnabled = !loadingJobs && conversion == null;
        if (conversion == null) QueueSummary.Text = jobs.Count == 0 ? "等待添加音频" : $"已添加 {jobs.Count} 个文件";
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
        if (conversion != null || loadingJobs) { Info("正在处理队列，请稍后添加。"); return; }
        loadingJobs = true;
        UpdateQueue();
        try
        {
            foreach (string path in paths)
            {
                if (exiting) break;
                var job = new Job(path) { Target = QueueTarget(TargetFormat) };
                jobs.Add(job);
                DropHint.Visibility = Visibility.Collapsed;
                Queue.SelectedItem = job;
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
                    job.Report("读取失败", 0, ex.Message, true);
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
        foreach (Job selected in Queue.SelectedItems.Cast<Job>().ToArray()) jobs.Remove(selected);
        ParamsChanged(sender, e);
    }
    void QueueClear(object sender, RoutedEventArgs e)
    {
        jobs.Clear();
        ParamsChanged(sender, e);
    }
    void QueueSelect(object sender, RoutedEventArgs e)
    {
        if (QueueDetail != null)
            QueueDetail.Text = (Queue.SelectedItem as Job)?.Detail ?? "选择文件可查看详情，所有输出均会自动避让同名文件。";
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

    async void ConvertStart(object sender, RoutedEventArgs e)
    {
        if (conversion != null) { conversion.Cancel(); ConvertButton.Content = "正在取消…"; return; }
        if (!ConvertButton.IsEnabled) return;
        int q = qualities[Quality.SelectedIndex];
        var options = new ExportOptions(TargetFormat, rates[SampleRate.SelectedIndex], Channel.SelectedIndex,
            TargetFormat == ".wav" ? q : 0, TargetFormat == ".wav" ? 0 : q, CopySame.IsChecked == true);
        var cancel = conversion = new();
        bool join = Join.IsChecked == true;
        string directory = outputDir;
        FormatPanel.IsEnabled = QueueTools.IsEnabled = false;
        ConvertButton.Content = "取消转换";
        int success = 0, fail = 0;
        try
        {
            foreach (Job j in jobs) j.Report("等待", 0, j.Name);
            Job[][] groups = join ? [jobs.ToArray()] : jobs.Select(x => new[] { x }).ToArray();
            foreach (var group in groups)
            {
                if (cancel.IsCancellationRequested) break;
                Queue.SelectedItem = group[0];
                Queue.ScrollIntoView(group[0]);
                var paths = group.Select(x => x.File).ToArray();
                try
                {
                    int previous = -1;
                    var progress = new Progress<int>(value =>
                    {
                        if (conversion != cancel || group[0].Percent == 100 ||
                            group[0].State is "失败" or "已取消") return;
                        foreach (var j in group) j.Report($"{value}%", value, "正在转换   ·   " + j.Name);
                        QueueSummary.Text = $"处理进度   {success + fail} / {jobs.Count}     ·     当前 {value}%";
                    });
                    var result = await Task.Run(() => Conversion.Run(paths, directory, options, cancel.Token, p =>
                    {
                        int now = (int)(Math.Clamp(p, 0, .99) * 100);
                        if (previous == now) return;
                        previous = now;
                        ((IProgress<int>)progress).Report(now);
                    }));
                    string state = result.Copied ? "已直接复制" : join ? "已拼接" : "已转换";
                    if (result.Overload > 0) state += " · 超峰";
                    string quality = options.Extension == ".ogg" && result.Kbps > 0
                        ? $"   ·   名义 {result.Kbps} kbps · VBR"
                        : result.Kbps > 0 ? $"   ·   {result.Kbps} kbps" : result.Bits > 0 ? $"   ·   {result.Bits} bit" : "";
                    foreach (var j in group) j.Report(state, 100, $"{state}   ·   {result.Rate} Hz   ·   {result.Channels} 声道{quality}\n{result.Path}");
                    success += group.Length;
                    AddHistory(result.Path);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    App.Fault("convert", ex);
                    fail += group.Length;
                    foreach (var j in group) j.Report("失败", 0, ex.Message, true);
                }
                QueueSelect(this, e);
            }
            if (cancel.IsCancellationRequested)
                foreach (var j in jobs.Where(x => x.Percent != 100 && x.State != "失败"))
                    j.Report("已取消", 0, "未提交不完整文件。");
        }
        finally
        {
            var summary = $"成功 {success}   ·   失败 {fail}   ·   取消 {jobs.Count - success - fail}";
            cancel.Dispose();
            conversion = null;
            ConvertButton.Content = "开始转换";
            FormatPanel.IsEnabled = true;
            UpdateQueue();
            QueueSummary.Text = summary;
            Info("转换队列   " + summary, fail > 0);
        }
    }
}
