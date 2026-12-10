using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Configuration;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Stripher;

/// <summary> The 10 managed gear slots. Values match Glamourer.Api's ApiEquipSlot (and Penumbra.GameData's EquipSlot). </summary>
public enum ManagedSlot : byte
{
    Head   = 3,
    Body   = 4,
    Hands  = 5,
    Legs   = 7,
    Feet   = 8,
    Ears   = 9,
    Neck   = 10,
    Wrists = 11,
    RFinger = 12,
    LFinger = 14,

    /// <summary>
    /// Not a gear slot: a "Body (Mod)" slot that only runs Penumbra stages on your bare body mod. A template can hold any number of
    /// them, told apart by <see cref="SlotConfig.Instance"/>. Never passed to Glamourer.
    /// </summary>
    BodyMod = 200,
}

public static class ManagedSlotExtensions
{
    /// <summary> The 10 gear slots, without Body (Mod). </summary>
    public static readonly ManagedSlot[] GearSlots =
    [
        ManagedSlot.Head, ManagedSlot.Body, ManagedSlot.Hands, ManagedSlot.Legs, ManagedSlot.Feet,
        ManagedSlot.Ears, ManagedSlot.Neck, ManagedSlot.Wrists, ManagedSlot.RFinger, ManagedSlot.LFinger,
    ];

    public static bool IsGear(this ManagedSlot slot)
        => slot != ManagedSlot.BodyMod && Enum.IsDefined(slot);

    public static readonly ManagedSlot[] DefaultOrder =
    [
        ManagedSlot.Head, ManagedSlot.Hands, ManagedSlot.Feet, ManagedSlot.Body, ManagedSlot.Legs,
        ManagedSlot.Wrists, ManagedSlot.Neck, ManagedSlot.Ears, ManagedSlot.RFinger, ManagedSlot.LFinger,
    ];

    public static string DisplayName(this ManagedSlot slot)
        => slot switch
        {
            ManagedSlot.Wrists  => "Wrists",
            ManagedSlot.BodyMod => "Body (Mod)",
            ManagedSlot.Neck    => "Neck",
            ManagedSlot.Ears    => "Ears",
            ManagedSlot.RFinger => "Right Ring",
            ManagedSlot.LFinger => "Left Ring",
            _                   => slot.ToString(),
        };

    /// <summary> Property name Glamourer uses for this slot inside the "Equipment" object of GetState's JSON (EquipSlot enum member name). </summary>
    public static string JsonKey(this ManagedSlot slot)
        => slot.ToString();
}

public enum StripMode
{
    Strip,
    Replace,
}

/// <summary> What a Replace stage does. Saved by number, so never reorder these. </summary>
public enum StageType
{
    /// <summary> Glamourer item swap. </summary>
    ItemSwap,

    /// <summary> Enable/disable whole Penumbra mods. </summary>
    ModToggle,

    /// <summary> Change an option group of one Penumbra mod. </summary>
    ModOption,
}

public enum ThresholdMode
{
    PercentOfMaxHp,
    StaticHp,
}

public enum SequencingMode
{
    Interleaved,
    Consecutive,
}

public enum StripTarget
{
    Nothing,
    SmallclothesNpc,
}

/// <summary> Combat role, from the ClassJob sheet's Role column (1 tank, 2 and 3 DPS, 4 healer; Penumbra.GameData/Structs/Job.cs). </summary>
public enum RoleType
{
    Tank,
    Healer,
    Dps,
}

public enum ContentCategory
{
    Dungeon,
    Trial,
    NormalRaid,
    SavageUltimate,
    AllianceRaid,
    PvP,
    DeepDungeon,
    Overworld,
    Other,
}

/// <summary>
/// "Happen at the same time as": points at one step of another slot in the same template. The step is a stage number
/// (0-based) or <see cref="StripStep"/> for that slot's strip (Strip mode, or the final strip after its stages).
/// </summary>
[Serializable]
public class StageLink
{
    public const int StripStep = -1;

    public ManagedSlot Slot { get; set; }

    /// <summary> Which Body (Mod) slot, when <see cref="Slot"/> is BodyMod (see <see cref="SlotConfig.Instance"/>). 0 for gear slots. </summary>
    public int Instance { get; set; }

    public int Step { get; set; }

