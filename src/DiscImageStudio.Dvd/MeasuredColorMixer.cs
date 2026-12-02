namespace DiscImageStudio.Dvd;

/// <summary>Projects source colors onto mixtures of the four observed texture colors.
/// The finite simplex includes every pure texture and supports degenerate palettes.</summary>
public sealed class MeasuredColorMixer
{
    private readonly uint[] _table = new uint[17 * 17 * 17];
    public MeasuredColorMixer(uint[] colors)
    {
        if (colors.Length != 4 || colors.Any(c => c > 0xFFFFFF)) throw new ArgumentException("Four RGB measurements required.");
        var palette = colors.Select(c => new[] { Linear((c >> 16) & 255), Linear((c >> 8) & 255), Linear(c & 255) }).ToArray();
        var candidates = new List<(double R, double G, double B, uint Weights)>();
        for (int a = 0; a <= 16; a++)
        for (int b = 0; b <= 16-a; b++)
        for (int c = 0; c <= 16-a-b; c++)
        {
            int[] counts = [a,b,c,16-a-b-c];
            double[] rgb = new double[3];
            int remaining = 255; uint weights = 0;
            for (int i = 0; i < 4; i++)
            {
                int w = i == 3 ? remaining : counts[i] * 255 / 16;
                remaining -= w; weights |= (uint)w << (8*i);
                for (int j = 0; j < 3; j++) rgb[j] += palette[i][j] * w / 255.0;
            }
            candidates.Add((rgb[0],rgb[1],rgb[2],weights));
        }
        for (int r = 0; r <= 16; r++)
        for (int g = 0; g <= 16; g++)
        for (int b = 0; b <= 16; b++)
        {
            double red = Linear((uint)Math.Round(r*255.0/16)), green = Linear((uint)Math.Round(g*255.0/16)), blue = Linear((uint)Math.Round(b*255.0/16));
            double best = double.PositiveInfinity; uint selected = 0;
            foreach (var candidate in candidates)
            {
                double error = Math.Pow(red-candidate.R,2) + Math.Pow(green-candidate.G,2) + Math.Pow(blue-candidate.B,2);
                if (error < best) { best = error; selected = candidate.Weights; }
            }
            _table[(r*17+g)*17+b] = selected;
        }
    }
    public uint Mix(byte r, byte g, byte b, byte alpha = 255)
        => _table[((r*alpha/255*16+127)/255*17+(g*alpha/255*16+127)/255)*17+(b*alpha/255*16+127)/255];
    private static double Linear(uint value) => value <= 10 ? value/255.0/12.92 : Math.Pow((value/255.0+0.055)/1.055,2.4);
}
