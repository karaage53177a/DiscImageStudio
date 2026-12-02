using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscImageStudio.ImageIO;

namespace DiscImageStudio;

/// <summary>Manual image-space sampling; no assumptions about disc position or projection.</summary>
internal sealed class ColorSampleWindow : Window
{
    public uint[]? Colors { get; private set; }
    private readonly uint?[] _samples = new uint?[4];
    private readonly Point?[] _points = new Point?[4];
    private readonly ComboBox _selection = new() { Width = 180, ItemsSource = new[] { "リング1（最内側）", "リング2", "リング3", "リング4（最外側）" }, SelectedIndex = 0 };
    private readonly TextBlock _status = new() { Margin = new Thickness(8), TextWrapping = TextWrapping.Wrap };
    private readonly Button _apply = new() { Content = "4色を取り込む", IsEnabled = false, Margin = new Thickness(8) };

    public ColorSampleWindow(BgraRaster raster)
    {
        Title = "画像上でカラー校正の採色位置を指定";
        Width = 1000; Height = 780; MinWidth = 600; MinHeight = 450;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Surface1Brush");
        SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        var root = new DockPanel { Margin = new Thickness(16) };
        Content = root;
        var instructions = new TextBlock { Text = "リングを選び、画像上の採色したい場所をクリックしてください。内側から1〜4です。各点の周囲5×5画素の中央値を採ります。再クリックで修正できます。画像の縦横比・DVDの位置・傾きは問いません。反射や白飛びを避け、同じ照明条件の場所を選んでください。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,12) };
        DockPanel.SetDock(instructions, Dock.Top); root.Children.Add(instructions);
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal };
        toolbar.Children.Add(_selection);
        _apply.SetResourceReference(StyleProperty, "CompactButton");
        _apply.Click += (_, _) => { Colors = _samples.Select(c => c!.Value).ToArray(); DialogResult = true; };
        toolbar.Children.Add(_apply);
        var cancel = new Button { Content = "キャンセル", IsCancel = true, Margin = new Thickness(8) };
        cancel.SetResourceReference(StyleProperty, "CompactButton"); toolbar.Children.Add(cancel);
        DockPanel.SetDock(toolbar, Dock.Top); root.Children.Add(toolbar);
        DockPanel.SetDock(_status, Dock.Bottom); root.Children.Add(_status);
        var bitmap = BitmapSource.Create(raster.Width,raster.Height,96,96,PixelFormats.Bgra32,null,raster.Pixels,raster.Width*4);
        bitmap.Freeze();
        var canvas = new Canvas { Width = raster.Width, Height = raster.Height, Background = Brushes.Transparent };
        canvas.Children.Add(new Image { Source = bitmap, Width = raster.Width, Height = raster.Height });
        var viewbox = new Viewbox { Stretch = Stretch.Uniform, Child = canvas };
        root.Children.Add(viewbox);
        canvas.MouseLeftButtonDown += (_, e) =>
        {
            Point p = e.GetPosition(canvas);
            int index = _selection.SelectedIndex;
            uint? color = Sample(raster, (int)p.X, (int)p.Y);
            if (color is null) { _status.Text = "この場所には採色できる不透明な画素がありません。"; return; }
            _samples[index] = color; _points[index] = p;
            while (canvas.Children.Count > 1) canvas.Children.RemoveAt(1);
            for (int i = 0; i < 4; i++)
            {
                if (_points[i] is not { } point) continue;
                var marker = new TextBlock { Text = $"＋{i+1}", Foreground = Brushes.White, Background = Brushes.Black,
                    FontSize = Math.Max(raster.Width,raster.Height)/55.0, IsHitTestVisible = false };
                Canvas.SetLeft(marker,point.X); Canvas.SetTop(marker,point.Y); canvas.Children.Add(marker);
            }
            _status.Text = string.Join("   ", _samples.Select((c,i) => $"リング{i+1}: " + (c.HasValue ? $"#{c:X6}" : "未指定")));
            _apply.IsEnabled = _samples.All(c => c.HasValue);
            if (index < 3) _selection.SelectedIndex = index+1;
            e.Handled = true;
        };
    }

    internal static uint? Sample(BgraRaster raster, int x, int y)
    {
        if (x < 0 || y < 0 || x >= raster.Width || y >= raster.Height) return null;
        List<byte>[] channels = [new(),new(),new()];
        for (int yy = Math.Max(0,y-2); yy <= Math.Min(raster.Height-1,y+2); yy++)
        for (int xx = Math.Max(0,x-2); xx <= Math.Min(raster.Width-1,x+2); xx++)
        {
            int offset = (yy*raster.Width+xx)*4;
            if (raster.Pixels[offset+3] < 250) continue;
            for (int c = 0; c < 3; c++) channels[c].Add(raster.Pixels[offset+2-c]);
        }
        if (channels[0].Count == 0) return null;
        uint color = 0;
        for (int c = 0; c < 3; c++) { channels[c].Sort(); color |= (uint)channels[c][channels[c].Count/2] << (16-8*c); }
        return color;
    }
}
