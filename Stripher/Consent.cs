using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Stripher;

/// <summary> Whether a consent rule lets the action through or stops it. </summary>
public enum ConsentEffect
{
    Allow,
    Block,
}

/// <summary> Who a consent rule is about. Several can be picked; the rule matches if the player is in any of them. </summary>
[Flags]
public enum ConsentWho
{
    None        = 0,
    Anyone      = 1,
    Friends     = 2,
    Party       = 4,
    Alliance    = 8,
    FreeCompany = 16,
    Named       = 32,
}

/// <summary> Where a consent rule applies (when not Anywhere). Several can be picked. </summary>
[Flags]
public enum ConsentArea
{
    None      = 0,
    Cities    = 1,
    Housing   = 2,
    Inns      = 4,
    OpenWorld = 8,
    Duties    = 16,
}

/// <summary> Which clock a consent rule's time window uses. </summary>
public enum ConsentClock
{
    Anytime,
    LocalTime,
    EorzeaTime,
}

/// <summary> Days of the week for a local time window. </summary>
[Flags]
public enum ConsentDays
{
    None      = 0,
    Monday    = 1,
    Tuesday   = 2,
    Wednesday = 4,
    Thursday  = 8,
    Friday    = 16,
    Saturday  = 32,
    Sunday    = 64,
    All       = 127,
}

/// <summary> A house for a consent rule: district, ward and plot (0 = any plot in the ward), optionally on one world. </summary>
[Serializable]
public class ConsentHouse
{
    /// <summary> The district's outdoor TerritoryType row (Mist 339, The Lavender Beds 340, The Goblet 341, Shirogane 641, Empyreum 979). </summary>
    public uint District { get; set; }

    /// <summary> 1 to 30. </summary>
    public int Ward { get; set; } = 1;

    /// <summary> 1 to 60, or 0 for the whole ward. </summary>
    public int Plot { get; set; }

    /// <summary> World row, or 0 for any world. </summary>
    public uint World { get; set; }

    public ConsentHouse Clone()
        => new() { District = District, Ward = Ward, Plot = Plot, World = World };

    public bool SameAs(ConsentHouse o)
        => District == o.District && Ward == o.Ward && Plot == o.Plot && World == o.World;
}

/// <summary>
/// One row of a consent policy (0.4.0): Allow or Block who, where and when. A policy's rows are checked from the top and the first
/// that matches decides; if none does, the action is blocked.
/// </summary>
[Serializable]
public class ConsentRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; } = true;
    public ConsentEffect Effect { get; set; } = ConsentEffect.Allow;
    public ConsentWho Who { get; set; } = ConsentWho.Anyone;

    /// <summary> Named players: "First Last" (any world) or "First Last@World". </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> Names { get; set; } = [];

    /// <summary> On: anywhere. Off: only in the ticked areas and the listed zones. </summary>
    public bool Anywhere { get; set; } = true;

    public ConsentArea Areas { get; set; } = ConsentArea.None;

    /// <summary> TerritoryType rows picked by name. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<uint> Zones { get; set; } = [];

    /// <summary> Houses (district, ward, plot): inside them or on their plot. Part of "where", like zones. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<ConsentHouse> Houses { get; set; } = [];

    /// <summary> On: any world. Off: only on the listed worlds and data centers (where you are now). </summary>
    public bool AnyWorld { get; set; } = true;

    /// <summary> World rows. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<uint> Worlds { get; set; } = [];

    /// <summary> WorldDCGroupType rows (data centers). </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<uint> DataCenters { get; set; } = [];

    public ConsentClock Clock { get; set; } = ConsentClock.Anytime;

    /// <summary> Minutes after midnight, 0 to 1439. A window whose end is before its start runs past midnight. </summary>
    public int StartMinute { get; set; } = 18 * 60;

    public int EndMinute { get; set; } = 23 * 60;

    /// <summary> Local time only: on which days the window starts. </summary>
    public ConsentDays Days { get; set; } = ConsentDays.All;

    public ConsentRule Clone()
        => new()
        {
            Enabled     = Enabled,
            Effect      = Effect,
            Who         = Who,
            Names       = [.. Names],
            Anywhere    = Anywhere,
            Areas       = Areas,
            Zones       = [.. Zones],
            Houses      = Houses.Select(h => h.Clone()).ToList(),
            AnyWorld    = AnyWorld,
            Worlds      = [.. Worlds],
            DataCenters = [.. DataCenters],
            Clock       = Clock,
            StartMinute = StartMinute,
            EndMinute   = EndMinute,
            Days        = Days,
        };

    public void Normalize()
    {
        Names       = (Names ?? []).Select(n => n?.Trim() ?? string.Empty).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Zones       = (Zones ?? []).Distinct().ToList();
        Houses      = (Houses ?? []).Where(h => h != null && h.District != 0).ToList();
        foreach (var h in Houses)
        {
            h.Ward = Math.Clamp(h.Ward, 1, 30);
            h.Plot = Math.Clamp(h.Plot, 0, 60);
        }

        Worlds      = (Worlds ?? []).Distinct().ToList();
        DataCenters = (DataCenters ?? []).Distinct().ToList();
        StartMinute = Math.Clamp(StartMinute, 0, 24 * 60 - 1);
        EndMinute   = Math.Clamp(EndMinute, 0, 24 * 60 - 1);
        if (Who == ConsentWho.None)
            Who = ConsentWho.Anyone;
        if (!Enum.IsDefined(Clock))
            Clock = ConsentClock.Anytime;
        if (Days == ConsentDays.None)
            Days = ConsentDays.All;
    }
}

