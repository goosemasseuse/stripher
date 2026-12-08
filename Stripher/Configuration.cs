using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Configuration;
using Newtonsoft.Json;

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
}

public static class ManagedSlotExtensions
{
    public static readonly ManagedSlot[] DefaultOrder =
    [
        ManagedSlot.Head, ManagedSlot.Hands, ManagedSlot.Feet, ManagedSlot.Body, ManagedSlot.Legs,
        ManagedSlot.Wrists, ManagedSlot.Neck, ManagedSlot.Ears, ManagedSlot.RFinger, ManagedSlot.LFinger,
    ];

    public static string DisplayName(this ManagedSlot slot)
        => slot switch
        {
            ManagedSlot.Wrists  => "Wrists (bracelet)",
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

    // Penumbra mod on/off: mods are identified by their Penumbra mod directory name.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> EnableMods { get; set; } = [];

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> DisableMods { get; set; } = [];

    // Penumbra mod option
    public string OptionMod { get; set; } = string.Empty;
    public string OptionGroup { get; set; } = string.Empty;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> OptionValues { get; set; } = [];

    public string Describe()
        => Type switch
        {
            StageType.ItemSwap  => $"Item {ItemId} (dye {Stain1}/{Stain2})",
            StageType.ModToggle => $"Mods: +[{string.Join(", ", EnableMods)}] -[{string.Join(", ", DisableMods)}]",
            StageType.ModOption => $"{OptionMod}: {OptionGroup} = {string.Join(", ", OptionValues)}",
            _                   => "?",
        };

    public ReplaceStage Clone()
        => new()
        {
            Type         = Type,
            ItemId       = ItemId,
            Stain1       = Stain1,
            Stain2       = Stain2,
            EnableMods   = [.. EnableMods],
            DisableMods  = [.. DisableMods],
            OptionMod    = OptionMod,
            OptionGroup  = OptionGroup,
            OptionValues = [.. OptionValues],
        };
}

[Serializable]
public class SlotConfig
{
    public ManagedSlot Slot { get; set; }
    public bool Locked { get; set; }
    public StripMode Mode { get; set; } = StripMode.Strip;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<ReplaceStage> Stages { get; set; } = [];

    /// <summary> After the stages have run once, empty the slot. Without it the slot stays at its last stage. Stages never loop. </summary>
    public bool FinalStrip { get; set; }

    public SlotConfig Clone()
        => new()
        {
            Slot       = Slot,
            Locked     = Locked,
            Mode       = Mode,
            Stages     = Stages.Select(st => st.Clone()).ToList(),
            FinalStrip = FinalStrip,
        };
}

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

    /// <summary> Names of Glamourer automation sets. When one of them becomes your enabled set, this template is used. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> LinkedAutomations { get; set; } = [];

    public StripTemplate Duplicate(string name)
        => new()
        {
            Name              = name,
            Slots             = Slots.Select(s => s.Clone()).ToList(),
            RandomizeOrder    = RandomizeOrder,
            HideWeaponAtEnd   = HideWeaponAtEnd,
            LinkedAutomations = [],
        };

    /// <summary> Make sure every managed slot appears exactly once (config files from older versions or hand edits). </summary>
    public void Normalize()
    {
        var seen = new HashSet<ManagedSlot>();
        Slots = Slots.Where(s => Enum.IsDefined(s.Slot) && seen.Add(s.Slot)).ToList();
        foreach (var slot in ManagedSlotExtensions.DefaultOrder.Where(s => !seen.Contains(s)))
            Slots.Add(new SlotConfig { Slot = slot });
        LinkedAutomations = LinkedAutomations.Where(n => n.Length > 0).Distinct().ToList();
        if (string.IsNullOrWhiteSpace(Name))
            Name = "Unnamed template";
    }
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;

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

    public bool IsContentEnabled(ContentCategory c)
        => !EnabledContent.TryGetValue(c, out var v) || v;

    /// <summary> Upgrade older settings and repair hand edits: at least one template, every slot exactly once, a valid active template. </summary>
    public void Normalize()
    {
        Version = 2;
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
            EnabledContent.TryAdd(c, true);
    }

    public void Save()
        => Plugin.PluginInterface.SavePluginConfig(this);
}
