using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Brand
{
    // Local, opt-in build utility. Only uses the project's own vector resource.
    internal static void Export()
    {
        var logo = (ImageSource)Application.Current.FindResource("Logo");
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        List<byte[]> frames = [];
        foreach (int size in sizes)
        {
            var icon = new DrawingVisual();
            using (var dc = icon.RenderOpen())
            {
                var rect = new Rect(0, 0, size, size);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(15, 28, 44)), null, rect, size * .23, size * .23);
                rect.Inflate(-size * .145, -size * .145);
                dc.DrawImage(logo, rect);
            }
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(icon);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using MemoryStream bytes = new();
            png.Save(bytes);
            frames.Add(bytes.ToArray());
        }
        using var writer = new BinaryWriter(File.Create("assets/brand/lilier.ico"));
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            writer.Write((byte)sizes[i]);
            writer.Write((byte)sizes[i]);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(frames[i].Length);
            writer.Write(offset);
            offset += frames[i].Length;
        }
        foreach (var frame in frames) writer.Write(frame);
    }
}