    public StageLink Clone()
        => new() { Slot = Slot, Instance = Instance, Step = Step };

    public bool Is(SlotConfig slot, int step)
        => slot.Is(this) && Step == step;

    public (ManagedSlot, int) Key
        => (Slot, Instance);
}

[Serializable]
public class ReplaceStage
{
    public StageType Type { get; set; } = StageType.ItemSwap;

    /// <summary> Settings from 0.1.7 and older saved this as "Kind". Read once, never written. </summary>
    [JsonProperty("Kind")]
    public StageType LegacyKind { set => Type = value; }

    // Glamourer item swap
    public ulong ItemId { get; set; }
    public byte Stain1 { get; set; }
    public byte Stain2 { get; set; }

    /// <summary>
    /// Glamourer advanced dyes for this item, copied from Glamourer's state: its "Materials" entries for this slot, exactly as
    /// Glamourer wrote them (see Core/AdvancedDyes.cs). Null when the stage has none.
    /// </summary>
    public JObject? AdvancedDyes { get; set; }

    // Penumbra mod on/off: mods are identified by their Penumbra mod directory name.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> EnableMods { get; set; } = [];

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> DisableMods { get; set; } = [];

    // Penumbra mod option
    public string OptionMod { get; set; } = string.Empty;
    public string OptionGroup { get; set; } = string.Empty;

    /// <summary>
    /// Single-selection group: the option to select. Multi-selection group: the options to turn on. Options of a multi-selection group
    /// that are in neither list keep their current state (0.1.14 and older turned every unticked option off, see StripController).
    /// </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> OptionValues { get; set; } = [];

    /// <summary> Multi-selection group only: the options to turn off. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> OptionOffValues { get; set; } = [];

    /// <summary> If set, this stage waits for that step of another slot and happens in the same strip step. </summary>
    public StageLink? Link { get; set; }

    /// <summary> Whether the item is one of Glamourer's "Smallclothes (NPC)" ids (see Configuration.SmallclothesId). </summary>
    [JsonIgnore]
    public bool IsSmallclothes
        => ItemId is >= uint.MaxValue - 256ul - 14ul and <= uint.MaxValue - 256ul - 3ul;

    public string Describe()
        => Type switch
        {
            StageType.ItemSwap  => IsSmallclothes ? "Smallclothes (NPC)"
                : $"Item {ItemId} (dye {Stain1}/{Stain2}{(AdvancedDyes is { Count: > 0 } ? ", advanced dyes" : string.Empty)})",
            StageType.ModToggle => $"Mods: +[{string.Join(", ", EnableMods)}] -[{string.Join(", ", DisableMods)}]",
            StageType.ModOption => $"{OptionMod}: {OptionGroup} = {string.Join(", ", OptionValues)}"
                                 + (OptionOffValues.Count > 0 ? $", off: {string.Join(", ", OptionOffValues)}" : string.Empty),
            _                   => "?",
        };

    public ReplaceStage Clone()
        => new()
        {
            Type         = Type,
            ItemId       = ItemId,
            Stain1       = Stain1,
            Stain2       = Stain2,
            AdvancedDyes = (JObject?)AdvancedDyes?.DeepClone(),
            EnableMods   = [.. EnableMods],
            DisableMods  = [.. DisableMods],
            OptionMod    = OptionMod,
            OptionGroup  = OptionGroup,
            OptionValues = [.. OptionValues],
            OptionOffValues = [.. OptionOffValues],
            Link         = Link?.Clone(),
        };
}

[Serializable]
public class SlotConfig
{
    public ManagedSlot Slot { get; set; }

    /// <summary> Tells Body (Mod) slots apart (1, 2, ...; unique within a template, never reused while the slot exists). 0 for gear slots. </summary>
    public int Instance { get; set; }