/// <summary> A named consent policy (Consent tab, 0.4.0). </summary>
[Serializable]
public class ConsentPolicy : Stripher.Core.IFoldered
{
    /// <summary> The folder it sits in on the Consent tab (0.4.0). Your own organization, so not shared. </summary>
    [Stripher.Core.NotShared]
    public string Folder { get; set; } = string.Empty;

    [Stripher.Core.NotShared]
    public bool SeparatorAfter { get; set; }

    /// <summary> The Default policy's id. It always exists and can't be removed. </summary>
    public static readonly Guid DefaultId = new("5354524e-4445-4641-554c-540000000001");

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New policy";

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<ConsentRule> Rules { get; set; } = [];

    [JsonIgnore]
    public bool IsDefault
        => Id == DefaultId;

    /// <summary> The Default policy as it starts: allow anyone, anywhere, anytime. </summary>
    public static ConsentPolicy NewDefault()
        => new() { Id = DefaultId, Name = "Default", Rules = [new ConsentRule()] };

    public ConsentPolicy Clone(string name)
        => new() { Name = name, Rules = Rules.Select(r => r.Clone()).ToList() };

    /// <summary>
    /// A copy with the same id for share codes, always without named players: a shared policy must never single anyone out. Rules
    /// that were only about named players are dropped.
    /// </summary>
    public ConsentPolicy ForSharing()
    {
        var p = Clone(Name);
        p.Id = Id;
        foreach (var r in p.Rules)
        {
            r.Names.Clear();
            r.Who &= ~ConsentWho.Named;
        }

        p.Rules.RemoveAll(r => r.Who == ConsentWho.None);
        return p;
    }

    /// <summary> Whether two policies say the same thing (ids aside), so an import can reuse one that's already there. </summary>
    public bool SameAs(ConsentPolicy other)
        => JsonConvert.SerializeObject(Rules.Select(r => r.Clone())) == JsonConvert.SerializeObject(other.Rules.Select(r => r.Clone()));

    public void Normalize()
    {
        Rules ??= [];
        Rules =   Rules.Where(r => r != null).ToList();
        var ids = new HashSet<Guid>();
        foreach (var r in Rules)
        {
            if (r.Id == Guid.Empty || !ids.Add(r.Id))
            {
                r.Id = Guid.NewGuid();
                ids.Add(r.Id);
            }

            r.Normalize();
        }

        if (string.IsNullOrWhiteSpace(Name))
            Name = IsDefault ? "Default" : "Unnamed policy";
    }
}

/// <summary>
/// A threshold section's consent settings (0.4.0): whether its policies are enforced, and the policy new entries (and damage) use.
/// </summary>
[Serializable]
public class ConsentSettings
{
    /// <summary>
    /// On by default: the section's policies are checked. The Default policy allows everyone, so nothing is blocked until you pick a
    /// stricter policy. Off: the section works as before 0.4.0, whoever does what.
    /// </summary>
    public bool Enforce { get; set; } = true;

    public Guid PolicyId { get; set; } = ConsentPolicy.DefaultId;

    public ConsentSettings Clone()
        => new() { Enforce = Enforce, PolicyId = PolicyId };
}

/// <summary> A timer: a piece every so long, give or take a random spread. </summary>
[Serializable]
public class PerformanceTiming
{
    /// <summary> The shortest wait between two pieces, in seconds (0.5.0: was 3, now the same 1 the timer box allows). </summary>
    public const int MinIntervalSeconds = 1;

    /// <summary> The biggest number either box takes, in its unit. </summary>
    public const int MaxValue = 3600;

    public int Interval { get; set; } = 30;
    public TimeUnit IntervalUnit { get; set; } = TimeUnit.Seconds;

    /// <summary> Up to this much more or less, picked anew for each piece. </summary>
    public int Jitter { get; set; }

    public TimeUnit JitterUnit { get; set; } = TimeUnit.Seconds;

    private static int Seconds(int value, TimeUnit unit)
        => unit == TimeUnit.Minutes ? value * 60 : value;

    [JsonIgnore]
    public int IntervalSeconds
        => Math.Max(MinIntervalSeconds, Seconds(Interval, IntervalUnit));

    /// <summary> The spread in seconds. It can be bigger than the interval: only the short end is cut off, at the minimum wait. </summary>
    [JsonIgnore]
    public int JitterSeconds
        => Math.Max(0, Seconds(Jitter, JitterUnit));

    /// <summary> The shortest and longest wait the timer can pick: the interval +/- the spread, never under the minimum wait. </summary>
    [JsonIgnore]
    public (int Min, int Max) WaitRange
        => (Math.Max(MinIntervalSeconds, IntervalSeconds - JitterSeconds), IntervalSeconds + JitterSeconds);

