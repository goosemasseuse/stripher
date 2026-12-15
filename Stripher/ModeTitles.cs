using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Stripher;

/// <summary> The Titles tab's Mode Titles (0.5.0). Saved by number, so new ones go at the end. </summary>
public enum ModeTitleKind
{
    /// <summary> "Stripping in 30 seconds", while Performance Mode runs. </summary>
    Performance,

    /// <summary> "Playing Deathstrip with Foxxy", while Deathstrip runs. </summary>
    Deathstrip,

    /// <summary> "Playing Strip Roulette", while Strip Roulette runs. </summary>
    Roulette,

    /// <summary> "Roll under 500 to strip me!", while Strip Roulette runs. Only one of the two Strip Roulette titles is ticked. </summary>
    RouletteRule,
}

/// <summary>
/// How long a custom title text may be (0.5.0). A title can always use Honorific's 32 characters; each placeholder it holds takes away
/// the room its longest value needs beyond the placeholder itself, so the finished title still fits.
/// </summary>
public static class TitleLimit
{
    public const int Max = TitleStyle.MaxTitleLength;

    /// <summary> The longest a text can be with the placeholders it holds, each given with the longest value it can become. </summary>
    public static int For(string? text, params (string Placeholder, int Longest)[] placeholders)
    {
        var max = Max;
        if (string.IsNullOrEmpty(text))
            return max;

        foreach (var (placeholder, longest) in placeholders)
            if (text.Contains(placeholder, StringComparison.Ordinal))
                max -= Math.Max(0, longest - placeholder.Length);
        return Math.Clamp(max, 1, Max);
    }

    public static string Cut(string text)
        => text.Length > Max ? text[..Max].TrimEnd() : text;
}

/// <summary>
/// The Titles tab's Mode Titles (0.5.0): titles that stay up while a mode runs, under any temporary title (those still show over them
/// when needed) and over the Permanent Title. Only one shows at a time: Deathstrip first, then Performance Mode, then Strip Roulette.
/// </summary>
[Serializable]
public class ModeTitleSettings
{
    // The placeholders, and the longest value each can become.
    public const string Amount   = "{x}";
    public const string Unit     = "{t}";
    public const string Game     = "{d}";
    public const string Opponent = "{c}";
    public const string Roulette = "{r}";
    public const string Compare  = "{c}";
    public const string Number   = "{x}";

    public const string DeathstripName = "Deathstrip";
    public const string RouletteName   = "Strip Roulette";

    /// <summary> {x} in the Performance Mode title: up to 4 digits of minutes (an hour-long wait in minutes, plus its spread). </summary>
    public const int LongestAmount = 4;

    /// <summary> {t}: "minutes" or "seconds". </summary>
    public const int LongestUnit = 7;

    /// <summary> {c} in the Deathstrip title is your target's first name when it fits, or else their initials ("A. B."). </summary>
    public const int LongestOpponent = 5;

    /// <summary> {c} in the Strip Roulette title: "exactly". </summary>
    public const int LongestCompare = 7;

    /// <summary> {x} in the Strip Roulette title: "1000 - 1000". </summary>
    public const int LongestNumber = 11;

    public static string DefaultText(ModeTitleKind kind)
        => kind switch
        {
            ModeTitleKind.Performance  => $"Stripping in {Amount} {Unit}",
            ModeTitleKind.Deathstrip   => $"Playing {Game} with {Opponent}",
            ModeTitleKind.Roulette     => $"Playing {Roulette}",
            _                          => $"Roll {Compare} {Number} to strip me!",
        };

    /// <summary> How long a custom text of this title can be, with the placeholders it holds. </summary>
    public static int MaxLength(ModeTitleKind kind, string? text)
    {
        switch (kind)
        {
            case ModeTitleKind.Performance:
                return TitleLimit.For(text, (Amount, LongestAmount), (Unit, LongestUnit));
            case ModeTitleKind.Deathstrip:
                return TitleLimit.For(text, (Game, DeathstripName.Length), (Opponent, LongestOpponent));
            case ModeTitleKind.Roulette:
                return TitleLimit.For(text, (Roulette, RouletteName.Length));
            default:
                // {c} is empty for "between", where {x} is longest, so together they never need more than "1000 - 1000".
                if (text != null && text.Contains(Compare, StringComparison.Ordinal) && text.Contains(Number, StringComparison.Ordinal))
                    return TitleLimit.Max - (LongestNumber - Compare.Length - Number.Length);
                return TitleLimit.For(text, (Compare, LongestCompare), (Number, LongestNumber));
        }
    }

