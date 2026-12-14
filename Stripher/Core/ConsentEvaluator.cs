using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace Stripher.Core;

/// <summary>
/// Decides whether a consent policy (Consent tab, 0.4.0) lets something through, here and now.
/// - For emotes, gil and other players' dice rolls the question is about the player who did it. Whether they're a friend, in your
///   party or alliance comes from the game's own flags on their character (StatusFlags), the same ones the nameplates use. Free
///   Company means the same company tag and home world as you. A player Stripher couldn't identify only matches "Anyone".
/// - For damage there is nobody to ask, so the question is about who can see you: every player synced to you (Lightless, PlayerSync
///   or Snowcloak) who is near you must pass the policy, as if they were the one stripping you. Only synced players see Stripher's
///   changes, so they're the ones who count. With nobody synced nearby, only the policy's where and when matter.
/// A policy's rules are checked from the top; the first enabled one that matches who, where and when decides. With none, it's a no.
/// </summary>
public sealed class ConsentEvaluator(IObjectTable objects, IClientState clientState, IDataManager data, ContentClassifier content)
{
    /// <summary> TerritoryIntendedUse rows: towns 0, open world 1, inns 2, housing outdoor 13 and indoor 14. </summary>
    private const uint UseTown = 0, UseOpenWorld = 1, UseInn = 2, UseHousingOut = 13, UseHousingIn = 14;

    /// <summary> Set by the plugin: the addresses of players synced to you that are near you right now. </summary>
    public Func<IReadOnlyCollection<nint>>? SyncedNearby { get; set; }

    /// <summary> The answer, and the rule that gave it (for chat and the log). </summary>
    public readonly record struct Verdict(bool Allowed, int RuleNumber, string Why);

    /// <summary> Whether the policy lets this player's action through (null: someone Stripher couldn't identify). </summary>
    public Verdict Allows(ConsentPolicy policy, IPlayerCharacter? actor)
        => Decide(policy, rule => MatchesPlayer(rule, actor));

    /// <summary> Whether the policy lets damage strip you: every synced player near you must be allowed (0.4.0). </summary>
    public Verdict AllowsDamage(ConsentPolicy policy)
    {
        var around = SyncedAround();
        if (around.Count == 0)
        {
            // Nobody can see you: Block rules about particular players have nobody to apply to, and Allow rules are open.
            var open = Decide(policy, rule => rule.Effect == ConsentEffect.Allow || (rule.Who & ConsentWho.Anyone) != 0);
            return open with { Why = $"{open.Why}; nobody synced nearby" };
        }

        foreach (var p in around)
        {
            var v = Allows(policy, p);
            if (!v.Allowed)
                return v with { Why = $"{p.Name.TextValue}: {v.Why}" };
        }

        return new Verdict(true, 0, $"all {around.Count} synced player(s) nearby are allowed by \"{policy.Name}\"");
    }

    private Verdict Decide(ConsentPolicy policy, Func<ConsentRule, bool> who)
    {
        for (var i = 0; i < policy.Rules.Count; ++i)
        {
            var r = policy.Rules[i];
            if (r.Enabled && MatchesPlace(r) && MatchesTime(r) && who(r))
                return new Verdict(r.Effect == ConsentEffect.Allow, i + 1, $"rule {i + 1} of \"{policy.Name}\"");
        }

        return new Verdict(false, 0, $"no rule of \"{policy.Name}\" allows it");
    }

    /// <summary> The players synced to you that are near you now: the ones who count for damage. </summary>
    public List<IPlayerCharacter> SyncedAround()
    {
        var me     = objects.LocalPlayer;
        var synced = SyncedNearby?.Invoke() ?? [];
        return objects.PlayerObjects.OfType<IPlayerCharacter>()
            .Where(p => (me == null || p.Address != me.Address) && synced.Contains(p.Address))
            .ToList();
    }

