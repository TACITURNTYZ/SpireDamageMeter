using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Platform;

namespace SpireDamageMeter;

/// <summary>
/// Built-in lightweight localization (Simplified Chinese / English) and
/// STS2 locale-aware font helper (prevents missing CJK glyph tofu boxes).
/// </summary>
internal static class Loc
{
    public static string CurrentGameLanguage
    {
        get
        {
            try
            {
                string? lang = LocManager.Instance?.Language;
                if (!string.IsNullOrWhiteSpace(lang))
                    return lang;
            }
            catch
            {
                // Ignore
            }

            try
            {
                string? code = PlatformUtil.GetThreeLetterLanguageCode();
                if (!string.IsNullOrWhiteSpace(code))
                    return code;
            }
            catch
            {
                // Ignore
            }

            return string.Empty;
        }
    }

    public static bool IsChinese
    {
        get
        {
            string code = CurrentGameLanguage;
            if (!string.IsNullOrWhiteSpace(code))
            {
                if (code.Equals("zhs", StringComparison.OrdinalIgnoreCase) ||
                    code.Equals("zht", StringComparison.OrdinalIgnoreCase) ||
                    code.Equals("chi", StringComparison.OrdinalIgnoreCase) ||
                    code.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (code.StartsWith("eng", StringComparison.OrdinalIgnoreCase) ||
                    code.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            try
            {
                string loc = OS.GetLocale();
                if (!string.IsNullOrWhiteSpace(loc))
                    return loc.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                // Ignore and fall back to .NET culture.
            }

            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName
                .Equals("zh", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Returns STS2's native locale-substituted font (e.g. CJK font for zhs/zht/jpn/kor)
    /// when available, falling back to Godot's default font.
    /// </summary>
    public static Font GetUiFont(bool bold = false)
    {
        try
        {
            string lang = CurrentGameLanguage;
            if (!string.IsNullOrWhiteSpace(lang))
            {
                FontType ft = bold ? FontType.Bold : FontType.Regular;
                Font? sub = FontManager.GetSubstituteFont(lang, ft);
                if (sub != null) return sub;
                if (bold)
                {
                    sub = FontManager.GetSubstituteFont(lang, FontType.Regular);
                    if (sub != null) return sub;
                }
            }

            // If OS is Chinese even when LocManager isn't set to zhs yet, try zhs font.
            if (IsChinese)
            {
                Font? zhs = FontManager.GetSubstituteFont("zhs", bold ? FontType.Bold : FontType.Regular)
                            ?? FontManager.GetSubstituteFont("zhs", FontType.Regular);
                if (zhs != null) return zhs;
            }
        }
        catch
        {
            // Safe fallback below
        }

        return ThemeDB.FallbackFont;
    }

    public static void ApplyFont(Control control, bool bold = false)
    {
        Font f = GetUiFont(bold);
        control.AddThemeFontOverride("font", f);
    }

    public static string Title => IsChinese ? "伤害统计" : "DAMAGE";
    public static string CollapsedLabel => IsChinese ? "伤害" : "DMG";
    public static string SectionCombat => IsChinese ? "本场战斗" : "COMBAT";
    public static string SectionRun => IsChinese ? "整局累计" : "RUN TOTAL";
    public static string ClearButton => IsChinese ? "清空" : "Clear";
    public static string ClearEnabledTip => IsChinese ? "清空当前显示的伤害统计数据" : "Clear displayed damage stats";
    public static string ClearDisabledTip => IsChinese ? "仅在一局游戏结束后可清空" : "Only available after a run ends";
    public static string CollapseTip => IsChinese ? "收起面板 (F7)" : "Collapse panel (F7)";
    public static string ExpandTip => IsChinese ? "展开伤害统计 (F7)" : "Expand damage meter (F7)";
    public static string EmptyHint => IsChinese ? "等待战斗数据…" : "Waiting for combat…";
    public static string ShareLabel => IsChinese ? "占比" : "Share";
    public static string TotalLabel => IsChinese ? "总计" : "Total";
    public static string MaxHitLabel => IsChinese ? "最高单次" : "Max Hit";
    public static string DirectLabel => IsChinese ? "直伤" : "Direct";
    public static string PoisonLabel => IsChinese ? "中毒" : "Poison";
    public static string DoomLabel => IsChinese ? "厄运" : "Doom";
    public static string PetLabel => IsChinese ? "召唤" : "Summon";
    public static string PlayerFallback(int slot) => IsChinese ? $"玩家 {slot}" : $"Player {slot}";

    public static string FormatNumber(long value)
    {
        if (value < 0) value = 0;
        if (value >= 1_000_000)
            return $"{value / 1_000_000.0:0.##}M";
        if (value >= 100_000)
            return $"{value / 1_000.0:0.#}k";
        return value.ToString("N0", CultureInfo.InvariantCulture);
    }
}
