using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace LilierAudio.App;

public sealed class Scope : FrameworkElement
{
    static readonly Brush Ice = Frozen("#69DAFF"), Iris = Frozen("#91A5FF"), Muted = Frozen("#92A8C0");
    static readonly Brush GridInk = Frozen("#1B3042"), Mark = Frozen("#3C688B");
    static readonly Brush Wash = Frozen("#194FBBFF"), Shade = Frozen("#930B111C");
    static readonly Typeface Mono = new("Consolas");
    static SolidColorBrush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public bool Interactive { get; set; }
    public double Zoom { get; private set; } = 1;
    public double Offset { get; private set; }
    public double Start { get; private set; }
    public double End { get; private set; } = 1;
    public double Duration { get; set; }
    public double CursorAt { get; set; } = -1;
    public float[] Left { get; private set; } = [];
    public float[] Right { get; private set; } = [];
    public event Action? RangeChanged, ViewChanged;
    double anchor;
    public Scope() => ClipToBounds = true;

    public void Update(float[] left, float[] right)
    {
        (Left, Right) = (left, right);
        InvalidateVisual();
    }

    public void Select(double start, double end)
    {
        (Start, End) = (Math.Clamp(start, 0, 1), Math.Clamp(end, 0, 1));
        InvalidateVisual();
    }

    public void SetZoom(double value, double? center = null)
    {
        var mid = center ?? (Start + End) / 2;
        Zoom = Math.Clamp(value, 1, 128);
        Pan(mid - .5 / Zoom);
    }

    public void Pan(double offset)
    {
        Offset = Math.Clamp(offset, 0, 1 - 1 / Zoom);
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    double X(double x) => 32 + (x - Offset) * Zoom * (ActualWidth - 46);
    double At(MouseEventArgs e) => Math.Clamp(Offset +
        (e.GetPosition(this).X - 32) / Math.Max(1, ActualWidth - 46) / Zoom, Offset, Offset + 1 / Zoom);

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (!Interactive || Duration <= 0) return;
        SetZoom(Zoom * (e.Delta > 0 ? 2 : .5), At(e));
        e.Handled = true;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!Interactive || Duration <= 0) return;
        var x = e.GetPosition(this).X;
        anchor = Math.Abs(x - X(Start)) < 9 ? End : Math.Abs(x - X(End)) < 9 ? Start : At(e);
        CaptureMouse();
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!Interactive || !IsMouseCaptured) return;
        double point = At(e);
        if (Math.Abs(point - anchor) < .000001) return;
        Select(Math.Min(point, anchor), Math.Max(point, anchor));
        RangeChanged?.Invoke();
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    public static string Time(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 100 || h < 60) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Line(Brush b, double x, double y, double x2, double y2, double thickness = 1)
            => dc.DrawLine(new Pen(b, thickness), new(x, y), new(x2, y2));
        void Label(string s, double x, double y, Brush color, double size = 12)
            => dc.DrawText(new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Mono, size, color, dpi), new(x, y));
        double right = w - 14, top = 28, bottom = h - 11, band = (bottom - top) / 2;
        dc.DrawRectangle(Frozen("#0C1622"), null, new(0, 0, w, h));
        int steps = Interactive && w >= 510 ? 6 : w > 800 ? 8 : 4;
        for (int i = 0; i <= steps * 4; i++)
        {
            double fraction = i / (steps * 4d);
            double x = Math.Round(32 + fraction * (right - 32)) + .5;
            if (i % 4 == 0)
            {
                Line(GridInk, x, top, x, bottom);
                string label = Interactive
                    ? Time((Offset + fraction / Zoom) * Duration)[..^1]
                    : i == steps * 4 ? "0 s" : $"{(fraction - 1) * 4:0.#} s";
                Label(label, Math.Clamp(x - label.Length * 3.1, 6, w - label.Length * 6.35 - 6), 6, Muted, 11);
            }
            Line(Mark, x, top - (i % 4 == 0 ? 5 : 2), x, top);
        }
        for (int i = 0; i <= 8; i++)
        {
            double y = Math.Round(top + i * band / 4) + .5;
            Line(GridInk, 32, y, right, y);
        }
        void DrawChannel(int ch, float[] data, Brush color)
        {
            double mid = Math.Round(top + (ch + .5) * band) + .5;
            Label(ch == 0 ? "L" : "R", 11, mid - 8, color, 13);
            Line(color, 32, mid, right, mid, .85);
            if (data.Length == 0) return;
            int cols = Math.Max(1, (int)(right - 32));
            var wave = new StreamGeometry();
            using (var g = wave.Open())
            {
                double[] envelope = new double[cols];
                g.BeginFigure(new(32, mid), true, true);
                for (int i = 0; i < cols; i++)
                {
                    int from = Math.Clamp((int)((Offset + i / (Zoom * cols)) * data.Length), 0, data.Length - 1);
                    int to = Math.Clamp((int)((Offset + (i + 1) / (Zoom * cols)) * data.Length), from + 1, data.Length);
                    float max = 0;
                    for (int j = from; j < to; j++) max = Math.Max(max, data[j]);
                    // Square-root display keeps low levels legible. Numeric meters use dBFS.
                    envelope[i] = Math.Sqrt(Math.Min(1, max)) * (.47 * band);
                    g.LineTo(new(32 + i, mid - envelope[i]), false, false);
                }
                for (int i = cols - 1; i >= 0; i--)
                    g.LineTo(new(32 + i, mid + envelope[i]), false, false);
            }
            wave.Freeze();
            dc.DrawGeometry(color, null, wave);
        }
        DrawChannel(0, Left, Ice);
        DrawChannel(1, Right, Iris);
        if (Interactive && Duration > 0)
        {
            double a = Math.Clamp(X(Start), 32, right), b = Math.Clamp(X(End), a, right);
            dc.DrawRectangle(Shade, null, new(32, top, a - 32, bottom - top));
            dc.DrawRectangle(Wash, null, new(a, top, b - a, bottom - top));
            dc.DrawRectangle(Shade, null, new(b, top, right - b, bottom - top));
            foreach (double x in new[] { X(Start), X(End) })
            {
                if (x < 31.9 || x > right + .1) continue;
                Line(Ice, x, top, x, bottom, 1.5);
                dc.DrawRoundedRectangle(Ice, null, new(x - 3.5, top - 1, 7, 15), 2, 2);
                dc.DrawRoundedRectangle(Ice, null, new(x - 3.5, bottom - 15, 7, 15), 2, 2);
            }
            if (CursorAt >= 0 && X(CursorAt) >= 32 && X(CursorAt) <= right)
                Line(Brushes.White, X(CursorAt), top, X(CursorAt), bottom, 2);
        }
    }
}