    public static string UnitText(int value, TimeUnit unit)
        => unit == TimeUnit.Minutes ? $"{value} min" : $"{value}s";

    /// <summary> 0.5.0: a countdown for the window: "45s", or "2m 05s" from a minute up. </summary>
    public static string CountdownText(double seconds)
    {
        var s = (int)Math.Ceiling(Math.Max(0, seconds));
        return s >= 60 ? $"{s / 60}m {s % 60:00}s" : $"{s}s";
    }

    /// <summary> "every 30s (+/- 5s)". </summary>
    public string TimingText()
        => $"every {UnitText(Interval, IntervalUnit)}{(JitterSeconds > 0 ? $" (+/- {UnitText(Jitter, JitterUnit)})" : string.Empty)}";

    protected void CopyTimingTo(PerformanceTiming t)
    {
        t.Interval     = Interval;
        t.IntervalUnit = IntervalUnit;
        t.Jitter       = Jitter;
        t.JitterUnit   = JitterUnit;
    }

    public void NormalizeTiming()
    {
        if (IntervalUnit is not (TimeUnit.Seconds or TimeUnit.Minutes))
            IntervalUnit = TimeUnit.Seconds;
        if (JitterUnit is not (TimeUnit.Seconds or TimeUnit.Minutes))
            JitterUnit = TimeUnit.Seconds;
        Interval = Math.Clamp(Interval, 1, MaxValue);
        Jitter   = Math.Clamp(Jitter, 0, MaxValue);
    }
}

/// <summary> A dance (Performance Mode, 0.4.0): while you do this emote, pieces come off on its own timer. </summary>
[Serializable]
public class DanceEntry : PerformanceTiming
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; } = true;

    /// <summary> Emote sheet row. 0 until one is picked. </summary>
    public uint EmoteId { get; set; }

    /// <summary> Doing this emote starts Performance Mode if it isn't running. Off by default. </summary>
    public bool AutoStart { get; set; }

    public DanceEntry Clone()
    {
        var d = new DanceEntry { Enabled = Enabled, EmoteId = EmoteId, AutoStart = AutoStart };
        CopyTimingTo(d);
        return d;
    }
}

/// <summary>
/// Performance Mode (0.4.0): pieces come off on a timer, for stripteases. It only runs after you start it (/stripher perform, the
/// Perform button, or a dance set to start it), and stops by itself once you're fully stripped. While it runs, the timer follows what
/// you're doing: a listed dance uses its own timing; anything else uses the "no emote" timing (these fields), if that's on.
/// </summary>
[Serializable]
public class PerformanceSettings : PerformanceTiming
{
    /// <summary> Strip on the timer below while you're not doing a listed dance. Off: only dances strip you. </summary>
    public bool NoEmoteEnabled { get; set; } = true;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<DanceEntry> Dances { get; set; } = [];

    public PerformanceSettings Clone()
    {
        var p = new PerformanceSettings { NoEmoteEnabled = NoEmoteEnabled, Dances = Dances.Select(d => d.Clone()).ToList() };
        CopyTimingTo(p);
        return p;
    }

    /// <summary> The timing for what you're doing now: a listed, enabled dance's, or the no-emote one (null when that's off). </summary>
    public PerformanceTiming? TimingFor(uint emoteId)
        => (emoteId != 0 ? Dances.FirstOrDefault(d => d.Enabled && d.EmoteId == emoteId) : null) as PerformanceTiming
         ?? (NoEmoteEnabled ? this : null);

    /// <summary>
    /// 0.4.0: With Emote follows your listed dances only (and waits while you aren't doing one); No Emote always uses the No emote timer.
    /// </summary>
    public PerformanceTiming? TimingFor(uint emoteId, PerformanceStyle style)
        => style == PerformanceStyle.NoEmote
            ? NoEmoteEnabled ? this : null
            : emoteId != 0 ? Dances.FirstOrDefault(d => d.Enabled && d.EmoteId == emoteId) : null;

    public bool HasDances
        => Dances.Any(d => d.Enabled && d.EmoteId != 0);

    public void Normalize()
    {
        NormalizeTiming();
        Dances = (Dances ?? []).Where(d => d != null).ToList();
        var ids = new HashSet<Guid>();
        foreach (var d in Dances)
        {
            if (d.Id == Guid.Empty || !ids.Add(d.Id))
            {
                d.Id = Guid.NewGuid();
                ids.Add(d.Id);
            }

            d.NormalizeTiming();
        }
    }
}

/// <summary> How a roll is compared with a roll rule's number(s). </summary>
public enum RollComparison
{
    Under,
    Between,
    Over,
    Exactly,
}

/// <summary> Whose rolls a roll rule counts. </summary>
public enum RollWho
{
    Me,
    Anyone,
    Others,
}

