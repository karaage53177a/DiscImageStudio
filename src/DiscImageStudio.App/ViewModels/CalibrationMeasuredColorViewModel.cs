using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiscImageStudio.ImageIO;
using DiscImageStudio.Dvd;

namespace DiscImageStudio.ViewModels;

public partial class CalibrationViewModel
{
    [ObservableProperty] private string _measuredRingColors = string.Empty;
    [ObservableProperty] private double _measurementAngle = 270;
    public RelayCommand ImportRingColorsCommand => new(ImportRingColors, () => !IsBusy);
    private uint[]? ParseRingColors()
    {
        string[] parts = MeasuredRingColors.Split([' ', ',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4) return null;
        uint[] colors = new uint[4];
        for (int i = 0; i < 4; i++)
        {
            string value = parts[i].TrimStart('#');
            if (value.Length != 6 || !uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out colors[i])) return null;
        }
        return colors;
    }
    partial void OnMeasuredRingColorsChanged(string value) { ColorConfirmed = false; RefreshColorCommands(); }
    private void ImportRingColors()
    {
        if (IsBusy || _colorTarget is not { } target) return;
        string? path = _shell.Dialogs?.PickOpen(title: "DVD scan", filter: "Images|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff");
        if (path is null) return;
        try
        {
            var image = RasterCodec.LoadBgra32(path);
            var picker = new ColorSampleWindow(image) { Owner = System.Windows.Application.Current?.MainWindow };
            if (picker.ShowDialog() == true && picker.Colors is { } colors)
                MeasuredRingColors = string.Join(" ", colors.Select(c => $"#{c:X6}"));
        }
        catch (Exception ex) { Report(ex); }
    }
    internal static uint[] ReadRingColors(BgraRaster image, double inner, double outer, double angleDegrees)
    {
        if (!double.IsFinite(angleDegrees) || inner <= 0 || outer <= inner || outer > 60)
            throw new ArgumentException("Invalid measurement region.");
        if (Math.Abs(image.Width-image.Height) > Math.Min(image.Width,image.Height)*0.02)
            throw new ArgumentException("Crop the scan to the square bounding the complete 120 mm disc.");
        double scale = Math.Min(image.Width,image.Height)/120.0;
        uint[] result = new uint[4];
        for (int ring = 0; ring < 4; ring++)
        {
            List<byte>[] channels = [new(),new(),new()];
            for (int a = -5; a <= 5; a++)
            for (int radial = -5; radial <= 5; radial++)
            {
                double angle = (angleDegrees+a*0.4)*Math.PI/180;
                double radius = inner+(ring+0.5+radial*0.025)*(outer-inner)/4;
                int x = (int)Math.Round((image.Width-1)/2.0+radius*scale*Math.Cos(angle));
                int y = (int)Math.Round((image.Height-1)/2.0+radius*scale*Math.Sin(angle));
                if (x < 0 || y < 0 || x >= image.Width || y >= image.Height) continue;
                int offset = (y*image.Width+x)*4;
                if (image.Pixels[offset+3] < 250) continue;
                for (int c = 0; c < 3; c++) channels[c].Add(image.Pixels[offset+2-c]);
            }
            if (channels[0].Count < 50) throw new ArgumentException("Insufficient opaque samples in the measurement region.");
            for (int c = 0; c < 3; c++) { channels[c].Sort(); result[ring] |= (uint)channels[c][channels[c].Count/2] << (16-8*c); }
        }
        return result;
    }
}