    /// <summary> Body (Mod) only: the body mod (Penumbra mod directory) that new stages of this slot start with. </summary>
    public string DefaultMod { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsBodyMod
        => Slot == ManagedSlot.BodyMod;

    [JsonIgnore]
    public (ManagedSlot, int) Key
        => (Slot, Instance);

    /// <summary> Whether a link points at this slot. </summary>
    public bool Is(StageLink link)
        => link.Slot == Slot && link.Instance == Instance;

    public StageLink LinkTo(int step)
        => new() { Slot = Slot, Instance = Instance, Step = step };

    public bool Locked { get; set; }
    public StripMode Mode { get; set; } = StripMode.Strip;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<ReplaceStage> Stages { get; set; } = [];

    /// <summary> After the stages have run once, empty the slot. Without it the slot stays at its last stage. Stages never loop. </summary>
    public bool FinalStrip { get; set; }

    /// <summary> If set, this slot's strip (Strip mode, or the final strip in Replace mode) waits for that step of another slot. </summary>
    public StageLink? StripLink { get; set; }

    /// <summary> Whether this slot has the given step (a stage number, or the strip). </summary>
    public bool HasStep(int step)
        => step == StageLink.StripStep
            ? Mode == StripMode.Strip || FinalStrip
            : Mode == StripMode.Replace && step >= 0 && step < Stages.Count;

    public SlotConfig Clone()
        => new()
        {
            Slot       = Slot,
            Instance   = Instance,
            DefaultMod = DefaultMod,
            Locked     = Locked,
            Mode       = Mode,
            Stages     = Stages.Select(st => st.Clone()).ToList(),
            FinalStrip = FinalStrip,
            StripLink  = StripLink?.Clone(),
        };
}

/// <summary> A link from a strip template to one design row of a Glamourer automation set. </summary>
[Serializable]
public class AutomationLink
{
    /// <summary> The automation set's name. </summary>
    public string Set { get; set; } = string.Empty;

    /// <summary> The design as Glamourer saves it in automation.json: the design's GUID, or a special name such as "//Revert". </summary>
    public string Design { get; set; } = string.Empty;

    public bool Is(string set, string design)
        => Set == set && Design == design;
}

/// <summary> Damage threshold settings, either the General tab's or a template's own. </summary>
public readonly record struct ThresholdSettings(
    ThresholdMode Mode, float Percent, int StaticHp, bool Jitter, float JitterPercent, int JitterStaticHp);

/// <summary>
/// A named, saved strip order: everything on the Strip Order tab. One template is in use at a time; it can be chosen by hand or
/// switched to automatically when a linked Glamourer automation set becomes your character's enabled set.
/// </summary>
[Serializable]
public class StripTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New template";

    // Replace, not append: Dalamud's Newtonsoft settings would otherwise add the saved slots after these defaults.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<SlotConfig> Slots { get; set; } = ManagedSlotExtensions.DefaultOrder.Select(s => new SlotConfig { Slot = s }).ToList();

    public bool RandomizeOrder { get; set; }
    public bool HideWeaponAtEnd { get; set; } = true;

    /// <summary> Glamourer automation designs. When one of them is the top enabled design of your enabled set, this template is used. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<AutomationLink> AutomationLinks { get; set; } = [];

    // Per-template settings. "Use default" (true) means the General / Advanced tab setting is used.
    public bool UseDefaultThreshold { get; set; } = true;
    public ThresholdMode ThresholdMode { get; set; } = ThresholdMode.PercentOfMaxHp;
    public float ThresholdPercent { get; set; } = 25f;
    public int ThresholdStaticHp { get; set; } = 20000;
    public bool JitterEnabled { get; set; }
    public float JitterPercent { get; set; } = 5f;
    public int JitterStaticHp { get; set; } = 2000;

    public bool UseDefaultSequencing { get; set; } = true;
    public SequencingMode Sequencing { get; set; } = SequencingMode.Interleaved;

    /// <summary> Multiply this template's threshold by the content type's multiplier (Content Types tab). </summary>
    public bool UseContentMultiplier { get; set; } = true;

    /// <summary> Multiply this template's threshold by the role's multiplier (Roles tab). </summary>
    public bool UseRoleMultiplier { get; set; } = true;

    public bool UseDefaultStripTarget { get; set; } = true;
    public StripTarget StripTarget { get; set; } = StripTarget.Nothing;

    public StripTemplate Duplicate(string name)
        => new()
        {
            Name              = name,
            Slots             = Slots.Select(s => s.Clone()).ToList(),
            RandomizeOrder        = RandomizeOrder,
            HideWeaponAtEnd       = HideWeaponAtEnd,
            AutomationLinks       = [],
            UseDefaultThreshold   = UseDefaultThreshold,
            ThresholdMode         = ThresholdMode,
            ThresholdPercent      = ThresholdPercent,
            ThresholdStaticHp     = ThresholdStaticHp,
            JitterEnabled         = JitterEnabled,
            JitterPercent         = JitterPercent,
            JitterStaticHp        = JitterStaticHp,
            UseDefaultSequencing  = UseDefaultSequencing,
            Sequencing            = Sequencing,
            UseDefaultStripTarget = UseDefaultStripTarget,
            UseContentMultiplier  = UseContentMultiplier,
            UseRoleMultiplier     = UseRoleMultiplier,
            StripTarget           = StripTarget,
        };