/// <summary> One Strip Roulette rule (Gambling Mode, 0.4.0): "When anyone rolls between 69 and 420, redress 2 pieces". </summary>
[Serializable]
public class RollRule
{
    public const int MaxRoll   = 999;
    public const int MaxPieces = 999;

    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; } = true;
    public RollWho Who { get; set; } = RollWho.Anyone;
    public RollComparison Comparison { get; set; } = RollComparison.Under;

    /// <summary> The number rolls are compared with (the low end for Between). </summary>
    public int Value { get; set; } = 500;

    /// <summary> The high end for Between. </summary>
    public int Value2 { get; set; } = 999;

    /// <summary> Put pieces back on instead of taking them off. </summary>
    public bool Redress { get; set; }

    public bool Everything { get; set; }
    public int Pieces { get; set; } = 1;

    /// <summary> The consent policy for other players' rolls, when the section enforces consent. </summary>
    public Guid PolicyId { get; set; } = ConsentPolicy.DefaultId;

    /// <summary> 0.5.0: the rule the "Roll under 500 to strip me!" title shows. Only one rule of a list, and only one others can roll. </summary>
    public bool ShowInTitle { get; set; }

    /// <summary> 0.5.0: whether the "Roll ... to strip me!" title can show this rule: an enabled strip rule that other players' rolls count for. </summary>
    [JsonIgnore]
    public bool CanShowInTitle
        => Enabled && !Redress && Who != RollWho.Me;

    /// <summary>
    /// 0.5.0: how much this rule strips you, to pick between rules that match the same roll: everything first, then the most pieces.
    /// Redress rules come after every strip rule, the smallest redress first.
    /// </summary>
    [JsonIgnore]
    public int Strength
        => Redress ? (Everything ? int.MinValue : -Pieces) : (Everything ? int.MaxValue : Pieces);

    /// <summary> 0.5.0: the chance (0 to 1) that one plain /random (1 to 999) by someone else matches this rule. </summary>
    [JsonIgnore]
    public double Chance
    {
        get
        {
            int Count(int lo, int hi)
                => Math.Max(0, Math.Min(hi, MaxRoll) - Math.Max(lo, 1) + 1);

            var hits = Comparison switch
            {
                RollComparison.Between => Count(Math.Min(Value, Value2), Math.Max(Value, Value2)),
                RollComparison.Over    => Count(Value + 1, MaxRoll),
                RollComparison.Exactly => Count(Value, Value),
                _                      => Count(1, Value - 1),
            };
            return hits / (double)MaxRoll;
        }
    }

    /// <summary> 0.5.0: the comparison word for the title ({c}): under, above, exactly, or nothing for between. </summary>
    [JsonIgnore]
    public string TitleComparison
        => Comparison switch
        {
            RollComparison.Between => string.Empty,
            RollComparison.Over    => "above",
            RollComparison.Exactly => "exactly",
            _                      => "under",
        };

    /// <summary> 0.5.0: the number for the title ({x}): "500", or "333 - 555" for between. </summary>
    [JsonIgnore]
    public string TitleNumber
        => Comparison == RollComparison.Between ? $"{Math.Min(Value, Value2)} - {Math.Max(Value, Value2)}" : Value.ToString();

    public bool Counts(bool mine)
        => Who == RollWho.Anyone || (Who == RollWho.Me) == mine;

    public bool Matches(int roll)
        => Comparison switch
        {
            RollComparison.Between => roll >= Math.Min(Value, Value2) && roll <= Math.Max(Value, Value2),
            RollComparison.Over    => roll > Value,
            RollComparison.Exactly => roll == Value,
            _                      => roll < Value,
        };

    /// <summary> "under 500", "between 100 and 200", "over 900", "exactly 777". </summary>
    public string RollText()
        => Comparison switch
        {
            RollComparison.Between => $"between {Math.Min(Value, Value2)} and {Math.Max(Value, Value2)}",
            RollComparison.Over    => $"over {Value}",
            RollComparison.Exactly => $"exactly {Value}",
            _                      => $"under {Value}",
        };

    /// <summary> The rule as a sentence, for chat: "When anyone rolls under 500, strip 1 piece". </summary>
    public string Sentence()
        => $"When {(Who == RollWho.Me ? "I roll" : Who == RollWho.Others ? "someone else rolls" : "anyone rolls")} {RollText()}, "
         + $"{(Redress ? "redress" : "strip")} {(Everything ? "everything" : $"{Pieces} piece{(Pieces == 1 ? "" : "s")}")}";

    public RollRule Clone()
        => new()
        {
            Enabled = Enabled, Who = Who, Comparison = Comparison, Value = Value, Value2 = Value2, Redress = Redress,
            Everything = Everything, Pieces = Pieces, PolicyId = PolicyId, ShowInTitle = ShowInTitle,
        };

    public void Normalize()
    {
        if (!Enum.IsDefined(Who))
            Who = RollWho.Anyone;
        if (!Enum.IsDefined(Comparison))
            Comparison = RollComparison.Under;
        Value  = Math.Clamp(Value, 1, MaxRoll + 1);
        Value2 = Math.Clamp(Value2, 1, MaxRoll + 1);
        Pieces = Math.Clamp(Pieces, 1, MaxPieces);
    }
}