    public bool MatchesPlayer(ConsentRule rule, IPlayerCharacter? p)
    {
        if ((rule.Who & ConsentWho.Anyone) != 0)
            return true;
        if (p == null)
            return false;

        var flags = p.StatusFlags;
        if ((rule.Who & ConsentWho.Friends) != 0 && flags.HasFlag(StatusFlags.Friend))
            return true;
        if ((rule.Who & ConsentWho.Party) != 0 && flags.HasFlag(StatusFlags.PartyMember))
            return true;
        if ((rule.Who & ConsentWho.Alliance) != 0 && (flags.HasFlag(StatusFlags.AllianceMember) || flags.HasFlag(StatusFlags.PartyMember)))
            return true;
        if ((rule.Who & ConsentWho.FreeCompany) != 0 && objects.LocalPlayer is { } me)
        {
            var tag = me.CompanyTag.TextValue;
            if (tag.Length > 0 && tag == p.CompanyTag.TextValue && me.HomeWorld.RowId == p.HomeWorld.RowId)
                return true;
        }

        if ((rule.Who & ConsentWho.Named) != 0)
        {
            var name  = p.Name.TextValue;
            var world = p.HomeWorld.IsValid ? p.HomeWorld.Value.Name.ExtractText() : string.Empty;
            foreach (var entry in rule.Names)
            {
                var at = entry.IndexOf('@');
                if (at < 0 ? string.Equals(entry, name, StringComparison.OrdinalIgnoreCase)
                        : string.Equals(entry[..at].Trim(), name, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(entry[(at + 1)..].Trim(), world, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    /// <summary> The kind of place you're in now. </summary>
    public ConsentArea CurrentArea
    {
        get
        {
            if (content.Current is not (ContentCategory.Overworld or ContentCategory.Other) || clientState.IsPvP)
                return ConsentArea.Duties;
            if (!data.GetExcelSheet<TerritoryType>().TryGetRow(clientState.TerritoryType, out var t))
                return ConsentArea.None;

            return t.TerritoryIntendedUse.RowId switch
            {
                UseTown                       => ConsentArea.Cities,
                UseOpenWorld                  => ConsentArea.OpenWorld,
                UseInn                        => ConsentArea.Inns,
                UseHousingOut or UseHousingIn => ConsentArea.Housing,
                _ when t.ContentFinderCondition.RowId != 0 => ConsentArea.Duties,
                _                             => ConsentArea.None,
            };
        }
    }

    private bool MatchesPlace(ConsentRule r)
        => MatchesWorld(r) && (r.Anywhere || (r.Areas & CurrentArea) != 0 || r.Zones.Contains(clientState.TerritoryType)
         || (r.Houses.Count > 0 && CurrentHouse() is { } here && r.Houses.Any(h => HouseMatches(h, here))));

    /// <summary> The world you're on now, and its data center. </summary>
    public (uint World, uint DataCenter) CurrentWorld()
    {
        if (objects.LocalPlayer is not { } me || !me.CurrentWorld.IsValid)
            return (0, 0);

        return (me.CurrentWorld.RowId, me.CurrentWorld.Value.DataCenter.RowId);
    }

    private bool MatchesWorld(ConsentRule r)
    {
        if (r.AnyWorld)
            return true;

        var (world, dc) = CurrentWorld();
        return world != 0 && (r.Worlds.Contains(world) || r.DataCenters.Contains(dc));
    }

    /// <summary> The residential districts' outdoor TerritoryType rows: Mist, The Lavender Beds, The Goblet, Shirogane, Empyreum. </summary>
    public static readonly uint[] Districts = [339, 340, 341, 641, 979];

    private static bool HouseMatches(ConsentHouse h, ConsentHouse here)
        => h.District == here.District && h.Ward == here.Ward && (h.Plot == 0 || h.Plot == here.Plot) && (h.World == 0 || h.World == here.World);

    /// <summary>
    /// The house you're in, or the plot you're standing on, as a <see cref="ConsentHouse"/> (plot 0 when you're in a residential
    /// district but not on a plot). Null outside housing. Read from the game's HousingManager.
    /// </summary>
    public unsafe ConsentHouse? CurrentHouse()
    {
        var hm = FFXIVClientStructs.FFXIV.Client.Game.HousingManager.Instance();
        if (hm == null || (!hm->IsInside() && !hm->IsOutside()))
            return null;

        var world = CurrentWorld().World;
        if (hm->IsInside())
        {
            var id = hm->GetCurrentIndoorHouseId();
            if (id.IsApartment)
                return null;

            // The district: the house's own territory if it's one of the five, else the one the game says the house belongs to.
            uint district = id.TerritoryTypeId;
            if (!Districts.Contains(district))
                district = FFXIVClientStructs.FFXIV.Client.Game.HousingManager.GetOriginalHouseTerritoryTypeId();
            return Districts.Contains(district)
                ? new ConsentHouse { District = district, Ward = id.WardIndex + 1, Plot = id.PlotIndex + 1, World = world }
                : null;
        }

        var ward = hm->GetCurrentWard();
        var plot = hm->GetCurrentPlot();
        return ward < 0 || !Districts.Contains(clientState.TerritoryType)
            ? null
            : new ConsentHouse { District = clientState.TerritoryType, Ward = ward + 1, Plot = plot >= 0 ? plot + 1 : 0, World = world };
    }

    private static bool MatchesTime(ConsentRule r)
    {
        switch (r.Clock)
        {
            case ConsentClock.LocalTime:
            {
                var now = DateTime.Now;
                var minute = now.Hour * 60 + now.Minute;
                // A window past midnight (22:00 to 02:00) belongs to the day it started on.
                var inWindow = r.StartMinute <= r.EndMinute
                    ? minute >= r.StartMinute && minute < r.EndMinute
                    : minute >= r.StartMinute || minute < r.EndMinute;
                if (!inWindow)
                    return false;

                var day = r.StartMinute > r.EndMinute && minute < r.EndMinute ? now.AddDays(-1).DayOfWeek : now.DayOfWeek;
                return (r.Days & DayFlag(day)) != 0;
            }
            case ConsentClock.EorzeaTime:
            {
                var minute = EorzeaMinuteOfDay();
                return r.StartMinute <= r.EndMinute
                    ? minute >= r.StartMinute && minute < r.EndMinute
                    : minute >= r.StartMinute || minute < r.EndMinute;
            }
            default:
                return true;
        }
    }

    /// <summary> Eorzea time runs 3600/175 times faster than real time, counted from the Unix epoch. </summary>
    public static int EorzeaMinuteOfDay()
    {
        var eorzeaSeconds = (long)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 3600.0 / 175.0 / 1000.0);
        return (int)(eorzeaSeconds / 60 % (24 * 60));
    }

    public static ConsentDays DayFlag(DayOfWeek day)
        => day switch
        {
            DayOfWeek.Monday    => ConsentDays.Monday,
            DayOfWeek.Tuesday   => ConsentDays.Tuesday,
            DayOfWeek.Wednesday => ConsentDays.Wednesday,
            DayOfWeek.Thursday  => ConsentDays.Thursday,
            DayOfWeek.Friday    => ConsentDays.Friday,
            DayOfWeek.Saturday  => ConsentDays.Saturday,
            _                   => ConsentDays.Sunday,
        };
}