    /// <summary> The config of a gear slot (there is exactly one of each). </summary>
    public SlotConfig Get(ManagedSlot slot)
        => Slots.First(s => s.Slot == slot);

    /// <summary> The slot a link points at, if it is still in this template. </summary>
    public SlotConfig? Find(StageLink? link)
        => link == null ? null : Slots.FirstOrDefault(s => s.Is(link));

    /// <summary> Add a new Body (Mod) slot at the end of the unlocked slots. Body (Mod) slots only have Replace stages. </summary>
    public SlotConfig AddBodyMod()
    {
        var instance = Slots.Where(s => s.IsBodyMod).Select(s => s.Instance).DefaultIfEmpty(0).Max() + 1;
        var slot     = new SlotConfig { Slot = ManagedSlot.BodyMod, Instance = instance, Mode = StripMode.Replace };
        Slots.Insert(Slots.Count(s => !s.Locked), slot);
        return slot;
    }

    /// <summary> Remove a Body (Mod) slot, and every link that points at it. </summary>
    public void RemoveBodyMod(SlotConfig slot)
    {
        if (!slot.IsBodyMod || !Slots.Remove(slot))
            return;

        foreach (var (_, link, clear) in AllLinks())
            if (slot.Is(link))
                clear();
    }

    /// <summary> The label shown for a slot. Body (Mod) slots get a number when the template has more than one, so links can tell them apart. </summary>
    public string SlotName(SlotConfig slot)
    {
        if (!slot.IsBodyMod)
            return slot.Slot.DisplayName();

        var bodyMods = Slots.Where(s => s.IsBodyMod).ToList();
        return bodyMods.Count > 1 ? $"{slot.Slot.DisplayName()} #{bodyMods.IndexOf(slot) + 1}" : slot.Slot.DisplayName();
    }

    /// <summary> Unlocked slots first (in strip order), locked slots after them. Stable, so each group keeps its order. </summary>
    public void SortLockedLast()
        => Slots = Slots.Where(s => !s.Locked).Concat(Slots.Where(s => s.Locked)).ToList();

    /// <summary> Whether a link can be used right now: the partner slot is unlocked and has that step. </summary>
    public bool LinkActive(StageLink? link)
        => Find(link) is { Locked: false } partner && partner.HasStep(link!.Step);

    /// <summary> A stage of a slot was deleted: links to it are removed, links to later stages move up by one. </summary>
    public void OnStageRemoved(SlotConfig slot, int stage)
    {
        foreach (var link in AllLinks())
        {
            if (link.Holder != slot && slot.Is(link.Link) && link.Link.Step >= stage)
            {
                if (link.Link.Step == stage)
                    link.Clear();
                else
                    link.Link.Step--;
            }
        }
    }

    /// <summary> Every link in this template, with a way to remove it. </summary>
    public IEnumerable<(SlotConfig Holder, StageLink Link, Action Clear)> AllLinks()
    {
        foreach (var slot in Slots.ToList())
        {
            if (slot.StripLink is { } sl)
                yield return (slot, sl, () => slot.StripLink = null);
            foreach (var stage in slot.Stages.ToList())
                if (stage.Link is { } l)
                    yield return (slot, l, () => stage.Link = null);
        }
    }

    /// <summary> The link held by one step of a slot (a stage number, or the strip). </summary>
    public static StageLink? LinkOf(SlotConfig slot, int step)
        => step == StageLink.StripStep ? slot.StripLink : step >= 0 && step < slot.Stages.Count ? slot.Stages[step].Link : null;

    /// <summary> Whether linking (slot, step) to target would make a loop (target already waits, directly or not, on (slot, step)). </summary>
    public bool WouldLoop(SlotConfig slot, int step, StageLink target)
    {
        var seen    = new HashSet<(ManagedSlot, int, int)>();
        var current = target;
        while (current != null && seen.Add((current.Slot, current.Instance, current.Step)))
        {
            if (current.Is(slot, step))
                return true;

            current = Find(current) is { } holder ? LinkOf(holder, current.Step) : null;
        }

        return current != null;
    }