/// <summary>
/// Deathstrip (Gambling Mode, 0.4.0): a deathroll. A roll without a limit starts a game; each next roll is out of the last number;
/// whoever rolls a 1 loses. Losing strips you.
/// </summary>
[Serializable]
public class DeathstripSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary> While Gambling Mode runs, a /random without a limit by you or your target starts a game by itself. </summary>
    public bool AutoStart { get; set; } = true;

    /// <summary>
    /// 0.5.0 "Enable Autostart" (off by default): Deathstrip is always on guard. A plain /random by you or your target starts a Deathstrip
    /// session and its first game, even while Strip Roulette runs in the background, and the session ends with the game.
    /// </summary>
    public bool SessionAutostart { get; set; }

    /// <summary> Strip when you roll a 1 in a game (you lost). </summary>
    public bool StripOnMyOne { get; set; } = true;

    public bool Everything { get; set; }
    public int Pieces { get; set; } = 1;

    public const float MaxAutoRollDelay = 30f;

    /// <summary> After your target rolls in a game, roll for you (/random out of their roll), after <see cref="AutoRollDelay"/> seconds. </summary>
    public bool AutoRoll { get; set; }

    public float AutoRollDelay { get; set; } = 1f;

    /// <summary> Say a random line from <see cref="FlavourTexts"/> before each automatic roll. </summary>
    public bool FlavourEnabled { get; set; }

    public ReactionChannel FlavourChannel { get; set; } = ReactionChannel.Say;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> FlavourTexts { get; set; } = [.. DefaultFlavourTexts];

    /// <summary> Say a random line from <see cref="LoseFlavourTexts"/> when you lose a game and strip. </summary>
    public bool LoseFlavourEnabled { get; set; }

    public ReactionChannel LoseFlavourChannel { get; set; } = ReactionChannel.Say;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> LoseFlavourTexts { get; set; } = [.. DefaultLoseFlavourTexts];

    public static readonly string[] DefaultLoseFlavourTexts =
    [
        "Well... a deal's a deal.",
        "Fine, fine. Something's coming off.",
        "The dice have spoken. Sigh.",
        "I knew I should've worn more layers.",
        "Rules are rules. Here goes.",
        "That's one way to lose gracefully.",
        "Don't look! ...Okay, you can look.",
        "Lady Luck, how could you?",
        "A one? Really? Of course.",
        "I'll be needing that back later.",
        "Lost the roll, losing the outfit.",
        "So much for my lucky streak.",
        "Next round, I'm getting even.",
        "Guess it's getting breezy in here.",
        "Fair's fair. Off it goes.",
        "I demand a rematch!",
        "That was not the plan.",
        "Note to self: stop betting clothes.",
        "Ugh, the shame. Off it comes.",
        "You win this round.",
        "Someone fetch me a blanket.",
        "Well, that escalated quickly.",
        "I blame the dice. Entirely.",
        "Losing never looked so good. Right?",
        "Okay, okay, I'm paying up.",
        "One down. Hopefully not many more.",
        "My dignity just rolled a one too.",
        "That's going to cost me.",
        "Easy come, easy go.",
        "Enjoy the view, winner.",
        "And there goes my composure.",
        "Hmph. Beginner's luck on your side.",
        "Let's pretend that didn't happen. No? Fine.",
        "I'm starting to regret this game.",
        "A promise is a promise.",
        "Don't get used to this.",
        "Well played. Unfortunately.",
        "Stripped by a single pip.",
        "Who designed this game anyway?",
        "Cold dice, warm cheeks.",
        "Off it goes, with my pride.",
        "I'll remember this.",
        "You're enjoying this far too much.",
        "That one stung.",
        "Brace yourselves.",
        "The house always wins. Today, the house is you.",
        "Lost again? Unbelievable.",
        "Guess the outfit wasn't lucky after all.",
        "There's always the next game...",
        "Paying my debts, piece by piece.",
    ];

    public static readonly string[] DefaultFlavourTexts =
    [
        "Come on, lucky number...",
        "Here goes nothing!",
        "Wish me luck. Or don't.",
        "My turn. Hold your breath.",
        "Let's see what fate has in store.",
        "No pressure. None at all.",
        "Dice, don't fail me now.",
        "Fortune favours the bold!",
        "This outfit is staying on. Probably.",
        "Rolling with confidence. Mostly.",
        "Please be high, please be high...",
        "Is it warm in here, or is it just the stakes?",
        "One more roll. What could go wrong?",
        "Fingers crossed, buttons fastened.",
        "Your move was cute. Watch this.",
        "Lady Luck, I'm counting on you.",
        "Big number, big number...",
        "Brave face on. Rolling!",
        "Let the dice decide.",
        "I've got a good feeling about this one.",
        "Steady hands, steady hands...",
        "Don't get your hopes up.",
        "The suspense is killing me.",
        "Here's hoping I keep my dignity.",
        "Down to the wire. Rolling!",
        "Round and round it goes...",
        "Hold onto your hats. And everything else.",
        "Here's to keeping my boots on.",
        "Okay, dice. Be nice.",
        "Deep breath... roll!",
        "I can feel a lucky streak coming.",
        "Let's make this interesting.",
        "Not today, number one.",
        "Higher than yours, I hope.",
        "Every roll a gamble, every gamble a risk.",
        "Trust the dice. Trust the dice.",
        "Watch and learn.",
        "Somebody's losing a layer, and it isn't me.",
        "Come to me, big numbers.",
        "Luck, be a lady tonight.",
        "Bold move incoming.",
        "Don't blink.",
        "The stakes just keep rising.",
        "If I go down, I go down in style.",
        "One small roll for me...",
        "Keep your eyes on the dice, not on me.",
        "My nerves are made of steel. Mostly.",
        "Whatever happens, no regrets.",
        "Feeling lucky? I am.",
        "Here comes the moment of truth.",
    ];

    public DeathstripSettings Clone()
        => new()
        {
            Enabled        = Enabled,
            AutoStart      = AutoStart,
            SessionAutostart = SessionAutostart,
            StripOnMyOne   = StripOnMyOne,
            Everything     = Everything,
            Pieces         = Pieces,
            AutoRoll       = AutoRoll,
            AutoRollDelay  = AutoRollDelay,
            FlavourEnabled = FlavourEnabled,
            FlavourChannel = FlavourChannel,
            FlavourTexts   = [.. FlavourTexts],
            LoseFlavourEnabled = LoseFlavourEnabled,
            LoseFlavourChannel = LoseFlavourChannel,
            LoseFlavourTexts   = [.. LoseFlavourTexts],
        };

    public void Normalize()
    {
        Pieces        = Math.Clamp(Pieces, 1, RollRule.MaxPieces);
        AutoRollDelay = float.IsFinite(AutoRollDelay) ? Math.Clamp(AutoRollDelay, 0f, MaxAutoRollDelay) : 1f;
        // Test builds came with 25 roll lines; a list still exactly those gets the 25 added since.
        if (FlavourTexts != null && FlavourTexts.SequenceEqual(DefaultFlavourTexts.Take(25)))
            FlavourTexts = [.. DefaultFlavourTexts];
        FlavourTexts     = (FlavourTexts ?? []).Where(t => t != null).Select(t => t.Replace("\n", " ")).ToList();
        LoseFlavourTexts = (LoseFlavourTexts ?? []).Where(t => t != null).Select(t => t.Replace("\n", " ")).ToList();
    }
}

