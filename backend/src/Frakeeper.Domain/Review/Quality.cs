using System.Globalization;
using System.Numerics;

namespace Frakeeper.Domain.Review;

/// <summary>Technical signals from a normalized 8-bit luminance preview. Never an identity check.</summary>
public static class Quality
{
    private static readonly double[,] Cosines = BuildCosines();

    public static Metrics Measure(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (width < 32 || height < 32 || width * (long)height != pixels.Length)
            throw new ArgumentException("Expected a grayscale preview with at least 32 pixels per side.");
        var blocks = new double[1024];
        var counts = new int[1024];
        double sum = 0, squares = 0;
        var clipped = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var i = y * width + x;
                var value = pixels[i];
                var cell = (y * 32 / height) * 32 + x * 32 / width;
                blocks[cell] += value;
                counts[cell]++;
                if (value is <= 4 or >= 251) clipped++;
                if (x == 0 || y == 0 || x == width - 1 || y == height - 1) continue;
                var laplace = pixels[i - 1] + pixels[i + 1] + pixels[i - width] + pixels[i + width] - 4 * value;
                sum += laplace;
                squares += laplace * laplace;
            }
        }
        var n = (height - 2) * (width - 2);
        var variance = Math.Max(0, squares / n - Math.Pow(sum / n, 2));
        // A log scale prevents high-frequency texture from dominating exposure entirely.
        var sharpness = Math.Clamp(Math.Log10(1 + variance) * 26, 0, 100);
        var clipping = 100.0 * clipped / pixels.Length;
        var exposure = Math.Max(0, 100 - 3 * clipping);
        var score = (int)Math.Round(0.76 * sharpness + 0.24 * exposure);
        for (int i = 0; i < blocks.Length; i++) blocks[i] /= counts[i];
        return new(Math.Round(sharpness, 2), Math.Round(clipping, 2), score, Fingerprint(blocks));
    }

    private static double[,] BuildCosines()
    {
        var table = new double[8, 32];
        for (int k = 0; k < 8; k++)
            for (int x = 0; x < 32; x++)
                table[k, x] = Math.Cos(Math.PI * (x + .5) * k / 32);
        return table;
    }

    private static string Fingerprint(double[] blocks)
    {
        var rows = new double[8, 32];
        for (int u = 0; u < 8; u++)
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                    rows[u, y] += blocks[32 * y + x] * Cosines[u, x];

        var low = new double[64];
        for (int u = 0; u < 8; u++)
            for (int v = 0; v < 8; v++)
                for (int y = 0; y < 32; y++)
                    low[v * 8 + u] += rows[u, y] * Cosines[v, y];

        var median = low.Skip(1).Order().ElementAt(31);
        ulong bits = 0;
        for (int i = 1; i < low.Length; i++)
            if (low[i] > median) bits |= 1UL << i;
        return bits.ToString("x16", CultureInfo.InvariantCulture);
    }

    public static int Distance(string a, string b) =>
        BitOperations.PopCount(Convert.ToUInt64(a, 16) ^ Convert.ToUInt64(b, 16));
}