    /// <summary> Make sure every managed slot appears exactly once (config files from older versions or hand edits). </summary>
    public void Normalize()
    {
        // Gear slots: exactly once each, instance 0. Body (Mod) slots: any number, each with its own instance number, and only
        // what Body (Mod) can do (Replace with Penumbra stages, never locked, no strip).
        var seen = new HashSet<ManagedSlot>();
        var ids  = new HashSet<int>();
        Slots = Slots.Where(s => s.IsBodyMod || (s.Slot.IsGear() && seen.Add(s.Slot))).ToList();
        foreach (var slot in Slots)
        {
            if (!slot.IsBodyMod)
            {
                slot.Instance = 0;
                continue;
            }

            if (slot.Instance <= 0 || !ids.Add(slot.Instance))
            {
                slot.Instance = Math.Max(1, ids.DefaultIfEmpty(0).Max() + 1);
                ids.Add(slot.Instance);
            }

            slot.Locked     = false;
            slot.Mode       = StripMode.Replace;
            slot.FinalStrip = false;
            slot.StripLink  = null;
            foreach (var stage in slot.Stages.Where(st => st.Type == StageType.ItemSwap))
                stage.Type = StageType.ModToggle;
        }

        foreach (var slot in ManagedSlotExtensions.DefaultOrder.Where(s => !seen.Contains(s)))
            Slots.Add(new SlotConfig { Slot = slot });
        AutomationLinks = AutomationLinks.Where(l => l.Set.Length > 0 && l.Design.Length > 0)
            .DistinctBy(l => (l.Set, l.Design)).ToList();
        SortLockedLast();

        // Drop links that point at their own slot or are broken. Loops are refused by the editor, and the controller never gets stuck on one.
        foreach (var (holder, link, clear) in AllLinks())
        {
            if (link.Slot != ManagedSlot.BodyMod)
                link.Instance = 0;

            if (holder.Is(link) || Find(link) == null || link.Step < StageLink.StripStep)
                clear();
        }

        if (string.IsNullOrWhiteSpace(Name))
            Name = "Unnamed template";
    }
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 3;

    // General
    public bool Enabled { get; set; } = true;

    /// <summary> Persisted so the kill switch survives a plugin reload or game restart. </summary>
    public bool Panicked { get; set; }

    public ThresholdMode ThresholdMode { get; set; } = ThresholdMode.PercentOfMaxHp;
    public float ThresholdPercent { get; set; } = 25f;
    public int ThresholdStaticHp { get; set; } = 20000;
    public bool JitterEnabled { get; set; }
    public float JitterPercent { get; set; } = 5f;
    public int JitterStaticHp { get; set; } = 2000;

    // Redress modes (combinable). Manual is always available.
    public bool RedressAfterOutOfCombat { get; set; }
    public int RedressOutOfCombatSeconds { get; set; } = 30;
    public bool RedressOnDeath { get; set; }

    /// <summary> Redress when you come back to life somewhere else: return to the starting point, PvP respawn. </summary>
    public bool RedressOnRespawn { get; set; }

    /// <summary> Redress when someone raises you where you fell. </summary>
    public bool RedressOnRevive { get; set; }

    // Strip templates
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<StripTemplate> Templates { get; set; } = [];

    public Guid ActiveTemplateId { get; set; }

    /// <summary> Switch templates when your Glamourer automation set changes (only templates with linked sets). </summary>
    public bool FollowGlamourerAutomation { get; set; } = true;

    /// <summary> The template in use. Normalize() guarantees there is at least one. </summary>
    [JsonIgnore]
    public StripTemplate ActiveTemplate
        => Templates.FirstOrDefault(t => t.Id == ActiveTemplateId) ?? Templates[0];

    // Strip order settings from 0.1.7 and older: read once to build the "Default" template, never written again.
    private List<SlotConfig>? _legacySlots;
    private bool?             _legacyRandomize;
    private bool?             _legacyHideWeapon;

    [JsonProperty("Slots")]
    public List<SlotConfig> LegacySlots { set => _legacySlots = value; }