/// <summary> The two ways to perform (0.4.0): following your dances, or on a plain timer. Saved by number, so never reorder these. </summary>
public enum PerformanceStyle
{
    Emote,
    NoEmote,
}

public static class PerformanceStyleExtensions
{
    /// <summary> With Emote first, everywhere. </summary>
    public static readonly PerformanceStyle[] InOrder = [PerformanceStyle.Emote, PerformanceStyle.NoEmote];

    public static string Name(this PerformanceStyle s)
        => s == PerformanceStyle.Emote ? "With Emote" : "No Emote";

    public static Dalamud.Interface.FontAwesomeIcon Icon(this PerformanceStyle s)
        => s == PerformanceStyle.Emote ? Dalamud.Interface.FontAwesomeIcon.Music : Dalamud.Interface.FontAwesomeIcon.Stopwatch;
}

/// <summary> The two Gambling Mode games (0.4.0). One runs at a time. Saved by number, so never reorder these. </summary>
public enum GamblingGame
{
    Roulette,
    Deathstrip,
}

public static class GamblingGameExtensions
{
    public static string Name(this GamblingGame g)
        => g == GamblingGame.Deathstrip ? "Deathstrip" : "Strip Roulette";

    public static Dalamud.Interface.FontAwesomeIcon Icon(this GamblingGame g)
        => g == GamblingGame.Deathstrip ? Dalamud.Interface.FontAwesomeIcon.Skull : Dalamud.Interface.FontAwesomeIcon.Dice;
}

public static class GamblingGames
{
    /// <summary> The order the games are shown in everywhere: Deathstrip first. </summary>
    public static readonly GamblingGame[] InOrder = [GamblingGame.Deathstrip, GamblingGame.Roulette];
}

/// <summary>
/// Gambling Mode (0.4.0): dice games. It only runs after you start it (/stripher gamble, or the Gamble button), and stops by itself
/// once you're fully stripped. Two games, one at a time: Strip Roulette (the roll rules) and Deathstrip.
/// </summary>
[Serializable]
public class GamblingSettings
{
    /// <summary> Strip Roulette on or off. </summary>
    public bool RulesEnabled { get; set; } = true;

    /// <summary>
    /// 0.5.0 "Enable Autostart" (off by default): Strip Roulette runs in the background whenever no game was started, so its rules can
    /// strip you at any time, without showing as a running game. Deathstrip takes over when it starts.
    /// </summary>
    public bool RouletteAutostart { get; set; }

    /// <summary> 0.5.0: the Strip Roulette titles also show while it only runs in the background. Off by default. </summary>
    public bool RouletteBackgroundTitle { get; set; }

    /// <summary> 0.5.0: you ticked a rule's Title box yourself, so Stripher never picks one for you again. </summary>
    public bool TitleRulePicked { get; set; }

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<RollRule> Rules { get; set; } = [new RollRule()];

    public DeathstripSettings Deathstrip { get; set; } = new();

