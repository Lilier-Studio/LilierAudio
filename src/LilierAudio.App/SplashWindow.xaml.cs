using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace LilierAudio.App;

public partial class SplashWindow : Window
{
    readonly bool preview;

    internal SplashWindow(bool preview = false, bool? english = null)
    {
        InitializeComponent();
        this.preview = preview;
        bool useEnglish = english ?? English;
        if (useEnglish)
        {
            Title = "Lilier Audio · Splash";
            Status.Text = "Loading audio workspace…";
            Dismiss.ToolTip = "Close preview (Esc)";
            System.Windows.Automation.AutomationProperties.SetName(Dismiss, "Close preview");
            System.Windows.Automation.AutomationProperties.SetName(Artwork, "Lilier wearing headphones at a studio microphone");
        }
        VersionLabel.Text = "v" + typeof(App).Assembly.GetName().Version!.ToString(3);
        Wave.Data = CreateWave();
        var area = SystemParameters.WorkArea;
        if (area.Width > 0 && area.Height > 0)
        {
            double factor = Math.Min(1, Math.Min(area.Width / Width, area.Height / Height));
            Width *= factor;
            Height *= factor;
        }
        if (preview)
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Dismiss.Visibility = Visibility.Visible;
            Activity.Visibility = Visibility.Collapsed;
            Studio.Text = useEnglish ? "© 2026 利莉尔文化传媒 · Lilier" : "© 2026 利莉尔文化传媒 · 保留品牌与形象权益";
            Status.Text = useEnglish ? "Keep this splash screen intact." : "允许修改自研源码，启动页须原样保留。";
        }
    }

    internal void SetStatus(string text)
    {
        if (!preview) Status.Text = text;
    }

    // Continue the sound wave from the artwork into the title area.
    static StreamGeometry CreateWave()
    {
        var wave = new StreamGeometry();
        using (var pen = wave.Open())
        {
            for (int n = 0; n < 12; n++)
            {
                for (int x = 0; x <= 370; x += 2)
                {
                    double envelope = 10 + 23 * Math.Exp(-Math.Pow((x - 165) / 70d, 2));
                    double y = 213 + envelope * Math.Sin(x / 38d + n * .21) * Math.Cos(x / 90d - .64 + n * .09);
                    if (x == 0) pen.BeginFigure(new Point(x, y), false, false);
                    else pen.LineTo(new Point(x, y), true, true);
                }
            }
        }
        wave.Freeze();
        return wave;
    }

    void MovePanel(object sender, MouseButtonEventArgs e)
    {
        if (preview && e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    void HandleKey(object sender, KeyEventArgs e)
    {
        if (preview && e.Key == Key.Escape) { e.Handled = true; Close(); }
    }

    void DismissPreview(object sender, RoutedEventArgs e) => Close();
}