    /// <summary> What the placeholders of this title become, for the settings window. </summary>
    public static string PlaceholderHelp(ModeTitleKind kind)
        => kind switch
        {
            ModeTitleKind.Performance => $"{Amount} becomes how long until the next piece comes off and {Unit} its unit (minutes or seconds).\n"
              + "It changes once a minute (rounded down: 5 minutes 45 seconds shows 5 minutes), then at 60, 30, 15 and 5 seconds,\n"
              + "so sync plugins aren't sent a new title every second.",
            ModeTitleKind.Deathstrip => $"{Game} becomes \"{DeathstripName}\" and {Opponent} the first name of who you're playing against\n"
              + "(your target), or their initials (\"A. B.\") when the first name doesn't fit.",
            ModeTitleKind.Roulette => $"{Roulette} becomes \"{RouletteName}\".",
            _ => $"{Compare} becomes under, above or exactly (nothing for between) and {Number} the rule's number, or its range (\"333 - 555\").\n"
              + "The rule shown is the one ticked in Strip Roulette's Title column.",
        };

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public Dictionary<ModeTitleKind, bool> Show { get; set; } = new();

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public Dictionary<ModeTitleKind, bool> UseCustom { get; set; } = new();

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public Dictionary<ModeTitleKind, string> Custom { get; set; } = new();

    public TitlePosition Position { get; set; } = TitlePosition.Above;
    public System.Numerics.Vector3? Color { get; set; } = TitleStyle.DefaultTitleColor;
    public System.Numerics.Vector3? Glow { get; set; } = TitleStyle.DefaultTitleGlow;

    public bool Shows(ModeTitleKind kind)
        => Show.GetValueOrDefault(kind);

    /// <summary> Ticks or unticks a title. The two Strip Roulette titles exclude each other. </summary>
    public void SetShow(ModeTitleKind kind, bool on)
    {
        Show[kind] = on;
        if (on && kind is ModeTitleKind.Roulette or ModeTitleKind.RouletteRule)
            Show[kind == ModeTitleKind.Roulette ? ModeTitleKind.RouletteRule : ModeTitleKind.Roulette] = false;
    }

    public string CustomText(ModeTitleKind kind)
        => Custom.TryGetValue(kind, out var t) && t != null ? t : DefaultText(kind);

    /// <summary> The text in use: the custom one if ticked and not empty, otherwise the default. </summary>
    public string Template(ModeTitleKind kind)
        => UseCustom.GetValueOrDefault(kind) && CustomText(kind).Trim().Length > 0 ? CustomText(kind) : DefaultText(kind);

    /// <summary> "Stripping in 5 minutes": the next piece's countdown, in steps. </summary>
    public string PerformanceText(double secondsLeft)
    {
        var (amount, unit) = PerformanceStep(secondsLeft);
        return Finish(Template(ModeTitleKind.Performance).Replace(Amount, amount.ToString()).Replace(Unit, unit));
    }

    /// <summary>
    /// The countdown in the steps the title changes at: whole minutes (rounded down) above a minute, then 60, 30, 15 and 5 seconds,
    /// each shown from the moment the timer reaches it.
    /// </summary>
    public static (int Amount, string Unit) PerformanceStep(double secondsLeft)
    {
        if (secondsLeft > 60)
        {
            var minutes = (int)Math.Floor(secondsLeft / 60);
            return (minutes, minutes == 1 ? "minute" : "minutes");
        }

        var step = secondsLeft > 30 ? 60 : secondsLeft > 15 ? 30 : secondsLeft > 5 ? 15 : 5;
        return (step, "seconds");
    }

    /// <summary> "Playing Deathstrip with Foxxy": the first name when it fits, otherwise the initials ("A. B."). </summary>
    public string DeathstripText(string? opponent)
    {
        var text = Template(ModeTitleKind.Deathstrip).Replace(Game, DeathstripName);
        if (!text.Contains(Opponent, StringComparison.Ordinal))
            return Finish(text);

        var room  = TitleLimit.Max - (text.Length - Opponent.Length);
        var parts = (opponent ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string who;
        if (parts.Length == 0)
            who = "someone";
        else if (parts[0].Length <= room)
            who = parts[0];
        else
            who = string.Join(" ", parts.Take(2).Select(p => $"{char.ToUpperInvariant(p[0])}."));
        return Finish(text.Replace(Opponent, who));
    }

    /// <summary> "Playing Strip Roulette". </summary>
    public string RouletteText()
        => Finish(Template(ModeTitleKind.Roulette).Replace(Roulette, RouletteName));

    /// <summary> "Roll under 500 to strip me!", or "Roll 333 - 555 to strip me!" for between. </summary>
    public string RouletteRuleText(RollRule rule)
    {
        var text = Template(ModeTitleKind.RouletteRule).Replace(Compare, rule.TitleComparison).Replace(Number, rule.TitleNumber);
        while (text.Contains("  ", StringComparison.Ordinal))
            text = text.Replace("  ", " ");
        return Finish(text.Trim());
    }

    private static string Finish(string text)
        => TitleLimit.Cut(text);

    public void Normalize()
    {
        Show      ??= new Dictionary<ModeTitleKind, bool>();
        UseCustom ??= new Dictionary<ModeTitleKind, bool>();
        Custom    ??= new Dictionary<ModeTitleKind, string>();
        foreach (var kind in Show.Keys.Where(k => !Enum.IsDefined(k)).ToList())
            Show.Remove(kind);
        if (Shows(ModeTitleKind.Roulette) && Shows(ModeTitleKind.RouletteRule))
            Show[ModeTitleKind.RouletteRule] = false;
        foreach (var (kind, text) in Custom.ToList())
            if (text != null && text.Length > TitleLimit.Max)
                Custom[kind] = text[..TitleLimit.Max];
    }
}