    /// <summary> Whether other players' rolls are checked against consent policies, and the policy new rules start with. </summary>
    public ConsentSettings RollConsent { get; set; } = new();

    public GamblingSettings Clone()
        => new()
        {
            RulesEnabled = RulesEnabled,
            RouletteAutostart       = RouletteAutostart,
            RouletteBackgroundTitle = RouletteBackgroundTitle,
            TitleRulePicked         = TitleRulePicked,
            Rules        = Rules.Select(r => r.Clone()).ToList(),
            Deathstrip   = Deathstrip.Clone(),
            RollConsent  = RollConsent.Clone(),
        };

    public void Normalize()
    {
        Rules       =   (Rules ?? []).Where(r => r != null).ToList();
        var ids = new HashSet<Guid>();
        foreach (var r in Rules)
        {
            if (r.Id == Guid.Empty || !ids.Add(r.Id))
            {
                r.Id = Guid.NewGuid();
                ids.Add(r.Id);
            }

            r.Normalize();
        }

        // Only one rule shows in the title, and only one others can roll.
        var shown = false;
        foreach (var r in Rules)
        {
            if (r.ShowInTitle && (shown || r.Who == RollWho.Me))
                r.ShowInTitle = false;
            shown |= r.ShowInTitle;
        }

        Deathstrip  ??= new DeathstripSettings();
        Deathstrip.Normalize();
        RollConsent ??= new ConsentSettings();
    }

    /// <summary> 0.5.0: the rule the "Roll ... to strip me!" title would pick for you: the strip rule others can roll with the best chance. </summary>
    [JsonIgnore]
    public RollRule? BestTitleRule
        => Rules.Where(r => r.CanShowInTitle).OrderByDescending(r => r.Chance).FirstOrDefault();

    /// <summary> 0.5.0: whether any rule could show in the "Roll ... to strip me!" title. </summary>
    [JsonIgnore]
    public bool HasTitleRule
        => Rules.Any(r => r.CanShowInTitle);

    /// <summary> 0.5.0: the rule the title shows: the ticked one, or (until you tick one yourself) the best one. Null when there's none. </summary>
    [JsonIgnore]
    public RollRule? TitleRule
        => Rules.FirstOrDefault(r => r.ShowInTitle && r.CanShowInTitle) ?? (TitleRulePicked ? null : BestTitleRule);

    /// <summary> 0.5.0: ticks the best rule for the title, unless one is ticked or you picked one yourself. </summary>
    public bool AutoPickTitleRule()
    {
        if (TitleRulePicked || Rules.Any(r => r.ShowInTitle) || BestTitleRule is not { } best)
            return false;

        best.ShowInTitle = true;
        return true;
    }
}

/// <summary> When a reaction fires (0.4.0). Saved by number, so new ones go at the end. </summary>
public enum ReactionTrigger
{
    PieceOff,
    PieceOn,
    FullyStripped,
    FullyRedressed,
    SlotOff,
    StepTaken,
    StepUndone,
}

/// <summary> What a reaction does. Saved by number, so new ones go at the end. </summary>
public enum ReactionKind
{
    Emote,
    Text,

    /// <summary> 0.5.0: change one of your Moodles or presets (Moodles plugin). </summary>
    Moodle,
}

/// <summary> 0.5.0: what a Moodles reaction does. Saved by number, so new ones go at the end. </summary>
public enum MoodleAction
{
    /// <summary> Apply the Moodle, or apply it again: a Moodle set to increase its stacks gains its stack step. Presets: apply. </summary>
    Apply,

    /// <summary> Take one stack off the Moodle (removed at its last stack). Not for presets. </summary>
    Lower,

    /// <summary> Remove the Moodle, or a preset's Moodles. </summary>
    Remove,
}

/// <summary> The chat channel a text reaction goes to. Saved by number, so never reorder these. </summary>
public enum ReactionChannel
{
    Say, Emote, Party, Alliance, Yell, Shout, FreeCompany,
    Linkshell1, Linkshell2, Linkshell3, Linkshell4, Linkshell5, Linkshell6, Linkshell7, Linkshell8,
    CrossLinkshell1, CrossLinkshell2, CrossLinkshell3, CrossLinkshell4, CrossLinkshell5, CrossLinkshell6, CrossLinkshell7, CrossLinkshell8,
}

public static class ReactionChannelExtensions
{
    public static string Command(this ReactionChannel c)
        => c switch
        {
            ReactionChannel.Say         => "/s",
            ReactionChannel.Emote       => "/em",
            ReactionChannel.Party       => "/p",
            ReactionChannel.Alliance    => "/a",
            ReactionChannel.Yell        => "/y",
            ReactionChannel.Shout       => "/sh",
            ReactionChannel.FreeCompany => "/fc",
            >= ReactionChannel.CrossLinkshell1 => $"/cwl{c - ReactionChannel.CrossLinkshell1 + 1}",
            _                           => $"/l{c - ReactionChannel.Linkshell1 + 1}",
        };

