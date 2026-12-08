using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Configuration;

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

public enum StageKind
{
    /// <summary> Kind A: Glamourer item swap. </summary>
    ItemSwap,

    /// <summary> Kind B: enable/disable whole Penumbra mods. </summary>
    ModToggle,

    /// <summary> Kind C: change an option group of one Penumbra mod. </summary>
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
    public StageKind Kind { get; set; } = StageKind.ItemSwap;

    // Kind A
    public ulong ItemId { get; set; }
    public byte Stain1 { get; set; }
    public byte Stain2 { get; set; }

    // Kind B: mods are identified by their Penumbra mod directory name.
    public List<string> EnableMods { get; set; } = [];
    public List<string> DisableMods { get; set; } = [];

    // Kind C
    public string OptionMod { get; set; } = string.Empty;
    public string OptionGroup { get; set; } = string.Empty;
    public List<string> OptionValues { get; set; } = [];

    public string Describe()
        => Kind switch
        {
            StageKind.ItemSwap  => $"Item {ItemId} (dye {Stain1}/{Stain2})",
            StageKind.ModToggle => $"Mods: +[{string.Join(", ", EnableMods)}] -[{string.Join(", ", DisableMods)}]",
            StageKind.ModOption => $"{OptionMod}: {OptionGroup} = {string.Join(", ", OptionValues)}",
            _                   => "?",
        };
}

[Serializable]
public class SlotConfig
{
    public ManagedSlot Slot { get; set; }
    public bool Locked { get; set; }
    public StripMode Mode { get; set; } = StripMode.Strip;
    public List<ReplaceStage> Stages { get; set; } = [];

    /// <summary> After the stages have run once, empty the slot. Without it the slot stays at its last stage. Stages never loop. </summary>
    public bool FinalStrip { get; set; }
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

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

    // Strip order
    public List<SlotConfig> Slots { get; set; } = ManagedSlotExtensions.DefaultOrder.Select(s => new SlotConfig { Slot = s }).ToList();
    public bool RandomizeOrder { get; set; }
    public bool HideWeaponAtEnd { get; set; } = true;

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

    /// <summary> Make sure every managed slot appears exactly once (config files from older versions or hand edits). </summary>
    public void Normalize()
    {
        var seen = new HashSet<ManagedSlot>();
        Slots = Slots.Where(s => Enum.IsDefined(s.Slot) && seen.Add(s.Slot)).ToList();
        foreach (var slot in ManagedSlotExtensions.DefaultOrder.Where(s => !seen.Contains(s)))
            Slots.Add(new SlotConfig { Slot = slot });
        foreach (var c in Enum.GetValues<ContentCategory>())
            EnabledContent.TryAdd(c, true);
    }

    public void Save()
        => Plugin.PluginInterface.SavePluginConfig(this);
}