    [JsonProperty("RandomizeOrder")]
    public bool LegacyRandomizeOrder { set => _legacyRandomize = value; }

    [JsonProperty("HideWeaponAtEnd")]
    public bool LegacyHideWeaponAtEnd { set => _legacyHideWeapon = value; }

    // Content types
    public Dictionary<ContentCategory, bool> EnabledContent { get; set; } =
        Enum.GetValues<ContentCategory>().ToDictionary(c => c, _ => true);

    // Behaviour / advanced
    public SequencingMode Sequencing { get; set; } = SequencingMode.Interleaved;
    public bool OutfitChangeDetection { get; set; } = true;
    public int OutfitChangeSensitivity { get; set; } = 1;

    /// <summary> If something else (an automation, a job change, a zone change) puts stripped clothes back on mid-session, strip them again. </summary>
    public bool KeepStripped { get; set; } = true;

    public StripTarget StripTarget { get; set; } = StripTarget.Nothing;

    /// <summary> Minimum milliseconds between two appearance writes, so sync plugins are not spammed. </summary>
    public int StepDebounceMs { get; set; } = 400;

    public bool ChatFeedback { get; set; } = true;

    /// <summary> Go into panic mode as soon as a player synced through Lightless, PlayerSync or Snowcloak appears near you. </summary>
    public bool PanicOnSyncedPlayer { get; set; }

    /// <summary> Glamourer's "Smallclothes (NPC)" item exists for these slots only (Glamourer/Gui/Equipment/ItemCombo.cs, Slot.IsEquipment()). </summary>
    public static bool HasSmallclothes(ManagedSlot slot)
        => slot is ManagedSlot.Head or ManagedSlot.Body or ManagedSlot.Hands or ManagedSlot.Legs or ManagedSlot.Feet;

    /// <summary> Glamourer's id for "Smallclothes (NPC)": uint.MaxValue - 256 - slot (Glamourer/Services/ItemManager.cs). Left ring maps to right ring. </summary>
    public static ulong SmallclothesId(ManagedSlot slot)
    {
        var s = slot == ManagedSlot.LFinger ? (uint)ManagedSlot.RFinger : (uint)slot;
        return uint.MaxValue - 256u - s;
    }

    // ---------------------------------------------------------------- Reset to Default, one tab at a time. Templates are never touched.

    /// <summary> General tab, except the Enabled switch and panic state, which are states rather than settings. </summary>
    public void ResetGeneral()
    {
        var d = new Configuration();
        ThresholdMode             = d.ThresholdMode;
        ThresholdPercent          = d.ThresholdPercent;
        ThresholdStaticHp         = d.ThresholdStaticHp;
        JitterEnabled             = d.JitterEnabled;
        JitterPercent             = d.JitterPercent;
        JitterStaticHp            = d.JitterStaticHp;
        RedressAfterOutOfCombat   = d.RedressAfterOutOfCombat;
        RedressOutOfCombatSeconds = d.RedressOutOfCombatSeconds;
        RedressOnDeath            = d.RedressOnDeath;
        RedressOnRespawn          = d.RedressOnRespawn;
        RedressOnRevive           = d.RedressOnRevive;
        ChatFeedback              = d.ChatFeedback;
    }

    public void ResetContentTypes()
    {
        var d = new Configuration();
        EnabledContent     = d.EnabledContent;
        ContentMultipliers = d.ContentMultipliers;
    }

    public void ResetRoles()
    {
        var d = new Configuration();
        EnabledRoles    = d.EnabledRoles;
        RoleMultipliers = d.RoleMultipliers;
    }

    public void ResetAdvanced()
    {
        var d = new Configuration();
        Sequencing                = d.Sequencing;
        StripTarget               = d.StripTarget;
        KeepStripped              = d.KeepStripped;
        FollowGlamourerAutomation = d.FollowGlamourerAutomation;
        OutfitChangeDetection     = d.OutfitChangeDetection;
        OutfitChangeSensitivity   = d.OutfitChangeSensitivity;
        StepDebounceMs            = d.StepDebounceMs;
        PanicOnSyncedPlayer       = d.PanicOnSyncedPlayer;
    }