    public static string Label(this ReactionChannel c)
        => c switch
        {
            ReactionChannel.Say         => "Say (/s)",
            ReactionChannel.Emote       => "Custom emote (/em)",
            ReactionChannel.Party       => "Party (/p)",
            ReactionChannel.Alliance    => "Alliance (/a)",
            ReactionChannel.Yell        => "Yell (/y)",
            ReactionChannel.Shout       => "Shout (/sh)",
            ReactionChannel.FreeCompany => "Free Company (/fc)",
            >= ReactionChannel.CrossLinkshell1 => $"Cross-world Linkshell {c - ReactionChannel.CrossLinkshell1 + 1} ({c.Command()})",
            _                           => $"Linkshell {c - ReactionChannel.Linkshell1 + 1} ({c.Command()})",
        };
}

/// <summary> One reaction (Reactions tab, 0.4.0): when something happens to your outfit, do an emote or say a line. </summary>
[Serializable]
public class Reaction
{
    public const int MaxTextLength = 400;
    public const string SlotPlaceholder = "{piece}";

    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; } = true;
    public ReactionTrigger When { get; set; } = ReactionTrigger.FullyStripped;

    /// <summary> For <see cref="ReactionTrigger.SlotOff"/>: which gear slot. </summary>
    public ManagedSlot Slot { get; set; } = ManagedSlot.Body;

    public ReactionKind Do { get; set; } = ReactionKind.Emote;

    /// <summary> Emote sheet row. 0 until one is picked. </summary>
    public uint EmoteId { get; set; }

    /// <summary> Do the emote without its chat message ("motion"). On by default since 0.4.0. </summary>
    public bool MotionOnly { get; set; } = true;

    public ReactionChannel Channel { get; set; } = ReactionChannel.Emote;
    public string Text { get; set; } = string.Empty;

    /// <summary> 0.5.0, Moodles reactions: the Moodle's or preset's id in Moodles. Empty until one is picked. </summary>
    public Guid MoodleId { get; set; }

    /// <summary> 0.5.0: <see cref="MoodleId"/> is a Moodles preset, not a single Moodle. </summary>
    public bool MoodlePreset { get; set; }

    /// <summary> 0.5.0: what to do with the Moodle. </summary>
    public MoodleAction MoodleDo { get; set; } = MoodleAction.Apply;

    /// <summary> Chance in percent that it fires. </summary>
    public int Chance { get; set; } = 100;

    /// <summary> Seconds before this reaction can fire again. </summary>
    public int CooldownSeconds { get; set; }

    public Reaction Clone()
        => new()
        {
            Enabled         = Enabled,
            When            = When,
            Slot            = Slot,
            Do              = Do,
            EmoteId         = EmoteId,
            MotionOnly      = MotionOnly,
            Channel         = Channel,
            Text            = Text,
            MoodleId        = MoodleId,
            MoodlePreset    = MoodlePreset,
            MoodleDo        = MoodleDo,
            Chance          = Chance,
            CooldownSeconds = CooldownSeconds,
        };
}

/// <summary> A list of reactions: the Reactions tab's, or a template's own. </summary>
[Serializable]
public class ReactionSet
{
    public const int MinGap = 1;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<Reaction> Entries { get; set; } = [];

    /// <summary> Seconds between any two reactions, so a fast strip never floods chat. At least <see cref="MinGap"/>. </summary>
    public int GapSeconds { get; set; } = 3;

    public const float MinDelay = 0.5f;
    public const float MaxDelay = 10f;

    /// <summary>
    /// Seconds to wait after Stripher last changed your outfit before a reaction goes out, so the redraw that follows a change
    /// doesn't cancel an emote. At least <see cref="MinDelay"/>.
    /// </summary>
    public float DelaySeconds { get; set; } = 1.5f;

    public ReactionSet Clone()
        => new() { Entries = Entries.Select(e => e.Clone()).ToList(), GapSeconds = GapSeconds, DelaySeconds = DelaySeconds };

    public void Normalize()
    {
        Entries = (Entries ?? []).Where(e => e != null).ToList();
        var ids = new HashSet<Guid>();
        foreach (var e in Entries)
        {
            if (e.Id == Guid.Empty || !ids.Add(e.Id))
            {
                e.Id = Guid.NewGuid();
                ids.Add(e.Id);
            }

            e.Text            = (e.Text ?? string.Empty).Replace("\n", " ").Replace("\r", " ");
            e.Text            = e.Text.Length > Reaction.MaxTextLength ? e.Text[..Reaction.MaxTextLength] : e.Text;
            e.Chance          = Math.Clamp(e.Chance, 1, 100);
            e.CooldownSeconds = Math.Clamp(e.CooldownSeconds, 0, 3600);
            if (!e.Slot.IsGear())
                e.Slot = ManagedSlot.Body;
            if (!Enum.IsDefined(e.MoodleDo) || e.MoodlePreset && e.MoodleDo == MoodleAction.Lower)
                e.MoodleDo = MoodleAction.Apply;
        }

        GapSeconds   = Math.Clamp(GapSeconds, MinGap, 600);
        DelaySeconds = float.IsFinite(DelaySeconds) ? Math.Clamp(DelaySeconds, MinDelay, MaxDelay) : 1.5f;
    }
}
