using System.Collections.Concurrent;
using MediaColor = System.Windows.Media.Color;

namespace CenterStage.Core.Utilities;

/// <summary>
/// Provides perceptual color manipulation utilities using LAB color space and Delta E calculations.
/// </summary>
public static class ColorMath
{
private static readonly ConcurrentDictionary<MediaColor, (double L, double a, double b)> LabCache = new();

private static (double L, double a, double b) GetLab(MediaColor color) =>
    LabCache.GetOrAdd(color, c => RgbToLab(c.R, c.G, c.B));

    /// <summary>
    /// Converts RGB color to LAB color space.
    /// </summary>
    public static (double L, double a, double b) RgbToLab(byte r, byte g, byte b)
    {
        double rNorm = r / 255.0;
        double gNorm = g / 255.0;
        double bNorm = b / 255.0;

        rNorm = rNorm > 0.04045 ? Math.Pow((rNorm + 0.055) / 1.055, 2.4) : rNorm / 12.92;
        gNorm = gNorm > 0.04045 ? Math.Pow((gNorm + 0.055) / 1.055, 2.4) : gNorm / 12.92;
        bNorm = bNorm > 0.04045 ? Math.Pow((bNorm + 0.055) / 1.055, 2.4) : bNorm / 12.92;

        double x = rNorm * 0.4124564 + gNorm * 0.3575761 + bNorm * 0.1804375;
        double y = rNorm * 0.2126729 + gNorm * 0.7151522 + bNorm * 0.0721750;
        double z = rNorm * 0.0193339 + gNorm * 0.1191920 + bNorm * 0.9503041;

        x /= 0.95047;
        y /= 1.00000;
        z /= 1.08883;

        x = x > 0.008856 ? Math.Pow(x, 1.0 / 3.0) : (7.787 * x) + (16.0 / 116.0);
        y = y > 0.008856 ? Math.Pow(y, 1.0 / 3.0) : (7.787 * y) + (16.0 / 116.0);
        z = z > 0.008856 ? Math.Pow(z, 1.0 / 3.0) : (7.787 * z) + (16.0 / 116.0);

        double L = (116.0 * y) - 16.0;
        double a = 500.0 * (x - y);
        double bLab = 200.0 * (y - z);

        return (L, a, bLab);
    }

    /// <summary>
    /// Converts LAB color to RGB color space.
    /// </summary>
    public static (byte r, byte g, byte b) LabToRgb(double L, double a, double bLab)
    {
        double y = (L + 16.0) / 116.0;
        double x = a / 500.0 + y;
        double z = y - bLab / 200.0;

        double x3 = Math.Pow(x, 3.0);
        double y3 = Math.Pow(y, 3.0);
        double z3 = Math.Pow(z, 3.0);

        x = x3 > 0.008856 ? x3 : (x - 16.0 / 116.0) / 7.787;
        y = y3 > 0.008856 ? y3 : (y - 16.0 / 116.0) / 7.787;
        z = z3 > 0.008856 ? z3 : (z - 16.0 / 116.0) / 7.787;

        x *= 0.95047;
        y *= 1.00000;
        z *= 1.08883;

        double rLinear = x * 3.2404542 + y * -1.5371385 + z * -0.4985314;
        double gLinear = x * -0.9692660 + y * 1.8760108 + z * 0.0415560;
        double bLinear = x * 0.0556434 + y * -0.2040259 + z * 1.0572252;

        rLinear = rLinear > 0.0031308 ? 1.055 * Math.Pow(rLinear, 1.0 / 2.4) - 0.055 : 12.92 * rLinear;
        gLinear = gLinear > 0.0031308 ? 1.055 * Math.Pow(gLinear, 1.0 / 2.4) - 0.055 : 12.92 * gLinear;
        bLinear = bLinear > 0.0031308 ? 1.055 * Math.Pow(bLinear, 1.0 / 2.4) - 0.055 : 12.92 * bLinear;

        byte r = (byte)Math.Clamp(Math.Round(rLinear * 255.0), 0.0, 255.0);
        byte g = (byte)Math.Clamp(Math.Round(gLinear * 255.0), 0.0, 255.0);
        byte b = (byte)Math.Clamp(Math.Round(bLinear * 255.0), 0.0, 255.0);

        return (r, g, b);
    }

    /// <summary>
    /// Calculates Delta E 76 between two colors.
    /// </summary>
    public static double CalculateDeltaE(MediaColor color1, MediaColor color2)
    {
        var lab1 = GetLab(color1);
        var lab2 = GetLab(color2);

        double deltaL = lab1.L - lab2.L;
        double deltaA = lab1.a - lab2.a;
        double deltaB = lab1.b - lab2.b;

        return Math.Sqrt(deltaL * deltaL + deltaA * deltaA + deltaB * deltaB);
    }

    /// <summary>
    /// Adjusts a color by an approximate Delta E amount by modifying the L* component.
    /// </summary>
    public static MediaColor AdjustColorByDeltaE(MediaColor baseColor, double targetDeltaE, bool lighten)
    {
        var baseLab = GetLab(baseColor);

        double newL = lighten
            ? Math.Min(100, baseLab.L + targetDeltaE)
            : Math.Max(0, baseLab.L - targetDeltaE);

        var rgb = LabToRgb(newL, baseLab.a, baseLab.b);
        var newColor = MediaColor.FromRgb(rgb.r, rgb.g, rgb.b);

        LabCache[newColor] = (newL, baseLab.a, baseLab.b);
        return newColor;
    }
}