    public ThresholdSettings ThresholdFor(StripTemplate t)
        => t.UseDefaultThreshold
            ? new ThresholdSettings(ThresholdMode, ThresholdPercent, ThresholdStaticHp, JitterEnabled, JitterPercent, JitterStaticHp)
            : new ThresholdSettings(t.ThresholdMode, t.ThresholdPercent, t.ThresholdStaticHp, t.JitterEnabled, t.JitterPercent, t.JitterStaticHp);

    public SequencingMode SequencingFor(StripTemplate t)
        => t.UseDefaultSequencing ? Sequencing : t.Sequencing;

    public StripTarget StripTargetFor(StripTemplate t)
        => t.UseDefaultStripTarget ? StripTarget : t.StripTarget;

    public bool IsContentEnabled(ContentCategory c)
        => !EnabledContent.TryGetValue(c, out var v) || v;

    public const float MinMultiplier = 0.1f;
    public const float MaxMultiplier = 10f;

    /// <summary> Damage threshold multiplier per content type: above 1 strips slower, below 1 faster. </summary>
    public Dictionary<ContentCategory, float> ContentMultipliers { get; set; } =
        Enum.GetValues<ContentCategory>().ToDictionary(c => c, _ => 1f);

    public Dictionary<RoleType, bool> EnabledRoles { get; set; } =
        Enum.GetValues<RoleType>().ToDictionary(r => r, _ => true);

    public Dictionary<RoleType, float> RoleMultipliers { get; set; } =
        Enum.GetValues<RoleType>().ToDictionary(r => r, _ => 1f);

    public float ContentMultiplier(ContentCategory c)
        => ContentMultipliers.TryGetValue(c, out var v) ? Math.Clamp(v, MinMultiplier, MaxMultiplier) : 1f;

    /// <summary> Jobs without a combat role (crafters, gatherers) are always enabled with x1. </summary>
    public bool IsRoleEnabled(RoleType? r)
        => r is not { } role || !EnabledRoles.TryGetValue(role, out var v) || v;

    public float RoleMultiplier(RoleType? r)
        => r is { } role && RoleMultipliers.TryGetValue(role, out var v) ? Math.Clamp(v, MinMultiplier, MaxMultiplier) : 1f;

    /// <summary> The multiplier a template's threshold gets here, with this role. </summary>
    public float MultiplierFor(StripTemplate t, ContentCategory c, RoleType? r)
        => (t.UseContentMultiplier ? ContentMultiplier(c) : 1f) * (t.UseRoleMultiplier ? RoleMultiplier(r) : 1f);

    /// <summary> ClassJob sheet Role column to a role: 1 tank, 2 melee and 3 ranged DPS, 4 healer, anything else none. </summary>
    public static RoleType? RoleFromSheet(byte role)
        => role switch
        {
            1     => RoleType.Tank,
            2 or 3 => RoleType.Dps,
            4     => RoleType.Healer,
            _     => null,
        };

    /// <summary> Upgrade older settings and repair hand edits: at least one template, every slot exactly once, a valid active template. </summary>
    public void Normalize()
    {
        Version = 3;
        if (Templates.Count == 0)
        {
            var first = new StripTemplate { Name = "Default" };
            if (_legacySlots != null)
                first.Slots = _legacySlots;
            if (_legacyRandomize is { } r)
                first.RandomizeOrder = r;
            if (_legacyHideWeapon is { } h)
                first.HideWeaponAtEnd = h;
            Templates.Add(first);
            ActiveTemplateId = first.Id;
        }

        _legacySlots      = null;
        _legacyRandomize  = null;
        _legacyHideWeapon = null;

        var ids = new HashSet<Guid>();
        foreach (var t in Templates)
        {
            if (t.Id == Guid.Empty || !ids.Add(t.Id))
            {
                t.Id = Guid.NewGuid();
                ids.Add(t.Id);
            }

            t.Normalize();
        }

        if (Templates.All(t => t.Id != ActiveTemplateId))
            ActiveTemplateId = Templates[0].Id;

        foreach (var c in Enum.GetValues<ContentCategory>())
        {
            EnabledContent.TryAdd(c, true);
            ContentMultipliers.TryAdd(c, 1f);
        }

        foreach (var r in Enum.GetValues<RoleType>())
        {
            EnabledRoles.TryAdd(r, true);
            RoleMultipliers.TryAdd(r, 1f);
        }
    }

    public void Save()
        => Plugin.PluginInterface.SavePluginConfig(this);
}
