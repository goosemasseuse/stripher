using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Stripher.Core;

/// <summary>
/// Consent policy codes (0.4.0): a policy packed into one line of text, like a template code, for sharing on its own. The code is
/// "STRIPHERPOLICY1:" followed by Base64 of the gzipped JSON of a <see cref="PolicyPayload"/>. Named players are never in it, and
/// it remembers the exporter's UTC offset so local time windows can be moved to the importer's time zone.
/// </summary>
public static class PolicyShare
{
    public const string PrefixRoot    = "STRIPHERPOLICY";
    public const string Prefix        = PrefixRoot + "1:";
    public const string FileExtension = ".stripconsent";

    public sealed class PolicyPayload
    {
        public int Format { get; set; } = 1;
        public string? MadeWith { get; set; }

        /// <summary> The exporter's offset from UTC, in minutes, when the code was made. </summary>
        public int UtcOffsetMinutes { get; set; }

        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<ConsentPolicy> Policies { get; set; } = [];
    }

    public static int LocalOffsetMinutes()
        => (int)Math.Round(TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalMinutes);

    public static string Export(ConsentPolicy policy, string version)
        => TemplateShare.Pack(Prefix, new PolicyPayload
        {
            MadeWith         = version,
            UtcOffsetMinutes = LocalOffsetMinutes(),
            Policies         = [policy.ForSharing()],
        });

    /// <summary> Reads a code (spaces and line breaks are ignored). Throws <see cref="FormatException"/> with a readable message when it isn't one. </summary>
    public static PolicyPayload Import(string text)
    {
        var code = new string((text ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (code.StartsWith(TemplateShare.Prefix, StringComparison.OrdinalIgnoreCase) || code.StartsWith(TemplateShare.OldPrefix, StringComparison.OrdinalIgnoreCase))
            throw new FormatException("That's a strip template code. Import it on the Strip Templates tab.");
        if (!code.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            throw new FormatException(code.StartsWith(PrefixRoot, StringComparison.OrdinalIgnoreCase)
                ? "This consent policy code was made by a newer version of Stripher. Update Stripher to import it."
                : "That isn't a consent policy code. They start with \"STRIPHERPOLICY1:\".");

        PolicyPayload? payload;
        try
        {
            payload = TemplateShare.Unpack<PolicyPayload>(code, Prefix);
        }
        catch (Exception ex)
        {
            throw new FormatException("The consent policy code is damaged or incomplete. Copy it again, all of it.", ex);
        }

        var policies = (payload?.Policies ?? []).Where(p => p != null).ToList();
        if (payload == null || policies.Count == 0)
            throw new FormatException("The consent policy code has no policy in it.");

        // Named players never come in through a code, even one made by hand.
        foreach (var p in policies)
        {
            p.Rules ??= [];
            foreach (var r in p.Rules.Where(r => r != null))
            {
                r.Names.Clear();
                r.Who &= ~ConsentWho.Named;
            }

            p.Rules.RemoveAll(r => r == null || r.Who == ConsentWho.None);
            p.Normalize();
        }

        payload.Policies = policies;
        return payload;
    }

    /// <summary>
    /// Moves every local time window by <paramref name="shiftMinutes"/> (the importer's UTC offset minus the exporter's), so it covers
    /// the same moments in the importer's time zone. A window whose start crosses midnight moves to the day before or after.
    /// Eorzea time is the same everywhere and isn't touched.
    /// </summary>
    public static void ShiftLocalTimes(ConsentPolicy policy, int shiftMinutes)
    {
        if (shiftMinutes == 0)
            return;

        const int day = 24 * 60;
        foreach (var r in policy.Rules.Where(r => r.Clock == ConsentClock.LocalTime))
        {
            var start    = r.StartMinute + shiftMinutes;
            var dayShift = (int)Math.Floor(start / (double)day);
            r.StartMinute = Mod(start, day);
            r.EndMinute   = Mod(r.EndMinute + shiftMinutes, day);
            r.Days        = RotateDays(r.Days, dayShift);
        }
    }

    private static int Mod(int v, int m)
        => (v % m + m) % m;

    /// <summary> Each ticked day moves by <paramref name="by"/> days (Sunday + 1 is Monday). </summary>
    public static ConsentDays RotateDays(ConsentDays days, int by)
    {
        by = Mod(by, 7);
        if (by == 0)
            return days;

        var bits = (int)days & 127;
        return (ConsentDays)(((bits << by) | (bits >> (7 - by))) & 127);
    }
}
