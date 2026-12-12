using System;
using System.Collections.Generic;
using System.Globalization;

namespace RimRacing.Core;

// V3.1: the five player colour presets of Car Studio and the constrained colour randomizer.
// Presets hold only the four paint channels: primary, secondary, accent, trim.
public static class LiveryColors
{
    public const int Slots = 5;

    // Initial values: the four ART.3B built-in palettes and a red / ivory / yellow scheme.
    public static readonly string[][] Defaults =
    {
        new[] { "#214D91", "#F1F2E9", "#FF693E", "#39CABA" },
        new[] { "#811C35", "#F5D9A7", "#FC9447", "#52365A" },
        new[] { "#1A393C", "#BCF2DD", "#55CBE2", "#C6FF61" },
        new[] { "#30355A", "#FFEBBD", "#EAA53D", "#9A3932" },
        new[] { "#EF393A", "#F1F2E9", "#FFC51D", "#F1F2E9" },
    };

    public static string Normalize(string hex)
    {
        if (hex == null) return null;
        hex = hex.Trim().TrimStart('#');
        return hex.Length == 6 && int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _)
            ? "#" + hex.ToUpperInvariant() : null;
    }

    // One stored slot: four comma separated HEX colours.
    public static string Encode(IReadOnlyList<string> colors) => string.Join(",", colors);

    public static string[] Decode(string stored, int slot)
    {
        var parts = stored?.Split(',');
        if (parts == null || parts.Length != 4) return (string[])Defaults[slot].Clone();
        var colors = new string[4];
        for (int i = 0; i < 4; i++)
            if ((colors[i] = Normalize(parts[i])) == null) return (string[])Defaults[slot].Clone();
        return colors;
    }

    // Missing, extra or damaged slots fall back to their own initial values.
    public static string[][] Load(IList<string> stored)
    {
        var slots = new string[Slots][];
        for (int i = 0; i < Slots; i++) slots[i] = Decode(stored != null && i < stored.Count ? stored[i] : null, i);
        return slots;
    }

    public static List<string> Save(string[][] slots)
    {
        var list = new List<string>(Slots);
        for (int i = 0; i < Slots; i++) list.Add(Encode(slots[i]));
        return list;
    }

    public static float Luminance(string hex)
    {
        var (r, g, b) = Rgb(hex);
        return .2126f * Linear(r) + .7152f * Linear(g) + .0722f * Linear(b);
    }

    public static (float R, float G, float B) Rgb(string hex)
    {
        int value = int.Parse(hex.TrimStart('#'), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return (((value >> 16) & 255) / 255f, ((value >> 8) & 255) / 255f, (value & 255) / 255f);
    }

    public static float Linear(float c) => c <= .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f);

    // WCAG style contrast ratio between two colours.
    public static float Contrast(string a, string b)
    {
        float x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + .05f) / (Math.Min(x, y) + .05f);
    }

    public enum Scheme { Complementary, Analogous, Split, Neutral }

    // Constrained HSV scheme. The primary is a clean mid/strong colour; the secondary contrasts in lightness;
    // accent and trim follow a hue relation. Retries keep primary/secondary readable from the map view.
    public static string[] Random(Random rng)
    {
        if (rng == null) throw new ArgumentNullException(nameof(rng));
        string[] best = null;
        float bestContrast = 0;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            var colors = Candidate(rng);
            float contrast = Contrast(colors[0], colors[1]);
            if (contrast >= 2.6f && Luminance(colors[0]) >= .02f) return colors;
            if (contrast > bestContrast) { best = colors; bestContrast = contrast; }
        }
        return best;
    }

    static string[] Candidate(Random rng)
    {
        var scheme = (Scheme)rng.Next(4);
        float hue = (float)rng.NextDouble();
        bool darkBody = rng.NextDouble() < .45;
        float F(float min, float max) => min + (float)rng.NextDouble() * (max - min);

        // Primary body colour.
        float ps = scheme == Scheme.Neutral ? F(.55f, .90f) : F(.60f, .92f);
        float pv = darkBody ? F(.32f, .55f) : F(.72f, .95f);
        string primary = Hsv(hue, ps, pv);

        // Secondary: lightness opposite to the body, either near-neutral or a related hue.
        string secondary;
        bool neutralSecondary = scheme == Scheme.Neutral || rng.NextDouble() < .45;
        float sh = scheme switch
        {
            Scheme.Complementary => hue + .5f,
            Scheme.Analogous => hue + (rng.NextDouble() < .5 ? -1 : 1) * F(.06f, .12f),
            Scheme.Split => hue + (rng.NextDouble() < .5 ? .42f : .58f),
            _ => hue
        };
        if (neutralSecondary)
            secondary = darkBody ? Hsv(hue + F(-.05f, .05f), F(.02f, .10f), F(.90f, .97f)) : Hsv(hue, F(.10f, .30f), F(.12f, .22f));
        else
            secondary = darkBody ? Hsv(sh, F(.20f, .45f), F(.88f, .98f)) : Hsv(sh, F(.55f, .85f), F(.20f, .38f));

        // Accent: the vivid pop colour.
        float ah = scheme switch
        {
            Scheme.Complementary => hue + .5f + F(-.04f, .04f),
            Scheme.Analogous => hue + (rng.NextDouble() < .5 ? -1 : 1) * F(.12f, .20f),
            Scheme.Split => hue + (rng.NextDouble() < .5 ? .58f : .42f),
            _ => hue + F(.30f, .70f)
        };
        string accent = Hsv(ah, F(.72f, .95f), F(.85f, 1f));

        // Trim: a quiet line colour, either a neutral or a darker shade of the accent.
        string trim = rng.NextDouble() < .5
            ? Hsv(hue, F(.05f, .15f), darkBody ? F(.70f, .90f) : F(.18f, .30f))
            : Hsv(ah, F(.40f, .70f), F(.35f, .60f));
        return new[] { primary, secondary, accent, trim };
    }

    public static string Hsv(float h, float s, float v)
    {
        h -= MathF.Floor(h);
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);
        float c = v * s, x = c * (1 - Math.Abs(h * 6 % 2 - 1)), m = v - c;
        (float r, float g, float b) = (int)(h * 6) switch
        {
            0 => (c, x, 0f), 1 => (x, c, 0f), 2 => (0f, c, x), 3 => (0f, x, c), 4 => (x, 0f, c), _ => (c, 0f, x)
        };
        int Byte(float n) => Math.Clamp((int)MathF.Round((n + m) * 255), 0, 255);
        return $"#{Byte(r):X2}{Byte(g):X2}{Byte(b):X2}";
    }
}
