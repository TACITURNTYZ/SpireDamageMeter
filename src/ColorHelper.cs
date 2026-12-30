using Godot;

namespace SpireDamageMeter;

/// <summary>
/// Allocates vibrant, readable colors on a dark obsidian glass surface.
/// Prefers each character's signature theme color; when multiple players share
/// the same character (or visually colliding colors), automatically picks the
/// farthest unused high-contrast color from a curated palette.
/// </summary>
internal static class ColorHelper
{
    // Curated vibrant fallbacks tuned for dark slate glass (#11131B).
    private static readonly Color[] DistinctFallbackPalette =
    [
        Color.FromHtml("#E85D4A"), // Warm Crimson Coral
        Color.FromHtml("#2ED1A8"), // Vivid Emerald Teal
        Color.FromHtml("#4DA8FF"), // Electric Sky Blue
        Color.FromHtml("#C285FF"), // Luminous Amethyst
        Color.FromHtml("#F2B84B"), // Imperial Amber Gold
        Color.FromHtml("#FF76A8"), // Rose Magenta
        Color.FromHtml("#6CE5E8"), // Ice Cyan
        Color.FromHtml("#A6E22E"), // Chartreuse Lime
    ];

    // Known STS2 character signature colors tuned for crisp dark-UI legibility.
    private static readonly Dictionary<string, Color> KnownCharacterColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["IRONCLAD"] = Color.FromHtml("#E85B48"),    // Warm Crimson
        ["SILENT"] = Color.FromHtml("#4BD47A"),      // Emerald Venom
        ["DEFECT"] = Color.FromHtml("#4DA8FF"),      // Electric Arc Blue
        ["NECROBINDER"] = Color.FromHtml("#C084FC"), // Royal Soul Amethyst
        ["REGENT"] = Color.FromHtml("#F2BE4B"),      // Imperial Crown Gold
        ["WATCHER"] = Color.FromHtml("#D87BFF"),     // Violet Lotus (mod/compat)
    };

    private const float MinPerceptualDistance = 0.28f;

    public static Color ResolveCharacterBaseColor(string characterId, Color? modelColor)
    {
        if (!string.IsNullOrWhiteSpace(characterId))
        {
            string normalized = NormalizeCharacterKey(characterId);
            if (KnownCharacterColors.TryGetValue(normalized, out Color preset))
                return preset;
        }

        if (modelColor.HasValue)
            return TuneForDarkGlass(modelColor.Value);

        return DistinctFallbackPalette[0];
    }

    public static Color[] AssignPartyColors(IReadOnlyList<(string CharacterId, Color? ModelColor)> players)
    {
        var result = new Color[players.Count];
        var used = new List<Color>(players.Count);
        var seenCharacters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < players.Count; i++)
        {
            string charKey = NormalizeCharacterKey(players[i].CharacterId);
            bool isDuplicateChar = !string.IsNullOrEmpty(charKey) && !seenCharacters.Add(charKey);
            Color candidate = ResolveCharacterBaseColor(players[i].CharacterId, players[i].ModelColor);

            if (!isDuplicateChar && IsDistinctFromAll(candidate, used, MinPerceptualDistance))
            {
                result[i] = candidate;
            }
            else
            {
                result[i] = PickFarthestColor(used, preferredIndex: i);
            }

            used.Add(result[i]);
        }

        return result;
    }

    /// <summary>
    /// Ensures custom/mod character colors remain vivid and readable on dark glass.
    /// </summary>
    public static Color TuneForDarkGlass(Color c)
    {
        c.ToHsv(out float h, out float s, out float v);
        s = Mathf.Clamp(s, 0.42f, 0.88f);
        v = Mathf.Clamp(v, 0.78f, 0.98f);
        return Color.FromHsv(h, s, v, 1f);
    }

    public static Color Brighten(Color c, float amount)
    {
        return new Color(
            Mathf.Clamp(c.R + (1f - c.R) * amount, 0f, 1f),
            Mathf.Clamp(c.G + (1f - c.G) * amount, 0f, 1f),
            Mathf.Clamp(c.B + (1f - c.B) * amount, 0f, 1f),
            c.A
        );
    }

    public static Color WithAlpha(Color c, float alpha) => new(c.R, c.G, c.B, alpha);

    private static string NormalizeCharacterKey(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        int dot = s.LastIndexOf('.');
        if (dot >= 0 && dot < s.Length - 1) s = s[(dot + 1)..];
        if (s.EndsWith("Character", StringComparison.OrdinalIgnoreCase))
            s = s[..^"Character".Length];
        return s.ToUpperInvariant();
    }

    private static bool IsDistinctFromAll(Color candidate, List<Color> used, float minDist)
    {
        foreach (Color other in used)
        {
            if (PerceptualDistance(candidate, other) < minDist)
                return false;
        }
        return true;
    }

    private static Color PickFarthestColor(List<Color> used, int preferredIndex)
    {
        if (used.Count == 0)
            return DistinctFallbackPalette[preferredIndex % DistinctFallbackPalette.Length];

        Color best = DistinctFallbackPalette[preferredIndex % DistinctFallbackPalette.Length];
        float bestMinDist = -1f;

        for (int offset = 0; offset < DistinctFallbackPalette.Length; offset++)
        {
            Color candidate = DistinctFallbackPalette[(preferredIndex + offset) % DistinctFallbackPalette.Length];
            float minDist = float.MaxValue;
            foreach (Color other in used)
            {
                float d = PerceptualDistance(candidate, other);
                if (d < minDist) minDist = d;
            }
            if (minDist > bestMinDist + 0.001f)
            {
                bestMinDist = minDist;
                best = candidate;
            }
        }

        return best;
    }

    private static float PerceptualDistance(Color a, Color b)
    {
        // Weighted redmean-like RGB distance for fast perceptual separation.
        float rMean = (a.R + b.R) * 0.5f;
        float dr = a.R - b.R;
        float dg = a.G - b.G;
        float db = a.B - b.B;
        float distSq = (2f + rMean) * dr * dr + 4f * dg * dg + (3f - rMean) * db * db;
        return Mathf.Sqrt(distSq) / 3f;
    }
}
