using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Configuration;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Stripher;

/// <summary>
/// The managed slots: the 10 gear slots, whose values match Glamourer.Api's ApiEquipSlot (and Penumbra.GameData's EquipSlot), and
/// Facewear, which Glamourer keeps apart as a "bonus item" (ApiBonusSlot.Glasses) and which has no ApiEquipSlot value.
/// </summary>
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

    /// <summary> Not an ApiEquipSlot: Glamourer's bonus item slot "Glasses". Never pass it to SetItem. </summary>
    Facewear = 200,

    /// <summary>
    /// Not gear: a "Body (Mod)" slot that only runs Penumbra stages on your bare body mod. A template can hold any number of them,
    /// told apart by <see cref="SlotConfig.Instance"/>. Never passed to Glamourer.
    /// </summary>
    BodyMod = 201,

    /// <summary>
    /// Not gear: the Weapon slot of a Strip Order (0.6.0), whose only change is Hide Weapon (the game's "weapon visible" toggle through
    /// Glamourer; the weapon stays equipped). Never passed to SetItem.
    /// </summary>
    Weapon = 202,
}

public static class ManagedSlotExtensions
{
    /// <summary> The 10 gear slots in Glamourer's order. </summary>
    public static readonly ManagedSlot[] GearSlots =
    [
        ManagedSlot.Head, ManagedSlot.Body, ManagedSlot.Hands, ManagedSlot.Legs, ManagedSlot.Feet,
        ManagedSlot.Ears, ManagedSlot.Neck, ManagedSlot.Wrists, ManagedSlot.RFinger, ManagedSlot.LFinger,
    ];

    /// <summary> The order Fill with Basic Strip (and a new install's Default template) takes the gear off in (0.6.0). </summary>
    public static readonly ManagedSlot[] DefaultOrder =
    [
        ManagedSlot.Head, ManagedSlot.Body, ManagedSlot.Hands, ManagedSlot.Legs, ManagedSlot.Feet,
        ManagedSlot.Ears, ManagedSlot.Neck, ManagedSlot.Wrists, ManagedSlot.RFinger, ManagedSlot.LFinger,
        ManagedSlot.Facewear,
    ];

    /// <summary> A real gear slot (the 10 gear slots and Facewear): not Body (Mod) or Weapon, not an unknown value. </summary>
    public static bool IsGear(this ManagedSlot slot)
        => slot is not (ManagedSlot.BodyMod or ManagedSlot.Weapon) && Enum.IsDefined(slot);

    /// <summary> Every slot a change can pick, in the order the slot dropdown lists them (0.6.0). </summary>
    public static readonly ManagedSlot[] ChangeSlots =
    [
        ManagedSlot.Head, ManagedSlot.Body, ManagedSlot.Hands, ManagedSlot.Legs, ManagedSlot.Feet,
        ManagedSlot.Ears, ManagedSlot.Neck, ManagedSlot.Wrists, ManagedSlot.RFinger, ManagedSlot.LFinger,
        ManagedSlot.Facewear, ManagedSlot.BodyMod, ManagedSlot.Weapon,
    ];

    public static string DisplayName(this ManagedSlot slot)
        => slot switch
        {
            ManagedSlot.BodyMod => "Body (Mod)",
            ManagedSlot.Wrists  => "Wrists",
            ManagedSlot.Neck    => "Neck",
            ManagedSlot.Ears    => "Ears",
            ManagedSlot.RFinger => "Right Ring",
            ManagedSlot.LFinger => "Left Ring",
            ManagedSlot.Facewear => "Facewear",
            ManagedSlot.Weapon  => "Weapon",
            _                   => slot.ToString(),
        };

    /// <summary>
    /// Property name Glamourer uses for this slot inside the "Equipment" object of GetState's JSON (EquipSlot enum member name).
    /// Facewear is "Glasses" inside the "Bonus" object (Glamourer/Designs/DesignBase.cs, SerializeBonusItems).
    /// </summary>
    public static string JsonKey(this ManagedSlot slot)
        => slot == ManagedSlot.Facewear ? AppearanceKeys.Facewear : slot.ToString();

    /// <summary> Whether Glamourer treats this slot as a bonus item (no dyes, no Smallclothes, set with SetBonusItem). </summary>
    public static bool IsBonus(this ManagedSlot slot)
        => slot == ManagedSlot.Facewear;
}

/// <summary> The stats (and buttons) the server info bar and the quick stats window can show. </summary>
public static class StatKeys
{
    public const string Status   = "status";
    public const string Template = "template";
    public const string Piece    = "piece";
    public const string Stage    = "stage";
    public const string Damage   = "damage";
    public const string Redress  = "redress";
    public const string Panic    = "panic";
    public const string Perform  = "perform";
    public const string Gamble   = "gamble";

    /// <summary> Leftmost first. </summary>
    public static readonly string[] DefaultDtrOrder = [Damage, Stage, Piece, Template, Status];

    public static readonly string[] DefaultQuickOrder = [Status, Template, Piece, Stage, Damage, Redress, Perform, Gamble, Panic];

    public static string Label(string key)
        => key switch
        {
            Status   => "Active status",
            Template => "Template in use",
            Piece    => "Damage per stage",
            Stage    => "Strip stage",
            Damage   => "Damage towards the next stage (only while combat damage strips you)",
            Redress  => "Redress button (only during a session)",
            Panic    => "PANIC Dress! / Resume button",
            Perform  => "Perform / Stop button (Performance Mode)",
            Gamble   => "Gamble / Stop button (Gambling Mode)",
            _        => key,
        };
}

public static class AppearanceKeys
{
    /// <summary> The key Stripher's snapshots use for the Facewear slot: Glamourer's BonusItemFlag name. </summary>
    public const string Facewear = "Glasses";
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
/// What one change of a stage does (0.6.0). Saved by number, so never reorder these; new ones go at the end. The dropdown's order is
/// <see cref="StripChange.TypeOrder"/>.
/// </summary>
public enum ChangeType
{
    /// <summary> Empty the slot (to nothing, or to Smallclothes: see <see cref="StripChange.TakeOffTo"/>). </summary>
    TakeOff,

    /// <summary> Put a Glamourer item (with its dyes and advanced dyes) in the slot ("Swap or Add Item"). </summary>
    SwapItem,

    /// <summary> Turn whole Penumbra mods off, then others on ("Toggle Mod On/Off"). </summary>
    ToggleMods,

    /// <summary> Change one option group of one Penumbra mod. </summary>
    SetModOption,

    /// <summary> Turn Glamourer's "Visor Toggled" on or off (Head only). </summary>
    ToggleVisor,

    /// <summary> Hide the weapon with the game's own "weapon visible" toggle (the Weapon slot only). </summary>
    HideWeapon,

    /// <summary>
    /// Dye the item in the slot at this point, keeping the item ("Set or Change Dyes"). On Body (Mod) it dyes any number of gear slots
    /// (see <see cref="StripChange.DyeEntries"/>), since body mods dye through a gear slot's advanced dyes.
    /// </summary>
    SetDyes,

    /// <summary> Show the weapon again with the game's own "weapon visible" toggle (the Weapon slot only). </summary>
    ShowWeapon,
}

/// <summary>
/// One change (0.6.0): a slot, and what happens to it. A stage's first change is its Main Change, the others its Linked Changes, which
/// all happen on the same trigger.
/// </summary>
[Serializable]
public class StripChange
{
    public ManagedSlot Slot { get; set; } = ManagedSlot.Body;
    public ChangeType Type { get; set; } = ChangeType.TakeOff;

    /// <summary> Take Off: what the slot is emptied to. Null: the template's Take Off To (Template Settings). </summary>
    public StripTarget? TakeOffTo { get; set; }

    // Swap or Add Item
    public ulong ItemId { get; set; }

    // Dyes: Swap or Add Item and Set or Change Dyes on a gear slot.
    public byte Stain1 { get; set; }
    public byte Stain2 { get; set; }

    /// <summary>
    /// Glamourer advanced dyes for the item, copied from Glamourer's state: its "Materials" entries for the slot, exactly as Glamourer
    /// wrote them (see Core/AdvancedDyes.cs). Null when there are none.
    /// </summary>
    public JObject? AdvancedDyes { get; set; }

    /// <summary>
    /// Set or Change Dyes on Body (Mod): one entry per gear slot it dyes (body mods dye through a gear slot's advanced dyes, such as
    /// piercings on Body, nails on Hands and Feet). Each entry is a Set or Change Dyes change on that gear slot.
    /// </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<StripChange> DyeEntries { get; set; } = [];

    // Toggle Mod On/Off: mods are identified by their Penumbra mod directory name.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> EnableMods { get; set; } = [];

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> DisableMods { get; set; } = [];

    // Set Mod Option
    public string OptionMod { get; set; } = string.Empty;
    public string OptionGroup { get; set; } = string.Empty;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> OptionValues { get; set; } = [];

    // Toggle Visor: Glamourer's "Visor Toggled" state (MetaFlag.VisorState).
    public bool VisorOn { get; set; } = true;

    // The first 0.6.0 test build: Swap Item could keep the worn item and only dye it, and Penumbra and visor changes could tick "Also
    // change dyes" (on Body (Mod), for one dye slot). Both are Set or Change Dyes changes now (see StripStage.Normalize). Read, never
    // written.
    [JsonProperty("KeepItem")]
    private bool LegacyKeepItem { set => _legacyKeepItem = value; }

    [JsonProperty("ChangeDyes")]
    private bool LegacyChangeDyes { set => _legacyChangeDyes = value; }

    [JsonProperty("DyeSlot")]
    private ManagedSlot LegacyDyeSlot { set => _legacyDyeSlot = value; }

    [JsonIgnore]
    internal bool _legacyKeepItem;

    [JsonIgnore]
    internal bool _legacyChangeDyes;

    [JsonIgnore]
    internal ManagedSlot _legacyDyeSlot = ManagedSlot.Body;

    /// <summary>
    /// The editor's item for dye previews of a change that doesn't pick its own item: the item the Strip Order has put in the slot by
    /// this point, or 0 for whatever you're wearing. Worked out each time the editor draws; never saved.
    /// </summary>
    [JsonIgnore]
    public ulong PreviewItemId { get; set; }

    /// <summary> The item dye previews show: the change's own item for Swap or Add Item, else <see cref="PreviewItemId"/>. 0: what you wear. </summary>
    [JsonIgnore]
    public ulong ShownItemId
        => Type == ChangeType.SwapItem ? ItemId : PreviewItemId;

    /// <summary> Whether this change dyes the item in its own gear slot (Swap or Add Item, and Set or Change Dyes on gear). </summary>
    [JsonIgnore]
    public bool Dyes
        => Type == ChangeType.SwapItem || Type == ChangeType.SetDyes && Slot != ManagedSlot.BodyMod;

    /// <summary> Whether this is Set or Change Dyes on Body (Mod), which dyes the gear slots of its <see cref="DyeEntries"/>. </summary>
    [JsonIgnore]
    public bool DyesBodyMod
        => Type == ChangeType.SetDyes && Slot == ManagedSlot.BodyMod;

    /// <summary> The gear slots whose item or dyes this change touches (its own, or its dye entries' for Body (Mod)). </summary>
    public IEnumerable<ManagedSlot> GearSlots()
        => DyesBodyMod ? DyeEntries.Select(e => e.Slot).Where(sl => sl.IsGear()).Distinct()
            : Slot.IsGear() ? [Slot] : [];

    /// <summary> Whether the item is one of Glamourer's "Smallclothes (NPC)" ids (see Configuration.SmallclothesId). </summary>
    [JsonIgnore]
    public bool IsSmallclothes
        => Type == ChangeType.SwapItem && ItemId is >= uint.MaxValue - 256ul - 14ul and <= uint.MaxValue - 256ul - 3ul;

    /// <summary> The change types in the order the dropdown lists them. </summary>
    public static readonly ChangeType[] TypeOrder =
    [
        ChangeType.TakeOff, ChangeType.SwapItem, ChangeType.SetModOption, ChangeType.ToggleMods, ChangeType.SetDyes,
        ChangeType.ToggleVisor, ChangeType.HideWeapon, ChangeType.ShowWeapon,
    ];

    /// <summary> Which change types a slot offers. </summary>
    public static bool Fits(ManagedSlot slot, ChangeType type)
        => slot switch
        {
            ManagedSlot.Weapon   => type is ChangeType.HideWeapon or ChangeType.ShowWeapon,
            ManagedSlot.BodyMod  => type is ChangeType.ToggleMods or ChangeType.SetModOption or ChangeType.SetDyes,
            // Facewear is a bonus item with its own item list and no dyes, which the item and dye dropdowns don't handle.
            ManagedSlot.Facewear => type is ChangeType.TakeOff or ChangeType.ToggleMods or ChangeType.SetModOption,
            ManagedSlot.Head     => type is not (ChangeType.HideWeapon or ChangeType.ShowWeapon),
            _                    => type is not (ChangeType.HideWeapon or ChangeType.ShowWeapon or ChangeType.ToggleVisor),
        };

    /// <summary> The gear slots a Body (Mod) dye entry can pick: the dyeable ones. </summary>
    public static bool IsDyeSlot(ManagedSlot slot)
        => slot.IsGear() && !slot.IsBonus();

    /// <summary> The first change type a slot offers, for a new change or after picking another slot. </summary>
    public static ChangeType FirstFit(ManagedSlot slot)
        => TypeOrder.First(t => Fits(slot, t));

    public string Describe()
        => Type switch
        {
            ChangeType.TakeOff      => $"{Slot.DisplayName()}: take off",
            ChangeType.SwapItem     => IsSmallclothes ? $"{Slot.DisplayName()}: Smallclothes (NPC)"
                : $"{Slot.DisplayName()}: item {ItemId} (dye {Stain1}/{Stain2}{(AdvancedDyes is { Count: > 0 } ? ", advanced dyes" : string.Empty)})",
            ChangeType.SetDyes      => DyesBodyMod
                ? $"{Slot.DisplayName()}: dyes on {string.Join(", ", DyeEntries.Select(e => e.Slot.DisplayName()))}"
                : $"{Slot.DisplayName()}: dye {Stain1}/{Stain2}{(AdvancedDyes is { Count: > 0 } ? ", advanced dyes" : string.Empty)}",
            ChangeType.ToggleMods   => $"{Slot.DisplayName()}: mods +[{string.Join(", ", EnableMods)}] -[{string.Join(", ", DisableMods)}]",
            ChangeType.SetModOption => $"{Slot.DisplayName()}: {OptionMod}: {OptionGroup} = {string.Join(", ", OptionValues)}",
            ChangeType.ToggleVisor  => $"{Slot.DisplayName()}: visor {(VisorOn ? "on" : "off")}",
            ChangeType.HideWeapon   => "Weapon: hide",
            ChangeType.ShowWeapon   => "Weapon: show",
            _                       => "?",
        };

    public StripChange Clone()
        => new()
        {
            Slot         = Slot,
            Type         = Type,
            TakeOffTo    = TakeOffTo,
            ItemId       = ItemId,
            Stain1       = Stain1,
            Stain2       = Stain2,
            AdvancedDyes = (JObject?)AdvancedDyes?.DeepClone(),
            DyeEntries   = DyeEntries.Select(e => e.Clone()).ToList(),
            EnableMods   = [.. EnableMods],
            DisableMods  = [.. DisableMods],
            OptionMod    = OptionMod,
            OptionGroup  = OptionGroup,
            OptionValues = [.. OptionValues],
            VisorOn      = VisorOn,
        };

    /// <summary> A Body (Mod) dye entry: Set or Change Dyes on one gear slot. </summary>
    public static StripChange DyeEntry(ManagedSlot slot)
        => new() { Slot = slot, Type = ChangeType.SetDyes };

    /// <summary> Keep the change to what its slot offers (config files from hand edits or newer versions). </summary>
    public void Normalize()
    {
        if (!Enum.IsDefined(Slot))
            Slot = ManagedSlot.Body;
        if (!Enum.IsDefined(Type) || !Fits(Slot, Type))
            Type = FirstFit(Slot);
        EnableMods   ??= [];
        DisableMods  ??= [];
        OptionMod    ??= string.Empty;
        OptionGroup  ??= string.Empty;
        OptionValues ??= [];
        DyeEntries   = (DyeEntries ?? []).Where(e => e != null && IsDyeSlot(e.Slot)).ToList();
        foreach (var e in DyeEntries)
        {
            e.Type = ChangeType.SetDyes;
            e.DyeEntries.Clear();
        }
    }

    /// <summary>
    /// The first 0.6.0 test build's dyes, as Set or Change Dyes changes: a Swap Item that kept the worn item becomes one, and "Also
    /// change dyes" on a Penumbra or visor change becomes a Linked Change after it. Returns the changes to put in this one's place.
    /// </summary>
    internal IEnumerable<StripChange> ConvertLegacyDyes()
    {
        if (_legacyKeepItem && Type == ChangeType.SwapItem)
        {
            Type   = ChangeType.SetDyes;
            ItemId = 0;
        }

        var extra = _legacyChangeDyes && Type is ChangeType.ToggleMods or ChangeType.SetModOption or ChangeType.ToggleVisor
         && Slot != ManagedSlot.Facewear && Slot != ManagedSlot.Weapon;
        _legacyKeepItem   = false;
        _legacyChangeDyes = false;
        yield return this;

        if (!extra)
            yield break;

        var dyes = new StripChange { Type = ChangeType.SetDyes, Stain1 = Stain1, Stain2 = Stain2, AdvancedDyes = AdvancedDyes };
        if (Slot == ManagedSlot.BodyMod)
        {
            dyes.Slot = ManagedSlot.BodyMod;
            var entry = DyeEntry(IsDyeSlot(_legacyDyeSlot) ? _legacyDyeSlot : ManagedSlot.Body);
            (entry.Stain1, entry.Stain2, entry.AdvancedDyes) = (Stain1, Stain2, AdvancedDyes);
            dyes.DyeEntries = [entry];
            dyes.Stain1     = 0;
            dyes.Stain2     = 0;
            dyes.AdvancedDyes = null;
        }
        else
        {
            dyes.Slot = Slot;
        }

        Stain1       = 0;
        Stain2       = 0;
        AdvancedDyes = null;
        yield return dyes;
    }
}

/// <summary>
/// One stage of a Strip Order (0.6.0): one trigger runs one stage, top to bottom. Its first change is the Main Change; any others are
/// Linked Changes, which happen at the same time.
/// </summary>
[Serializable]
public class StripStage
{
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<StripChange> Changes { get; set; } = [];

    /// <summary> Randomize Order leaves a pinned stage where it is. </summary>
    public bool Pinned { get; set; }

    [JsonIgnore]
    public StripChange? Main
        => Changes.Count > 0 ? Changes[0] : null;

    /// <summary> The slots this stage touches (Body (Mod) and Weapon included), for Randomize Order and the warnings. </summary>
    public IEnumerable<ManagedSlot> Slots()
        => Changes.SelectMany(c => c.GearSlots().Prepend(c.Slot)).Distinct();

    public StripStage Clone()
        => new() { Changes = Changes.Select(c => c.Clone()).ToList(), Pinned = Pinned };

    /// <summary> A stage with one Take Off change. </summary>
    public static StripStage TakeOff(ManagedSlot slot)
        => new() { Changes = [new StripChange { Slot = slot, Type = slot == ManagedSlot.Weapon ? ChangeType.HideWeapon : ChangeType.TakeOff }] };

    /// <summary> Tidy the stage after loading. </summary>
    public void Normalize()
    {
        Changes = (Changes ?? []).Where(c => c != null).SelectMany(c => c.ConvertLegacyDyes()).ToList();
        foreach (var change in Changes)
            change.Normalize();
    }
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

/// <summary> One row of an emote threshold table: after someone does this emote on you Count times, one strip step happens. </summary>
[Serializable]
public class EmoteThreshold
{
    public const int MinCount     = 1;
    public const int MaxCount     = 100000;
    public const int DefaultCount = 5;

    /// <summary> Identifies the row, so its counter survives reordering. </summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary> Emote sheet row. 0 while no emote has been picked yet. </summary>
    public uint EmoteId { get; set; }

    public int Count { get; set; } = DefaultCount;
    public bool Enabled { get; set; } = true;

    /// <summary> Reaching Count puts the last piece that came off back on, instead of taking one off. </summary>
    public bool Redress { get; set; }

    /// <summary> The consent policy that decides whose emotes count for this row (0.4.0), when its section enforces consent. </summary>
    public Guid PolicyId { get; set; } = ConsentPolicy.DefaultId;

    public const int MaxPieces = 999;

    /// <summary> Strip or redress every piece when the count is reached, instead of <see cref="Pieces"/> (0.4.0). </summary>
    public bool Everything { get; set; }

    /// <summary> How many pieces come off (or go back on) when the count is reached (0.4.0; always 1 before). </summary>
    public int Pieces { get; set; } = 1;

    public EmoteThreshold Clone()
        => new()
        {
            EmoteId = EmoteId, Count = Count, Enabled = Enabled, Redress = Redress, PolicyId = PolicyId, Everything = Everything, Pieces = Pieces,
        };
}

/// <summary> What a title's countdown counts: emote turns, HP of damage or healing, or gil in a pot. </summary>
public enum TitleUnit
{
    Turns,
    Hp,
    Gil,
}

/// <summary> The temporary Honorific titles: the Titles tab's, or a template's own (0.3.0; before, each emote table had its own). </summary>
[Serializable]
public class TitleSet
{
    /// <summary> Shown when something takes you closer to the next piece coming off, or takes one off. </summary>
    public StripTitleStyle StripTitle { get; set; } = new();

    /// <summary> Shown when something takes you closer to the next piece going back on, or puts one back. </summary>
    public RedressTitleStyle RedressTitle { get; set; } = new();

    public TitleSet Clone()
        => new() { StripTitle = StripTitle.Clone(), RedressTitle = RedressTitle.Clone() };

    public void Normalize()
    {
        StripTitle   ??= new StripTitleStyle();
        RedressTitle ??= new RedressTitleStyle();
        StripTitle.Normalize();
        RedressTitle.Normalize();
    }
}

/// <summary>
/// The Titles tab's Permanent Titles (0.3.0): a title that stays while nothing temporary is showing, with one of your lifetime gil records.
/// Only one can show at a time.
/// </summary>
[Serializable]
public class PermanentTitleSettings
{
    /// <summary> The longest a record can become in a title: shortened numbers are at most 6 characters ("999.9B", "12.3T"). </summary>
    public const int LongestShortNumber = 6;

    /// <summary> A custom text with {#} can be this long ({#} included), so the title always fits Honorific's 32 with any record, shortened if need be. </summary>
    public const int MaxTextLength = TitleStyle.MaxTitleLength - LongestShortNumber + 3; // "{#}" is 3 characters

    /// <summary> 0.5.0: how long this custom text can be: <see cref="MaxTextLength"/> with {#} in it, Honorific's 32 without. </summary>
    public static int MaxLength(string? text)
        => TitleLimit.For(text, (TitleStyle.CountPlaceholder, LongestShortNumber));

    public static string DefaultText(Stripher.Core.RecordKind kind)
        => kind switch
        {
            Stripher.Core.RecordKind.EarnedStripping  => $"Gil Earned Stripping: {TitleStyle.CountPlaceholder}{TitleStyle.GilSign}",
            Stripher.Core.RecordKind.EarnedRedressing => $"Gil Earned Redressing: {TitleStyle.CountPlaceholder}{TitleStyle.GilSign}",
            Stripher.Core.RecordKind.PaidStripping    => $"Gil Spent to Strip: {TitleStyle.CountPlaceholder}{TitleStyle.GilSign}",
            Stripher.Core.RecordKind.PaidRedressing   => $"Gil Spent to Redress: {TitleStyle.CountPlaceholder}{TitleStyle.GilSign}",
            Stripher.Core.RecordKind.PiecesStripped       => $"Pieces Stripped: {TitleStyle.CountPlaceholder}",
            Stripher.Core.RecordKind.TimesFullyStripped   => $"Fully Stripped {TitleStyle.CountPlaceholder} Times",
            Stripher.Core.RecordKind.DeathsWhileStripping => $"Died Stripping {TitleStyle.CountPlaceholder} Times",
            _                                             => $"Emotes Received: {TitleStyle.CountPlaceholder}",
        };

    /// <summary> Custom texts of the records added in 0.4.0 (the gil ones keep their own saved names). </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public Dictionary<Stripher.Core.RecordKind, bool> UseCustomFor { get; set; } = new();

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public Dictionary<Stripher.Core.RecordKind, string> CustomFor { get; set; } = new();

    public TitlePosition Position { get; set; } = TitlePosition.Above;
    public System.Numerics.Vector3? Color { get; set; } = TitleStyle.DefaultTitleColor;
    public System.Numerics.Vector3? Glow { get; set; } = TitleStyle.DefaultTitleGlow;

    /// <summary> The record shown, or null for none. </summary>
    public Stripher.Core.RecordKind? Showing { get; set; }

    // How the first 0.3.0 test builds saved which one was ticked. Read once, never written.
    [JsonProperty("ShowStripping")]
    public bool LegacyShowStripping { set { if (value) Showing = Stripher.Core.RecordKind.EarnedStripping; } }

    [JsonProperty("ShowRedressing")]
    public bool LegacyShowRedressing { set { if (value) Showing ??= Stripher.Core.RecordKind.EarnedRedressing; } }

    // Each record's own custom text. Stripping and Redressing are the "earned" ones (their names from the first test builds).
    public bool UseCustomStripping { get; set; }
    public string? CustomStripping { get; set; } = DefaultText(Stripher.Core.RecordKind.EarnedStripping);
    public bool UseCustomRedressing { get; set; }
    public string? CustomRedressing { get; set; } = DefaultText(Stripher.Core.RecordKind.EarnedRedressing);
    public bool UseCustomPaidStripping { get; set; }
    public string? CustomPaidStripping { get; set; } = DefaultText(Stripher.Core.RecordKind.PaidStripping);
    public bool UseCustomPaidRedressing { get; set; }
    public string? CustomPaidRedressing { get; set; } = DefaultText(Stripher.Core.RecordKind.PaidRedressing);

    public (bool On, string? Text) Custom(Stripher.Core.RecordKind kind)
        => kind switch
        {
            Stripher.Core.RecordKind.EarnedStripping  => (UseCustomStripping, CustomStripping),
            Stripher.Core.RecordKind.EarnedRedressing => (UseCustomRedressing, CustomRedressing),
            Stripher.Core.RecordKind.PaidStripping    => (UseCustomPaidStripping, CustomPaidStripping),
            Stripher.Core.RecordKind.PaidRedressing   => (UseCustomPaidRedressing, CustomPaidRedressing),
            _ => (UseCustomFor.GetValueOrDefault(kind), CustomFor.TryGetValue(kind, out var t) ? t : DefaultText(kind)),
        };

    public void SetCustom(Stripher.Core.RecordKind kind, bool? on = null, string? text = null)
    {
        switch (kind)
        {
            case Stripher.Core.RecordKind.EarnedStripping:
                UseCustomStripping = on ?? UseCustomStripping;
                CustomStripping    = text ?? CustomStripping;
                break;
            case Stripher.Core.RecordKind.EarnedRedressing:
                UseCustomRedressing = on ?? UseCustomRedressing;
                CustomRedressing    = text ?? CustomRedressing;
                break;
            case Stripher.Core.RecordKind.PaidStripping:
                UseCustomPaidStripping = on ?? UseCustomPaidStripping;
                CustomPaidStripping    = text ?? CustomPaidStripping;
                break;
            case Stripher.Core.RecordKind.PaidRedressing:
                UseCustomPaidRedressing = on ?? UseCustomPaidRedressing;
                CustomPaidRedressing    = text ?? CustomPaidRedressing;
                break;
            default:
                if (on is { } o)
                    UseCustomFor[kind] = o;
                if (text != null)
                    CustomFor[kind] = text;
                break;
        }
    }

    /// <summary> The title for the record shown: commas while they fit, then without them, then short (1.2M). Null when none is ticked. </summary>
    public string? Text(Stripher.Core.GilRecord records)
        => Showing is { } kind ? Text(kind, records[kind]) : null;

    public string Text(Stripher.Core.RecordKind kind, long value)
    {
        var (on, custom) = Custom(kind);
        var template = on && custom?.Trim().Length > 0 ? custom : DefaultText(kind);
        var inv      = System.Globalization.CultureInfo.InvariantCulture;
        string? text = null;
        foreach (var n in new[] { value.ToString("N0", inv), value.ToString(inv), Short(value) })
        {
            text = template.Replace(TitleStyle.CountPlaceholder, n);
            if (text.Length <= TitleStyle.MaxTitleLength)
                return text;
        }

        // Only a text longer than MaxTextLength (not possible from the settings window) gets here.
        return text![..TitleStyle.MaxTitleLength];
    }

    /// <summary> 950, 12.3K, 4.5M, 1.2B, 3.4T: at most 6 characters for any record up to 999.9T. </summary>
    public static string Short(long v)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string Unit(double x, string unit)
        {
            // 999.96 would round to "1000"; stay at 999.9 so it never takes 7 characters.
            var shown = Math.Floor(x * 10) / 10;
            return shown.ToString("0.#", inv) + unit;
        }

        return v switch
        {
            >= 1_000_000_000_000_000 => "999.9T",
            >= 1_000_000_000_000     => Unit(v / 1e12, "T"),
            >= 1_000_000_000         => Unit(v / 1e9, "B"),
            >= 1_000_000             => Unit(v / 1e6, "M"),
            >= 1_000                 => Unit(v / 1e3, "K"),
            _                        => v.ToString(inv),
        };
    }

    public void Normalize()
    {
        UseCustomFor ??= new Dictionary<Stripher.Core.RecordKind, bool>();
        CustomFor    ??= new Dictionary<Stripher.Core.RecordKind, string>();
        // An earlier test build's default texts said "Paid": they become the new "Spent" defaults.
        if (CustomPaidStripping == $"Gil Paid to Strip: {TitleStyle.CountPlaceholder}{TitleStyle.GilSign}")
            CustomPaidStripping = DefaultText(Stripher.Core.RecordKind.PaidStripping);
        if (CustomPaidRedressing == $"Gil Paid to Redress: {TitleStyle.CountPlaceholder}{TitleStyle.GilSign}")
            CustomPaidRedressing = DefaultText(Stripher.Core.RecordKind.PaidRedressing);
        foreach (var kind in Enum.GetValues<Stripher.Core.RecordKind>())
        {
            var text = Custom(kind).Text ?? DefaultText(kind);
            SetCustom(kind, text: text.Length > TitleStyle.MaxTitleLength ? text[..TitleStyle.MaxTitleLength] : text);
        }

        if (Showing is { } s && !Enum.IsDefined(s))
            Showing = null;
    }
}

public enum TitlePosition
{
    Above,
    Below,
}

/// <summary>
/// How one temporary Honorific title looks and what it says: the "Strips in X Turns" title of strip emote rows, or the "Redresses in X
/// Turns" title of redress emote rows (see <see cref="StripTitleStyle"/> and <see cref="RedressTitleStyle"/>).
/// </summary>
[Serializable]
public abstract class TitleStyle
{
    /// <summary> Honorific refuses titles longer than this. </summary>
    public const int MaxTitleLength = 32;

    /// <summary> Stands for what's still needed in a custom countdown title: turns, HP or gil, as a number with commas. </summary>
    public const string CountPlaceholder = "{#}";

    /// <summary> The longest number {#} can become, for each kind of countdown. </summary>
    public static string LongestCount(TitleUnit unit)
        => unit switch
        {
            TitleUnit.Hp  => "99,999",
            TitleUnit.Gil => "999,999,999",
            _             => "100,000",
        };

    /// <summary> A custom countdown title can be this long, so it still fits once {#} becomes the longest number. </summary>
    public static int MaxCountTitleLength(TitleUnit unit)
        => MaxTitleLength - LongestCount(unit).Length + CountPlaceholder.Length;

    /// <summary> 0.5.0: how long this custom countdown can be: <see cref="MaxCountTitleLength"/> with {#} in it, Honorific's 32 without. </summary>
    public static int MaxCountTitleLength(TitleUnit unit, string? text)
        => TitleLimit.For(text, (CountPlaceholder, LongestCount(unit).Length));

    public const int DefaultTitleSeconds = 5;
    public const int MaxTitleSeconds     = 3600;

    /// <summary> #EC3576 and #7F193D. </summary>
    public static readonly System.Numerics.Vector3 DefaultTitleColor = new(0xEC / 255f, 0x35 / 255f, 0x76 / 255f);

    public static readonly System.Numerics.Vector3 DefaultTitleGlow = new(0x7F / 255f, 0x19 / 255f, 0x3D / 255f);

    /// <summary> "Strips" or "Redresses": the word the default countdown starts with ("Strips in 3 Turns"). </summary>
    [JsonIgnore]
    public abstract string Verb { get; }

    /// <summary> The default title when the step happens, such as "Stripped!". </summary>
    [JsonIgnore]
    public abstract string DefaultDoneTitle { get; }

    /// <summary> The game's gil sign (U+E049), as the market board shows after prices. </summary>
    public const string GilSign = "\uE049";

    /// <summary> The default damage (strip) or healing (redress) countdown. </summary>
    [JsonIgnore]
    protected abstract string DefaultHpTitle { get; }

    /// <summary> The default gil pot countdown. </summary>
    [JsonIgnore]
    protected abstract string DefaultGilTitle { get; }

    /// <summary> What the HP countdown counts: "Damage" for the strip title, "Healing" for the redress title. </summary>
    [JsonIgnore]
    public abstract string HpSource { get; }

    /// <summary> The default countdown text for emotes ("Strips in {#} Turns"), damage or healing ("... {#} HP") and gil ("... {#} Gil"). </summary>
    public string DefaultCountTitle(TitleUnit unit = TitleUnit.Turns)
        => unit switch
        {
            TitleUnit.Hp  => DefaultHpTitle,
            TitleUnit.Gil => DefaultGilTitle,
            _             => $"{Verb} in {CountPlaceholder} Turns",
        };

    /// <summary> The default countdown text before 0.2.1 ("Strip in {#} Turns"). </summary>
    [JsonIgnore]
    protected virtual string? OldDefaultCountTitle
        => null;

    protected TitleStyle()
    {
        CustomCountTitle = DefaultCountTitle();
        CustomHpTitle    = DefaultCountTitle(TitleUnit.Hp);
        CustomGilTitle   = DefaultCountTitle(TitleUnit.Gil);
        CustomDoneTitle  = DefaultDoneTitle;
    }

    public bool Show { get; set; }
    public TitlePosition Position { get; set; } = TitlePosition.Above;

    /// <summary> Null: no color, so the title uses the game's own (No Colors button). </summary>
    public System.Numerics.Vector3? Color { get; set; } = DefaultTitleColor;

    public System.Numerics.Vector3? Glow { get; set; } = DefaultTitleGlow;

    /// <summary> Off: the title shows for <see cref="DefaultTitleSeconds"/>. On: for <see cref="Seconds"/>. </summary>
    public bool CustomDuration { get; set; }
    public int Seconds { get; set; } = DefaultTitleSeconds;

    /// <summary> Which kinds of progress show the title (0.3.0): emotes, damage (strip) or healing (redress), and gil. </summary>
    public bool ShowForEmotes { get; set; } = true;
    public bool ShowForHp { get; set; } = true;
    public bool ShowForGil { get; set; } = true;

    /// <summary> The custom countdown for emotes (the only one before 0.3.0, so it keeps its saved name). </summary>
    public bool UseCustomCountTitle { get; set; }
    public string? CustomCountTitle { get; set; }

    /// <summary> The custom countdown for damage (strip title) or healing (redress title). </summary>
    public bool UseCustomHpTitle { get; set; }
    public string? CustomHpTitle { get; set; }

    /// <summary> The custom countdown for gil pots. </summary>
    public bool UseCustomGilTitle { get; set; }
    public string? CustomGilTitle { get; set; }

    public bool ShowsFor(TitleUnit unit)
        => Show && unit switch
        {
            TitleUnit.Hp  => ShowForHp,
            TitleUnit.Gil => ShowForGil,
            _             => ShowForEmotes,
        };
    public bool UseCustomDoneTitle { get; set; }
    public string? CustomDoneTitle { get; set; }

    /// <summary> How long the title stays after the last counted emote. </summary>
    [JsonIgnore]
    public int SecondsInUse
        => CustomDuration ? Seconds : DefaultTitleSeconds;

    /// <summary> The custom countdown text and whether it's ticked, for one kind of progress. </summary>
    public (bool On, string? Text) CustomCount(TitleUnit unit)
        => unit switch
        {
            TitleUnit.Hp  => (UseCustomHpTitle, CustomHpTitle),
            TitleUnit.Gil => (UseCustomGilTitle, CustomGilTitle),
            _             => (UseCustomCountTitle, CustomCountTitle),
        };

    /// <summary> The countdown title for this much left (in turns, HP or gil); 0 or less means the step just happened. </summary>
    public string Text(long left, TitleUnit unit = TitleUnit.Turns)
    {
        string text;
        var    n = left.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        if (left <= 0)
            text = UseCustomDoneTitle && CustomDoneTitle?.Trim().Length > 0 ? CustomDoneTitle : DefaultDoneTitle;
        else if (unit == TitleUnit.Turns && left == 1 && !(CustomCount(unit) is (true, { } c1) && c1.Trim().Length > 0))
            text = $"{Verb} in 1 Turn";
        else
        {
            var template = CustomCount(unit) is (true, { } custom) && custom.Trim().Length > 0 ? custom : DefaultCountTitle(unit);
            text = template.Replace(CountPlaceholder, n);
            // Too long for Honorific with commas: try without them before cutting the end off.
            if (text.Length > MaxTitleLength)
                text = template.Replace(CountPlaceholder, left.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return text.Length > MaxTitleLength ? text[..MaxTitleLength] : text;
    }

    protected void CopyTo(TitleStyle t)
    {
        t.Show                = Show;
        t.Position            = Position;
        t.Color               = Color;
        t.Glow                = Glow;
        t.CustomDuration      = CustomDuration;
        t.Seconds             = Seconds;
        t.ShowForEmotes       = ShowForEmotes;
        t.ShowForHp           = ShowForHp;
        t.ShowForGil          = ShowForGil;
        t.UseCustomCountTitle = UseCustomCountTitle;
        t.CustomCountTitle    = CustomCountTitle;
        t.UseCustomHpTitle    = UseCustomHpTitle;
        t.CustomHpTitle       = CustomHpTitle;
        t.UseCustomGilTitle   = UseCustomGilTitle;
        t.CustomGilTitle      = CustomGilTitle;
        t.UseCustomDoneTitle  = UseCustomDoneTitle;
        t.CustomDoneTitle     = CustomDoneTitle;
    }

    public void Normalize()
    {
        Seconds          =   Math.Clamp(Seconds, 1, MaxTitleSeconds);
        CustomCountTitle ??= DefaultCountTitle();
        CustomHpTitle    ??= DefaultCountTitle(TitleUnit.Hp);
        CustomGilTitle   ??= DefaultCountTitle(TitleUnit.Gil);
        CustomDoneTitle  ??= DefaultDoneTitle;
        // Earlier 0.3.0 test builds saved their default HP and gil texts in the text boxes: they become the new defaults.
        if (CustomHpTitle == $"{Verb} in {CountPlaceholder} HP")
            CustomHpTitle = DefaultCountTitle(TitleUnit.Hp);
        if (CustomGilTitle == $"{Verb} in {CountPlaceholder} Gil")
            CustomGilTitle = DefaultCountTitle(TitleUnit.Gil);
        // 0.2.0 saved its default countdown text, "Strip in {#} Turns", in the text box: it becomes the new default.
        if (CustomCountTitle == OldDefaultCountTitle)
            CustomCountTitle = DefaultCountTitle();
        // 0.5.0: a text without {#} can use all of Honorific's 32 characters.
        if (CustomCountTitle.Length > MaxTitleLength)
            CustomCountTitle = CustomCountTitle[..MaxTitleLength];
        if (CustomHpTitle.Length > MaxTitleLength)
            CustomHpTitle = CustomHpTitle[..MaxTitleLength];
        if (CustomGilTitle.Length > MaxTitleLength)
            CustomGilTitle = CustomGilTitle[..MaxTitleLength];
        if (CustomDoneTitle.Length > MaxTitleLength)
            CustomDoneTitle = CustomDoneTitle[..MaxTitleLength];
    }
}

/// <summary> "Strips in X Turns", then "Stripped!". </summary>
[Serializable]
public sealed class StripTitleStyle : TitleStyle
{
    [JsonIgnore]
    public override string Verb
        => "Strips";

    [JsonIgnore]
    public override string DefaultDoneTitle
        => "Stripped!";

    [JsonIgnore]
    public override string HpSource
        => "Damage";

    [JsonIgnore]
    protected override string DefaultHpTitle
        => $"Strips after {CountPlaceholder} HP Lost";

    [JsonIgnore]
    protected override string DefaultGilTitle
        => $"Pay {CountPlaceholder}{GilSign} to Strip";

    [JsonIgnore]
    protected override string OldDefaultCountTitle
        => "Strip in {#} Turns";

    public StripTitleStyle Clone()
    {
        var t = new StripTitleStyle();
        CopyTo(t);
        return t;
    }
}

/// <summary> "Redresses in X Turns", then "Redressed!" (0.2.1). </summary>
[Serializable]
public sealed class RedressTitleStyle : TitleStyle
{
    [JsonIgnore]
    public override string Verb
        => "Redresses";

    [JsonIgnore]
    public override string DefaultDoneTitle
        => "Redressed!";

    [JsonIgnore]
    public override string HpSource
        => "Healing";

    [JsonIgnore]
    protected override string DefaultHpTitle
        => $"Redresses after {CountPlaceholder} HP Gained";

    [JsonIgnore]
    protected override string DefaultGilTitle
        => $"Pays You {CountPlaceholder}{GilSign} to Redress";

    public RedressTitleStyle Clone()
    {
        var t = new RedressTitleStyle();
        CopyTo(t);
        return t;
    }
}

/// <summary> An emote threshold table with its options: the Triggers tab's, or a template's own. </summary>
[Serializable]
public class EmoteThresholdSet
{
    /// <summary> Only offer emotes meant to be done to another player in the emote dropdowns. </summary>
    public bool PlayerToPlayerOnly { get; set; } = true;

    /// <summary>
    /// The titles this table had before 0.3.0, when titles belonged to emote tables. Read once, then moved to the Titles tab (the
    /// Triggers tab's table) or to the template (a template's own table) by <see cref="Configuration.Normalize"/>. Never written.
    /// </summary>
    [JsonIgnore]
    public TitleSet? LegacyTitles { get; set; }

    private TitleSet Legacy
        => LegacyTitles ??= new TitleSet();

    [JsonProperty("StripTitle")]
    public StripTitleStyle LegacyStripTitle { set => Legacy.StripTitle = value; }

    [JsonProperty("RedressTitle")]
    public RedressTitleStyle LegacyRedressTitle { set => Legacy.RedressTitle = value; }

    // The strip title's settings as 0.2.0 saved them, flat on the table.
    [JsonProperty("ShowTitle")]
    public bool LegacyShowTitle { set => Legacy.StripTitle.Show = value; }

    [JsonProperty("TitlePosition")]
    public TitlePosition LegacyTitlePosition { set => Legacy.StripTitle.Position = value; }

    [JsonProperty("TitleColor")]
    public System.Numerics.Vector3? LegacyTitleColor { set => Legacy.StripTitle.Color = value; }

    [JsonProperty("TitleGlow")]
    public System.Numerics.Vector3? LegacyTitleGlow { set => Legacy.StripTitle.Glow = value; }

    [JsonProperty("CustomTitleDuration")]
    public bool LegacyCustomTitleDuration { set => Legacy.StripTitle.CustomDuration = value; }

    [JsonProperty("TitleSeconds")]
    public int LegacyTitleSeconds { set => Legacy.StripTitle.Seconds = value; }

    [JsonProperty("UseCustomCountTitle")]
    public bool LegacyUseCustomCountTitle { set => Legacy.StripTitle.UseCustomCountTitle = value; }

    [JsonProperty("CustomCountTitle")]
    public string? LegacyCustomCountTitle { set => Legacy.StripTitle.CustomCountTitle = value; }

    [JsonProperty("UseCustomStrippedTitle")]
    public bool LegacyUseCustomStrippedTitle { set => Legacy.StripTitle.UseCustomDoneTitle = value; }

    [JsonProperty("CustomStrippedTitle")]
    public string? LegacyCustomStrippedTitle { set => Legacy.StripTitle.CustomDoneTitle = value; }

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<EmoteThreshold> Entries { get; set; } = [];

    /// <summary> Consent policies for this table (0.4.0). </summary>
    public ConsentSettings Consent { get; set; } = new();

    public EmoteThresholdSet Clone()
        => new()
        {
            PlayerToPlayerOnly = PlayerToPlayerOnly,
            Entries            = Entries.Select(e => e.Clone()).ToList(),
            Consent            = Consent.Clone(),
        };

    /// <summary> Copy another table's rows in: emotes this table already has take the other row's count and on/off, new ones go at the end. </summary>
    public void ImportFrom(EmoteThresholdSet other)
    {
        foreach (var e in other.Entries.Where(e => e.EmoteId != 0))
        {
            if (Entries.FirstOrDefault(x => x.EmoteId == e.EmoteId) is { } mine)
            {
                mine.Count   = e.Count;
                mine.Enabled = e.Enabled;
                mine.Redress    = e.Redress;
                mine.PolicyId   = e.PolicyId;
                mine.Everything = e.Everything;
                mine.Pieces     = e.Pieces;
            }
            else
            {
                Entries.Add(e.Clone());
            }
        }
    }

    public void Normalize()
    {
        Entries      ??= [];
        Consent      ??= new ConsentSettings();
        var ids    = new HashSet<Guid>();
        var emotes = new HashSet<uint>();
        // An emote may only be in the table once; rows without an emote yet are kept.
        Entries = Entries.Where(e => e != null && (e.EmoteId == 0 || emotes.Add(e.EmoteId))).ToList();
        foreach (var e in Entries)
        {
            if (e.Id == Guid.Empty || !ids.Add(e.Id))
            {
                e.Id = Guid.NewGuid();
                ids.Add(e.Id);
            }

            e.Count  = Math.Clamp(e.Count, EmoteThreshold.MinCount, EmoteThreshold.MaxCount);
            e.Pieces = Math.Clamp(e.Pieces, 1, EmoteThreshold.MaxPieces);
        }
    }
}

/// <summary> Whether a gil entry is about gil you received in a trade or gil you paid. </summary>
/// <summary> The unit of the "Redress after being out of combat for" time. </summary>
public enum TimeUnit
{
    Seconds,
    Minutes,
    Hours,
    Days,
}

public enum GilDirection
{
    Receive,
    Pay,
}

/// <summary> Which trade amounts a gil entry matches. </summary>
public enum GilComparison
{
    AnyAmount,
    AtMost,
    Exactly,
    AtLeast,
}

/// <summary> What a matching gil entry does. </summary>
public enum GilAction
{
    Strip,
    Redress,
    AddToStripPots,
    AddToRedressPots,
}

/// <summary> One row of a gil threshold table, read as: when I (receive / pay) (amount), (strip / redress / add to pots) (pieces). </summary>
[Serializable]
public class GilThreshold
{
    /// <summary> The game lets one trade carry at most 1,000,000 gil. </summary>
    public const int MaxAmount     = 1_000_000;
    public const int AmountStep    = 1_000;
    public const int DefaultAmount = 10_000;
    public const int MaxPieces     = 999;

    /// <summary> Identifies the row, so it keeps its place in the UI across reordering. </summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    public bool Enabled { get; set; } = true;
    public GilDirection Direction { get; set; } = GilDirection.Receive;
    public GilComparison Comparison { get; set; } = GilComparison.AnyAmount;
    public int Amount { get; set; } = DefaultAmount;
    public GilAction Action { get; set; } = GilAction.Strip;

    /// <summary> Strip or redress every piece, instead of <see cref="Pieces"/>. </summary>
    public bool Everything { get; set; }

    public int Pieces { get; set; } = 1;

    /// <summary> The consent policy that decides whose trades count for this row (0.4.0), when its section enforces consent. </summary>
    public Guid PolicyId { get; set; } = ConsentPolicy.DefaultId;

    public bool AddsToPots
        => Action is GilAction.AddToStripPots or GilAction.AddToRedressPots;

    /// <summary> The trade amounts (in gil, more than 0) this row matches, as an inclusive range. </summary>
    public (long Low, long High) Range
        => Comparison switch
        {
            GilComparison.AtMost  => (1, Amount),
            GilComparison.Exactly => (Amount, Amount),
            GilComparison.AtLeast => (Math.Max(1, Amount), MaxAmount),
            _                     => (1, MaxAmount),
        };

    public bool Matches(GilDirection direction, long amount)
        => Enabled && Direction == direction && amount > 0 && Comparison switch
        {
            GilComparison.AtMost  => amount <= Amount,
            GilComparison.Exactly => amount == Amount,
            GilComparison.AtLeast => amount >= Amount,
            _                     => true,
        };

    public GilThreshold Clone()
        => new()
        {
            Enabled    = Enabled,
            Direction  = Direction,
            Comparison = Comparison,
            Amount     = Amount,
            Action     = Action,
            Everything = Everything,
            Pieces     = Pieces,
            PolicyId   = PolicyId,
        };
}

/// <summary> One cumulative gil pot: once <see cref="Filled"/> reaches <see cref="Amount"/>, it strips or redresses and starts over. </summary>
[Serializable]
public class GilPot
{
    public const long MaxAmount = 999_999_999;

    public bool Enabled { get; set; }
    public long Amount { get; set; }

    /// <summary> Gil in the pot so far. Saved, so it survives restarts. Not part of share codes or duplicates. </summary>
    [Stripher.Core.NotShared]
    public long Filled { get; set; }

    public GilPot Clone(bool withFill)
        => new() { Enabled = Enabled, Amount = Amount, Filled = withFill ? Filled : 0 };

    public void Normalize(long defaultAmount)
    {
        if (Amount <= 0)
            Amount = defaultAmount;
        Amount = Math.Clamp(Amount, 1, MaxAmount);
        Filled = Math.Clamp(Filled, 0, Amount - 1);
    }
}

/// <summary> A gil threshold table with its pots: the Triggers tab's, or a template's own. </summary>
[Serializable]
public class GilThresholdSet
{
    public const long DefaultSinglePot = 100_000;
    public const long DefaultFullPot   = 1_000_000;

    public GilPot StripSingle { get; set; } = new() { Amount = DefaultSinglePot };
    public GilPot StripFull { get; set; } = new() { Amount = DefaultFullPot };
    public GilPot RedressSingle { get; set; } = new() { Amount = DefaultSinglePot };
    public GilPot RedressFull { get; set; } = new() { Amount = DefaultFullPot };

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<GilThreshold> Entries { get; set; } = [];

    /// <summary> Consent policies for this table (0.4.0). </summary>
    public ConsentSettings Consent { get; set; } = new();

    public IEnumerable<GilPot> Pots
        => [StripSingle, StripFull, RedressSingle, RedressFull];

    /// <summary> A copy with the same rows and pot settings. The pots start empty. </summary>
    public GilThresholdSet Clone()
        => new()
        {
            Consent       = Consent.Clone(),
            StripSingle   = StripSingle.Clone(false),
            StripFull     = StripFull.Clone(false),
            RedressSingle = RedressSingle.Clone(false),
            RedressFull   = RedressFull.Clone(false),
            Entries       = Entries.Select(e => e.Clone()).ToList(),
        };

    /// <summary> Copy another table in: its pot settings replace these (the gil already in these pots stays), its rows go at the end. </summary>
    public void ImportFrom(GilThresholdSet other)
    {
        foreach (var (mine, theirs) in Pots.Zip(other.Pots))
        {
            mine.Enabled = theirs.Enabled;
            mine.Amount  = theirs.Amount;
            mine.Filled  = Math.Min(mine.Filled, Math.Max(0, mine.Amount - 1));
        }

        Entries.AddRange(other.Entries.Select(e => e.Clone()));
    }

    public void EmptyPots()
    {
        foreach (var p in Pots)
            p.Filled = 0;
    }

    public void Normalize()
    {
        Entries       ??= [];
        Consent       ??= new ConsentSettings();
        StripSingle   ??= new GilPot();
        StripFull     ??= new GilPot();
        RedressSingle ??= new GilPot();
        RedressFull   ??= new GilPot();
        StripSingle.Normalize(DefaultSinglePot);
        StripFull.Normalize(DefaultFullPot);
        RedressSingle.Normalize(DefaultSinglePot);
        RedressFull.Normalize(DefaultFullPot);
        var ids = new HashSet<Guid>();
        Entries = Entries.Where(e => e != null).ToList();
        foreach (var e in Entries)
        {
            if (e.Id == Guid.Empty || !ids.Add(e.Id))
            {
                e.Id = Guid.NewGuid();
                ids.Add(e.Id);
            }

            if (!Enum.IsDefined(e.Direction))
                e.Direction = GilDirection.Receive;
            if (!Enum.IsDefined(e.Comparison))
                e.Comparison = GilComparison.AnyAmount;
            if (!Enum.IsDefined(e.Action))
                e.Action = GilAction.Strip;
            e.Amount = Math.Clamp(e.Amount, 0, GilThreshold.MaxAmount);
            e.Pieces = Math.Clamp(e.Pieces, 0, GilThreshold.MaxPieces);
        }
    }

    /// <summary>
    /// Another enabled row of this table that works against this one somewhere: the same direction, overlapping amounts, and the
    /// opposite effect (strip against redress, or strip pots against redress pots). Gives the other row's number (from 1) and the
    /// amounts where both apply, or null.
    /// </summary>
    public IEnumerable<(int Other, long Low, long High, bool Cancels)> Conflicts(GilThreshold row)
    {
        if (!row.Enabled)
            yield break;

        var (lo, hi) = row.Range;
        for (var i = 0; i < Entries.Count; ++i)
        {
            var o = Entries[i];
            if (o == row || !o.Enabled || o.Direction != row.Direction || !Opposes(row.Action, o.Action))
                continue;

            var (olo, ohi) = o.Range;
            var low  = Math.Max(lo, olo);
            var high = Math.Min(hi, ohi);
            if (low > high)
                continue;

            // The same amounts and the same size: the two always cancel out, so the trade does nothing.
            var cancels = (lo, hi) == (olo, ohi) && !row.AddsToPots && row.Everything == o.Everything && (row.Everything || row.Pieces == o.Pieces);
            yield return (i + 1, low, high, cancels);
        }
    }

    private static bool Opposes(GilAction a, GilAction b)
        => (a, b) is (GilAction.Strip, GilAction.Redress) or (GilAction.Redress, GilAction.Strip)
            or (GilAction.AddToStripPots, GilAction.AddToRedressPots) or (GilAction.AddToRedressPots, GilAction.AddToStripPots);
}

/// <summary> Damage threshold settings, either the Triggers tab's or a template's own. </summary>
public readonly record struct ThresholdSettings(
    ThresholdMode Mode, float Percent, int StaticHp, bool Jitter, float JitterPercent, int JitterStaticHp);

/// <summary>
/// A named, saved strip order: everything on the Strip Order tab. One template is in use at a time; it can be chosen by hand or
/// switched to automatically when a linked Glamourer automation set becomes your character's enabled set.
/// </summary>
[Serializable]
public class StripTemplate : Stripher.Core.IFoldered
{
    [Stripher.Core.NotShared]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New template";

    /// <summary>
    /// The Strip Order (0.6.0): its stages, run top to bottom, one per trigger. A new template starts empty. Replace, not append:
    /// Dalamud's Newtonsoft settings would otherwise add the saved stages after any default ones.
    /// </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<StripStage> StripOrder { get; set; } = [];

    /// <summary> Shuffle the stages at the start of each session. Pinned stages stay put; stages on the same slot keep their order. </summary>
    public bool RandomizeOrder { get; set; }

    /// <summary> The body mod (Penumbra mod directory) that new Body (Mod) changes start with (0.6.0: one per template). </summary>
    public string DefaultBodyMod { get; set; } = string.Empty;

    // ---- Before 0.6.0: the slot list, links and sequencing. Read once to build the Strip Order (Core/LegacyStripOrder.cs), never written.
    private List<SlotConfig>? _legacySlots;
    private bool? _legacyHideWeapon;
    private bool? _legacyUseDefaultSequencing;
    private SequencingMode? _legacySequencing;

    [JsonProperty("Slots", ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<SlotConfig> LegacySlots { set => _legacySlots = value; }

    [JsonProperty("HideWeaponAtEnd")]
    public bool LegacyHideWeaponAtEnd { set => _legacyHideWeapon = value; }

    [JsonProperty("UseDefaultSequencing")]
    public bool LegacyUseDefaultSequencing { set => _legacyUseDefaultSequencing = value; }

    [JsonProperty("Sequencing")]
    public SequencingMode LegacySequencing { set => _legacySequencing = value; }

    /// <summary> The Settings tab's sequencing from before 0.6.0, for converting templates that used it. Set by Configuration.Normalize. </summary>
    internal static SequencingMode LegacyDefaultSequencing { get; set; } = SequencingMode.Interleaved;

    /// <summary> Whether this template was converted from a slot list when it was loaded (for the one-time notice). </summary>
    [JsonIgnore]
    public bool WasConverted { get; private set; }

    /// <summary> Build the Strip Order from a slot list from before 0.6.0 (also used for the very old settings before templates). </summary>
    internal void ConvertLegacy(List<SlotConfig> slots, bool hideWeaponAtEnd, SequencingMode sequencing)
    {
        StripOrder   = Stripher.Core.LegacyStripOrder.Convert(slots, hideWeaponAtEnd, sequencing);
        WasConverted = true;
        var bodyMod = slots.FirstOrDefault(sl => sl.Slot == ManagedSlot.BodyMod && !string.IsNullOrEmpty(sl.DefaultMod));
        if (DefaultBodyMod.Length == 0 && bodyMod != null)
            DefaultBodyMod = bodyMod.DefaultMod;
    }

    /// <summary>
    /// Glamourer automation designs. When one of them is the top enabled design of your enabled set, this template is used. Tied to
    /// your own Glamourer designs, so not part of share codes or duplicates.
    /// </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    [Stripher.Core.NotShared]
    public List<AutomationLink> AutomationLinks { get; set; } = [];

    /// <summary>
    /// The folder this template sits in, in the template list (0.4.0). Empty: none. A folder's templates are always next to each other
    /// in <see cref="Configuration.Templates"/>, so the list order (which decides between templates linked to the same automation set)
    /// is exactly what you see. Your own organization, so not part of share codes.
    /// </summary>
    [Stripher.Core.NotShared]
    public string Folder { get; set; } = string.Empty;

    /// <summary> Draw a separator line under this template in the list (0.4.0). Only for looks. </summary>
    [Stripher.Core.NotShared]
    public bool SeparatorAfter { get; set; }

    // Per-template settings. "Use default" (true) means the Triggers / Modes / Settings tab setting is used.
    public bool UseDefaultThreshold { get; set; } = true;
    public ThresholdMode ThresholdMode { get; set; } = ThresholdMode.PercentOfMaxHp;
    public float ThresholdPercent { get; set; } = 25f;
    public int ThresholdStaticHp { get; set; } = 20000;
    public bool JitterEnabled { get; set; }
    public float JitterPercent { get; set; } = 5f;
    public int JitterStaticHp { get; set; } = 2000;

    /// <summary> Consent for damage based stripping, used with the template's own damage threshold (0.4.0). </summary>
    public ConsentSettings DamageConsent { get; set; } = new();

    /// <summary> Multiply this template's threshold by the content type's multiplier (Content Types tab). </summary>
    public bool UseContentMultiplier { get; set; } = true;

    /// <summary> Multiply this template's threshold by the role's multiplier (Roles tab). </summary>
    public bool UseRoleMultiplier { get; set; } = true; // the job multiplier since 0.3.0; the saved name stays

    public bool UseDefaultStripTarget { get; set; } = true;
    public StripTarget StripTarget { get; set; } = StripTarget.Nothing;

    /// <summary> Use the Triggers tab's emote table. Off: this template's own table replaces it. </summary>
    public bool UseDefaultEmoteThresholds { get; set; } = true;

    public EmoteThresholdSet EmoteThresholds { get; set; } = new();

    /// <summary> Use the Triggers tab's gil table and pots. Off: this template's own replace them. </summary>
    public bool UseDefaultGilThresholds { get; set; } = true;

    public GilThresholdSet GilThresholds { get; set; } = new();

    /// <summary> Use the Triggers tab's Performance Mode settings. Off: this template's own replace them (0.4.0). </summary>
    public bool UseDefaultPerformance { get; set; } = true;

    public PerformanceSettings Performance { get; set; } = new();

    /// <summary> Use the Modes tab's Gambling Mode settings. Off: this template's own replace them (0.4.0). </summary>
    public bool UseDefaultGambling { get; set; } = true;

    public GamblingSettings Gambling { get; set; } = new();

    /// <summary> Use the Reactions tab's reactions. Off: this template's own replace them (0.4.0). </summary>
    public bool UseDefaultReactions { get; set; } = true;

    public ReactionSet Reactions { get; set; } = new();

    /// <summary> Use the Titles tab's titles. Off: this template's own replace them. </summary>
    public bool UseDefaultTitles { get; set; } = true;

    public TitleSet Titles { get; set; } = new();

    /// <summary> Put this template's own damage threshold values back to their defaults. "Use default" is left as it is. </summary>
    public void ResetDamageThreshold()
    {
        var d = new StripTemplate();
        ThresholdMode     = d.ThresholdMode;
        ThresholdPercent  = d.ThresholdPercent;
        ThresholdStaticHp = d.ThresholdStaticHp;
        JitterEnabled     = d.JitterEnabled;
        JitterPercent     = d.JitterPercent;
        JitterStaticHp    = d.JitterStaticHp;
    }

    /// <summary>
    /// A copy of this template with every shared setting (see Core/TemplateShare.cs), so settings added later are copied too. It has
    /// no automation links, and its pots start empty.
    /// </summary>
    public StripTemplate Duplicate(string name)
    {
        var copy = Stripher.Core.TemplateShare.Copy(this);
        copy.Name = name;
        return copy;
    }

    /// <summary> Fill the Strip Order with one Take Off stage per gear slot, then Hide Weapon (Fill with Basic Strip). </summary>
    public static List<StripStage> BasicStrip()
        => ManagedSlotExtensions.DefaultOrder.Select(StripStage.TakeOff).Append(StripStage.TakeOff(ManagedSlot.Weapon)).ToList();

    /// <summary> Gear slots no stage touches, which are never taken off or changed (shown as Untouched). </summary>
    public IEnumerable<ManagedSlot> UntouchedSlots()
    {
        var used = StripOrder.SelectMany(st => st.Slots()).ToHashSet();
        return ManagedSlotExtensions.DefaultOrder.Where(sl => !used.Contains(sl));
    }

    /// <summary> Tidy the template after loading (config files from older versions or hand edits). </summary>
    public void Normalize()
    {
        if (_legacySlots != null)
        {
            var sequencing = _legacyUseDefaultSequencing ?? true ? LegacyDefaultSequencing : _legacySequencing ?? SequencingMode.Interleaved;
            ConvertLegacy(_legacySlots, _legacyHideWeapon ?? true, sequencing);
        }

        _legacySlots                = null;
        _legacyHideWeapon           = null;
        _legacyUseDefaultSequencing = null;
        _legacySequencing           = null;

        StripOrder = (StripOrder ?? []).Where(st => st != null).ToList();
        foreach (var stage in StripOrder)
            stage.Normalize();

        // A stage with no changes does nothing: it goes.
        StripOrder.RemoveAll(st => st.Changes.Count == 0);
        DefaultBodyMod ??= string.Empty;
        AutomationLinks = AutomationLinks.Where(l => l.Set.Length > 0 && l.Design.Length > 0)
            .DistinctBy(l => (l.Set, l.Design)).ToList();

        if (string.IsNullOrWhiteSpace(Name))
            Name = "Unnamed template";
        DamageConsent ??= new ConsentSettings();
        Performance   ??= new PerformanceSettings();
        Performance.Normalize();
        Gambling      ??= new GamblingSettings();
        Gambling.Normalize();
        Reactions     ??= new ReactionSet();
        Reactions.Normalize();
        EmoteThresholds ??= new EmoteThresholdSet();
        EmoteThresholds.Normalize();
        GilThresholds ??= new GilThresholdSet();
        GilThresholds.Normalize();

        // Before 0.3.0 a template's titles came with its own emote table: they move to the template, and it uses them only if it used
        // its own emote table.
        if (EmoteThresholds.LegacyTitles is { } legacy)
        {
            Titles           = legacy;
            UseDefaultTitles = UseDefaultEmoteThresholds;
            EmoteThresholds.LegacyTitles = null;
        }

        Titles ??= new TitleSet();
        Titles.Normalize();
    }
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 3;

    /// <summary> The last version whose "What's New" window was closed (see Windows/ChangelogWindow.cs). </summary>
    public string LastSeenChangelog { get; set; } = string.Empty;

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
    /// <summary> The out of combat time, counted in <see cref="RedressOutOfCombatUnit"/> (the name is kept for old configs). </summary>
    public int RedressOutOfCombatSeconds { get; set; } = 30;
    public TimeUnit RedressOutOfCombatUnit { get; set; } = TimeUnit.Seconds;

    [JsonIgnore]
    public double RedressOutOfCombatDelay
        => RedressOutOfCombatSeconds * RedressOutOfCombatUnit switch
        {
            TimeUnit.Minutes => 60.0,
            TimeUnit.Hours   => 3600.0,
            TimeUnit.Days    => 86400.0,
            _                => 1.0,
        };

    public bool RedressOnDeath { get; set; }

    /// <summary> Redress when you come back to life somewhere else: return to the starting point, PvP respawn. </summary>
    public bool RedressOnRespawn { get; set; }

    /// <summary> Redress when someone raises you where you fell. </summary>
    public bool RedressOnRevive { get; set; }

    /// <summary> Healing in combat takes damage back off and, past the piece in progress, puts pieces back on one at a time. </summary>
    public bool RedressOnHeal { get; set; }

    /// <summary> With <see cref="RedressOnHeal"/>: healing only takes damage off the piece in progress and never puts a piece back. </summary>
    public bool HealOnlySlowsStripping { get; set; }

    /// <summary> With <see cref="RedressOnHeal"/>: once fully stripped in a session, healing does nothing until you redress. </summary>
    public bool HealNoRedressAfterFullStrip { get; set; }

    /// <summary> Multiply the healing that counts by <see cref="HealMultiplier"/> (0.3.0). </summary>
    public bool UseHealMultiplier { get; set; }

    public float HealMultiplier { get; set; } = 1f;

    public float HealMultiplierInUse
        => Math.Clamp(HealMultiplier, MinMultiplier, MaxMultiplier);

    /// <summary> Stripping options: dying takes every piece off that's left (0.3.0). </summary>
    public bool StripOnDeath { get; set; }

    /// <summary> With <see cref="RedressOnHeal"/>: healing out of combat counts too (natural regen included). </summary>
    public bool HealOutOfCombat { get; set; }

    /// <summary> With <see cref="RedressOnHeal"/>: only healing from others counts, not your own heals or natural HP regeneration. </summary>
    public bool HealExcludeSelf { get; set; }

    // Strip templates
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<StripTemplate> Templates { get; set; } = [];

    /// <summary> 0.6.0: templates were converted from slot lists, so the Strip Templates tab shows a one-time notice (until its × is clicked). </summary>
    public bool StripOrderConverted { get; set; }

    public Guid ActiveTemplateId { get; set; }

    /// <summary> 0.4.0: the template list's folders (empty ones too) and their order. See <see cref="Stripher.Core.FolderTree{T}"/>. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> TemplateLayout { get; set; } = [];

    /// <summary> 0.4.0: the consent policy list's folders and their order. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> PolicyLayout { get; set; } = [];

    /// <summary> Fits the template list and its folder layout together (the list is kept in the tree's order). </summary>
    public void NormalizeFolders()
    {
        TemplateLayout ??= [];
        Stripher.Core.FolderOps.Sync(Templates, TemplateLayout);
    }

    /// <summary> The Default strip template (0.4.0): it can be renamed and edited, but never deleted. </summary>
    public Guid DefaultTemplateId { get; set; }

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
    /// <summary> Before 0.6.0: the default sequencing, which only converting old templates still needs. Read, never written. </summary>
    [JsonProperty("Sequencing")]
    public SequencingMode LegacySequencing { set => StripTemplate.LegacyDefaultSequencing = value; }
    public bool OutfitChangeDetection { get; set; } = true;
    public int OutfitChangeSensitivity { get; set; } = 1;

    /// <summary> If something else (an automation, a job change, a zone change) puts stripped clothes back on mid-session, strip them again. </summary>
    public bool KeepStripped { get; set; } = true;

    public StripTarget StripTarget { get; set; } = StripTarget.Nothing;

    /// <summary> Minimum milliseconds between two appearance writes, so sync plugins are not spammed. </summary>
    public int StepDebounceMs { get; set; } = 400;

    public bool ChatFeedback { get; set; } = true;

    // Interface: the quick stats window and the server info bar entries (0.2.1).
    public bool ShowQuickWindow { get; set; }
    /// <summary> Position can be locked with Dalamud's own "Pin window" (title bar menu). </summary>
    public bool LockQuickWindowSize { get; set; }
    public bool QuickWindowFrame { get; set; } = true;
    /// <summary> Master switch for the server info bar entry. On by default (0.4.0; off before); the stats under it keep their own ticks. </summary>
    public bool DtrEnabled { get; set; } = true;

    /// <summary> Show the damage per piece in the server info bar only while you're in combat (0.4.0). </summary>
    public bool DtrPieceCombatOnly { get; set; } = true;

    public bool DtrStatus { get; set; } = true;
    public bool DtrTemplate { get; set; } = true;
    public bool DtrDamagePerPiece { get; set; } = true;
    public bool DtrStage { get; set; } = true;
    public bool DtrDamage { get; set; } = true;

    // Server info bar icons: "b:" + a BitmapFontIcon name or "c:" + a SeIconChar name (Windows/DtrIcons.cs).
    public string DtrIconArmed { get; set; } = DefaultDtrIcons.Armed;
    public string DtrIconStripping { get; set; } = DefaultDtrIcons.Stripping;
    public string DtrIconOff { get; set; } = DefaultDtrIcons.Off;
    public string DtrIconPerforming { get; set; } = DefaultDtrIcons.Performing;
    public string DtrIconGambling { get; set; } = DefaultDtrIcons.Gambling;
    public string DtrIconPreviewing { get; set; } = DefaultDtrIcons.Previewing;
    public string DtrIconTemplate { get; set; } = DefaultDtrIcons.Template;
    public string DtrIconPiece { get; set; } = DefaultDtrIcons.Piece;
    public string DtrIconStage { get; set; } = DefaultDtrIcons.Stage;
    public string DtrIconDamage { get; set; } = DefaultDtrIcons.Damage;

    /// <summary> Order of the stats in the server info bar: first is leftmost. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> DtrOrder { get; set; } = [.. StatKeys.DefaultDtrOrder];

    /// <summary> Order of the parts of the quick stats window, buttons included: first is top left. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> QuickOrder { get; set; } = [.. StatKeys.DefaultQuickOrder];

    /// <summary> Parts of the quick stats window that are turned off (all are on by default). </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> QuickOff { get; set; } = [];

    public bool QuickShows(string key)
        => !QuickOff.Contains(key);

    public bool DtrShows(string key)
        => key switch
        {
            StatKeys.Status   => DtrStatus,
            StatKeys.Template => DtrTemplate,
            StatKeys.Piece    => DtrDamagePerPiece,
            StatKeys.Stage    => DtrStage,
            StatKeys.Damage   => DtrDamage,
            _                 => false,
        };

    public void SetDtrShows(string key, bool on)
    {
        switch (key)
        {
            case StatKeys.Status:   DtrStatus         = on; break;
            case StatKeys.Template: DtrTemplate       = on; break;
            case StatKeys.Piece:    DtrDamagePerPiece = on; break;
            case StatKeys.Stage:    DtrStage          = on; break;
            case StatKeys.Damage:   DtrDamage         = on; break;
        }
    }

    /// <summary> Every key exactly once, in the saved order; unknown keys dropped, missing ones added where the default has them. </summary>
    private static List<string> NormalizeOrder(List<string>? order, string[] all)
    {
        var ret = (order ?? []).Where(all.Contains).Distinct().ToList();
        foreach (var k in all.Where(k => !ret.Contains(k)))
            ret.Insert(Math.Min(ret.Count, Array.IndexOf(all, k)), k);
        return ret;
    }

    public static class DefaultDtrIcons
    {
        public const string Armed     = "b:BlueStar";
        public const string Stripping = "b:RedStar";
        public const string Off       = "b:Warning";
        public const string Performing = "b:ElementFire";
        public const string Gambling   = "b:Dice";
        public const string Previewing = "b:CameraMode";
        public const string Template  = "b:ElementWater";
        public const string Piece     = "b:DamagePhysical";
        public const string Stage     = "c:Clock";
        public const string Damage    = "b:SwordUnsheathed";
    }

    /// <summary> Go into panic mode as soon as a player synced through Lightless, PlayerSync or Snowcloak appears near you. </summary>
    public bool PanicOnSyncedPlayer { get; set; }

    /// <summary> The Triggers tab's emote table, used by templates that don't have their own. </summary>
    public EmoteThresholdSet EmoteThresholds { get; set; } = new();

    /// <summary> The Triggers tab's gil table and pots, used by templates that don't have their own. </summary>
    public GilThresholdSet GilThresholds { get; set; } = new();

    /// <summary> The Titles tab's titles, used by templates that don't have their own. </summary>
    public TitleSet Titles { get; set; } = new();

    /// <summary> The Titles tab's Permanent Titles. Not per template. </summary>
    public PermanentTitleSettings PermanentTitles { get; set; } = new();

    /// <summary> The Titles tab's Mode Titles (0.5.0). Not per template. </summary>
    public ModeTitleSettings ModeTitles { get; set; } = new();

    /// <summary> Consent tab (0.4.0): the policies, the Default one first. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<ConsentPolicy> ConsentPolicies { get; set; } = [ConsentPolicy.NewDefault()];

    /// <summary> The Triggers tab's damage section consent settings (0.4.0). </summary>
    public ConsentSettings DamageConsent { get; set; } = new();

    /// <summary> The Triggers tab's Performance Mode settings (0.4.0). </summary>
    public PerformanceSettings Performance { get; set; } = new();

    public PerformanceSettings PerformanceFor(StripTemplate t)
        => t.UseDefaultPerformance ? Performance : t.Performance;

    /// <summary> The Modes tab's Gambling Mode settings (0.4.0). </summary>
    public GamblingSettings Gambling { get; set; } = new();

    public GamblingSettings GamblingFor(StripTemplate t)
        => t.UseDefaultGambling ? Gambling : t.Gambling;

    // Settings > General > Enabled Strip Methods (0.4.0): each turns a whole way of stripping on or off.
    public bool DamageStripping { get; set; } = true;
    public bool EmoteStripping { get; set; } = true;
    public bool GilStripping { get; set; } = true;
    public bool PerformanceEnabled { get; set; } = true;
    public bool GamblingEnabled { get; set; } = true;

    /// <summary> 0.4.0: the game /stripher gamble starts (the last one picked from the Gamble button). </summary>
    public GamblingGame LastGamblingGame { get; set; } = GamblingGame.Deathstrip;

    /// <summary> Show a Dalamud notification when a consent policy blocks something (0.4.0). </summary>
    public bool ConsentNotify { get; set; }

    /// <summary> The Reactions tab's reactions (0.4.0). </summary>
    public ReactionSet Reactions { get; set; } = new();

    /// <summary> Master switch for reactions (0.4.0): off by default, since they send emotes and chat for you. </summary>
    public bool ReactionsEnabled { get; set; }

    /// <summary> 0.4.0: sources whose strip events fire no reactions (Reactions tab > Reaction Sources). Performance Mode never does. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<Stripher.Core.ReactionSource> ReactionSourcesOff { get; set; } = [];

    /// <summary>
    /// Whether reactions may follow what this source did. Performance Mode never sets off emote reactions (they'd stop the dance);
    /// 0.5.0: chat and Moodles reactions (<paramref name="emote"/> false) can follow it, on by default.
    /// </summary>
    public bool ReactsTo(Stripher.Core.ReactionSource source, bool emote = false)
        => !(emote && source == Stripher.Core.ReactionSource.Performance) && !(ReactionSourcesOff?.Contains(source) ?? false);

    public ReactionSet ReactionsFor(StripTemplate t)
        => t.UseDefaultReactions ? Reactions : t.Reactions;

    /// <summary> 0.5.0: the Christmas theme (snowy sky, red and green) on the days below, both included. Settings > Interface. </summary>
    public bool ChristmasTheme { get; set; } = true;

    public int ChristmasFromMonth { get; set; } = 12;
    public int ChristmasFromDay { get; set; } = 1;
    public int ChristmasToMonth { get; set; } = 12;
    public int ChristmasToDay { get; set; } = 31;

    /// <summary> Whether <paramref name="date"/> falls in the Christmas days. A range can wrap round New Year (20 December to 6 January). </summary>
    public bool InChristmasRange(DateTime date)
    {
        var today = date.Month * 100 + date.Day;
        var from  = ChristmasFromMonth * 100 + ChristmasFromDay;
        var to    = ChristmasToMonth * 100 + ChristmasToDay;
        return from <= to ? today >= from && today <= to : today >= from || today <= to;
    }

    /// <summary> When a session ends, sum it up in chat (Lifetime Stats tab, 0.4.0). </summary>
    public bool SessionRecap { get; set; } = true;

    /// <summary> 0.5.0: the info cards (intro texts at the top of tabs and sections) closed with their ×. Settings > Interface shows them again. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public HashSet<string> HiddenTips { get; set; } = [];

    /// <summary> Say in chat when a consent policy blocks something (0.4.0). </summary>
    public bool ConsentChatFeedback { get; set; } = true;

    /// <summary> The Default consent policy. Normalize() guarantees it exists. </summary>
    [JsonIgnore]
    public ConsentPolicy DefaultPolicy
        => ConsentPolicies.FirstOrDefault(p => p.IsDefault) ?? ConsentPolicies[0];

    /// <summary> A policy by id; the Default policy when it's gone. </summary>
    public ConsentPolicy Policy(Guid id)
        => ConsentPolicies.FirstOrDefault(p => p.Id == id) ?? DefaultPolicy;

    /// <summary> The damage consent settings a template uses: the Triggers tab's, or its own with its own damage threshold. </summary>
    public ConsentSettings DamageConsentFor(StripTemplate t)
        => t.UseDefaultThreshold ? DamageConsent : t.DamageConsent;

    /// <summary> Every consent settings object and threshold row that points at a policy, in the config and every template. </summary>
    public IEnumerable<(Func<Guid> Get, Action<Guid> Set)> PolicyReferences()
    {
        IEnumerable<ConsentSettings> Sections(EmoteThresholdSet e, GilThresholdSet g)
            => [e.Consent, g.Consent];

        var sections = new List<ConsentSettings> { DamageConsent, Gambling.RollConsent };
        sections.AddRange(Sections(EmoteThresholds, GilThresholds));
        foreach (var t in Templates)
        {
            sections.Add(t.DamageConsent);
            sections.Add(t.Gambling.RollConsent);
            sections.AddRange(Sections(t.EmoteThresholds, t.GilThresholds));
        }

        foreach (var c in sections)
            yield return (() => c.PolicyId, v => c.PolicyId = v);

        foreach (var e in Templates.SelectMany(t => t.EmoteThresholds.Entries).Concat(EmoteThresholds.Entries))
            yield return (() => e.PolicyId, v => e.PolicyId = v);

        foreach (var g in Templates.SelectMany(t => t.GilThresholds.Entries).Concat(GilThresholds.Entries))
            yield return (() => g.PolicyId, v => g.PolicyId = v);

        foreach (var r in Templates.SelectMany(t => t.Gambling.Rules).Concat(Gambling.Rules))
            yield return (() => r.PolicyId, v => r.PolicyId = v);
    }

    /// <summary> Remove a policy (never the Default one). Rows that used it take their section's policy, or Default. </summary>
    public void RemovePolicy(ConsentPolicy policy)
    {
        if (policy.IsDefault || !ConsentPolicies.Remove(policy))
            return;

        foreach (var (e, g) in new[] { (EmoteThresholds, GilThresholds) }.Concat(Templates.Select(t => (t.EmoteThresholds, t.GilThresholds))))
        {
            if (e.Consent.PolicyId == policy.Id)
                e.Consent.PolicyId = ConsentPolicy.DefaultId;
            if (g.Consent.PolicyId == policy.Id)
                g.Consent.PolicyId = ConsentPolicy.DefaultId;
            foreach (var row in e.Entries.Where(r => r.PolicyId == policy.Id))
                row.PolicyId = e.Consent.PolicyId;
            foreach (var row in g.Entries.Where(r => r.PolicyId == policy.Id))
                row.PolicyId = g.Consent.PolicyId;
        }

        foreach (var g in Templates.Select(t => t.Gambling).Append(Gambling))
        {
            if (g.RollConsent.PolicyId == policy.Id)
                g.RollConsent.PolicyId = ConsentPolicy.DefaultId;
            foreach (var r in g.Rules.Where(r => r.PolicyId == policy.Id))
                r.PolicyId = g.RollConsent.PolicyId;
        }

        foreach (var (get, set) in PolicyReferences())
            if (get() == policy.Id)
                set(ConsentPolicy.DefaultId);
    }

    private void EnforceConsentWhereDefault()
    {
        static void On(ConsentSettings? c, IEnumerable<Guid> entries)
        {
            if (c != null && c.PolicyId == ConsentPolicy.DefaultId && entries.All(e => e == ConsentPolicy.DefaultId))
                c.Enforce = true;
        }

        void Set(EmoteThresholdSet? e, GilThresholdSet? g, ConsentSettings? damage, GamblingSettings? gamble)
        {
            if (e != null)
                On(e.Consent, (e.Entries ?? []).Select(x => x.PolicyId));
            if (g != null)
                On(g.Consent, (g.Entries ?? []).Select(x => x.PolicyId));
            On(damage, []);
            if (gamble != null)
                On(gamble.RollConsent, (gamble.Rules ?? []).Select(x => x.PolicyId));
        }

        Set(EmoteThresholds, GilThresholds, DamageConsent, Gambling);
        foreach (var t in Templates ?? [])
            Set(t.EmoteThresholds, t.GilThresholds, t.DamageConsent, t.Gambling);
    }

    /// <summary> How many sections and rows use a policy. </summary>
    public int PolicyUses(Guid id)
        => PolicyReferences().Count(r => r.Get() == id);

    /// <summary> Glamourer's "Smallclothes (NPC)" item exists for these slots only (Glamourer/Gui/Equipment/ItemCombo.cs, Slot.IsEquipment()). </summary>
    public static bool HasSmallclothes(ManagedSlot slot)
        => slot is ManagedSlot.Head or ManagedSlot.Body or ManagedSlot.Hands or ManagedSlot.Legs or ManagedSlot.Feet;

    /// <summary> Glamourer's id for "Smallclothes (NPC)": uint.MaxValue - 256 - slot (Glamourer/Services/ItemManager.cs). Left ring maps to right ring. </summary>
    public static ulong SmallclothesId(ManagedSlot slot)
    {
        var s = slot == ManagedSlot.LFinger ? (uint)ManagedSlot.RFinger : (uint)slot;
        return uint.MaxValue - 256u - s;
    }

    // ---------------------------------------------------------------- Reset to Default, one part at a time. Templates are never touched.

    /// <summary> The Triggers tab's Default Damage Threshold section. The emote and gil tables are left as they are. </summary>
    public void ResetDamageThreshold()
    {
        var d = new Configuration();
        ThresholdMode     = d.ThresholdMode;
        ThresholdPercent  = d.ThresholdPercent;
        ThresholdStaticHp = d.ThresholdStaticHp;
        JitterEnabled     = d.JitterEnabled;
        JitterPercent     = d.JitterPercent;
        JitterStaticHp    = d.JitterStaticHp;
    }

    /// <summary> Settings tab: its General and Advanced sections. </summary>
    public void ResetSettings()
    {
        ResetGeneral();
        ResetInterface();
        ResetAdvanced();
    }

    /// <summary> Settings tab, Interface section. </summary>
    public void ResetInterface()
    {
        var d = new Configuration();
        ChatFeedback          = d.ChatFeedback;
        ShowQuickWindow       = d.ShowQuickWindow;
        LockQuickWindowSize   = d.LockQuickWindowSize;
        QuickWindowFrame = d.QuickWindowFrame;
        DtrEnabled            = d.DtrEnabled;
        DtrPieceCombatOnly    = d.DtrPieceCombatOnly;
        DtrOrder              = d.DtrOrder;
        QuickOrder            = d.QuickOrder;
        QuickOff              = d.QuickOff;
        DtrStatus             = d.DtrStatus;
        DtrTemplate           = d.DtrTemplate;
        DtrDamagePerPiece     = d.DtrDamagePerPiece;
        DtrStage              = d.DtrStage;
        DtrDamage             = d.DtrDamage;
        DtrIconArmed          = d.DtrIconArmed;
        DtrIconStripping      = d.DtrIconStripping;
        DtrIconOff            = d.DtrIconOff;
        DtrIconPerforming     = d.DtrIconPerforming;
        DtrIconGambling       = d.DtrIconGambling;
        DtrIconPreviewing     = d.DtrIconPreviewing;
        DtrIconTemplate       = d.DtrIconTemplate;
        DtrIconPiece          = d.DtrIconPiece;
        DtrIconStage          = d.DtrIconStage;
        DtrIconDamage         = d.DtrIconDamage;
    }

    /// <summary> Settings tab, General section, except the Enabled switch and panic state, which are states rather than settings. </summary>
    public void ResetGeneral()
    {
        var d = new Configuration();
        RedressAfterOutOfCombat   = d.RedressAfterOutOfCombat;
        RedressOutOfCombatSeconds = d.RedressOutOfCombatSeconds;
        RedressOutOfCombatUnit    = d.RedressOutOfCombatUnit;
        RedressOnDeath            = d.RedressOnDeath;
        RedressOnRespawn          = d.RedressOnRespawn;
        RedressOnRevive           = d.RedressOnRevive;
        RedressOnHeal             = d.RedressOnHeal;
        HealOnlySlowsStripping    = d.HealOnlySlowsStripping;
        HealNoRedressAfterFullStrip = d.HealNoRedressAfterFullStrip;
        UseHealMultiplier         = d.UseHealMultiplier;
        HealMultiplier            = d.HealMultiplier;
        StripOnDeath              = d.StripOnDeath;
        HealOutOfCombat           = d.HealOutOfCombat;
        HealExcludeSelf           = d.HealExcludeSelf;
        DamageStripping           = d.DamageStripping;
        EmoteStripping            = d.EmoteStripping;
        GilStripping              = d.GilStripping;
        PerformanceEnabled        = d.PerformanceEnabled;
        GamblingEnabled           = d.GamblingEnabled;
    }

    public void ResetContentTypes()
    {
        var d = new Configuration();
        EnabledContent     = d.EnabledContent;
        ContentMultipliers = d.ContentMultipliers;
    }

    public void ResetJobs()
    {
        var d = new Configuration();
        EnabledRoles    = d.EnabledRoles;
        RoleMultipliers = d.RoleMultipliers;
        EnabledJobs     = d.EnabledJobs;
        JobMultipliers  = d.JobMultipliers;
    }

    public void ResetAdvanced()
    {
        var d = new Configuration();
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

    public StripTarget StripTargetFor(StripTemplate t)
        => t.UseDefaultStripTarget ? StripTarget : t.StripTarget;

    /// <summary> The emote table a template uses: the Triggers tab's, or its own. </summary>
    public EmoteThresholdSet EmoteThresholdsFor(StripTemplate t)
        => t.UseDefaultEmoteThresholds ? EmoteThresholds : t.EmoteThresholds;

    /// <summary> The titles a template uses: the Titles tab's, or its own. </summary>
    public TitleSet TitlesFor(StripTemplate t)
        => t.UseDefaultTitles ? Titles : t.Titles;

    /// <summary> The gil table a template uses: the Triggers tab's, or its own. </summary>
    public GilThresholdSet GilThresholdsFor(StripTemplate t)
        => t.UseDefaultGilThresholds ? GilThresholds : t.GilThresholds;

    public bool IsContentEnabled(ContentCategory c)
        => !EnabledContent.TryGetValue(c, out var v) || v;

    public const float MinMultiplier = 0.1f;
    public const float MaxMultiplier = 10f;

    /// <summary> Damage threshold multiplier per content type: above 1 strips slower, below 1 faster. </summary>
    public Dictionary<ContentCategory, float> ContentMultipliers { get; set; } =
        Enum.GetValues<ContentCategory>().ToDictionary(c => c, _ => 1f);

    /// <summary>
    /// The Role Types tab's ticks and multipliers from before 0.3.0. A job that hasn't been changed on the Job Types tab yet takes its
    /// role's values from here, so old settings carry over. Job Types' Reset to Default puts these back to ticked and x1 too.
    /// </summary>
    public Dictionary<RoleType, bool> EnabledRoles { get; set; } =
        Enum.GetValues<RoleType>().ToDictionary(r => r, _ => true);

    public Dictionary<RoleType, float> RoleMultipliers { get; set; } =
        Enum.GetValues<RoleType>().ToDictionary(r => r, _ => 1f);

    /// <summary> Job Types tab (0.3.0): ticks and multipliers by ClassJob row of the job. Missing jobs use their role's old values. </summary>
    public Dictionary<uint, bool> EnabledJobs { get; set; } = new();

    public Dictionary<uint, float> JobMultipliers { get; set; } = new();

    public float ContentMultiplier(ContentCategory c)
        => ContentMultipliers.TryGetValue(c, out var v) ? Math.Clamp(v, MinMultiplier, MaxMultiplier) : 1f;

    /// <summary> Jobs without a combat role (crafters, gatherers) are always enabled with x1. </summary>
    public bool IsJobEnabled(uint? job, RoleType? role)
    {
        if (job is { } j && EnabledJobs.TryGetValue(j, out var on))
            return on;

        return role is not { } r || !EnabledRoles.TryGetValue(r, out var v) || v;
    }

    public float JobMultiplier(uint? job, RoleType? role)
    {
        if (job is { } j && JobMultipliers.TryGetValue(j, out var m))
            return Math.Clamp(m, MinMultiplier, MaxMultiplier);

        return role is { } r && RoleMultipliers.TryGetValue(r, out var v) ? Math.Clamp(v, MinMultiplier, MaxMultiplier) : 1f;
    }

    /// <summary> The multiplier a template's threshold gets here, with this job. </summary>
    public float MultiplierFor(StripTemplate t, ContentCategory c, uint? job, RoleType? role)
        => (t.UseContentMultiplier ? ContentMultiplier(c) : 1f) * (t.UseRoleMultiplier ? JobMultiplier(job, role) : 1f);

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
        DtrOrder   = NormalizeOrder(DtrOrder, StatKeys.DefaultDtrOrder);
        QuickOrder = NormalizeOrder(QuickOrder, StatKeys.DefaultQuickOrder);
        QuickOff   = (QuickOff ?? []).Where(StatKeys.DefaultQuickOrder.Contains).Distinct().ToList();
        // An earlier 0.2.1 test build defaulted the template icon to the dyed glamour symbol: move it to the new default.
        if (DtrIconTemplate == "c:GlamouredDyed")
            DtrIconTemplate = DefaultDtrIcons.Template;

        // 4 (0.4.0): "Say in chat when a policy blocks something" is on by default; test builds saved it off.
        if (Version < 4)
            ConsentChatFeedback = true;
        // 5 (0.4.0): "Enforce consent policies" is on by default. Test builds saved it off; turn it on wherever the section and all
        // its entries still use the Default policy (which allows everyone), so nothing that worked stops working.
        if (Version < 5)
            EnforceConsentWhereDefault();
        // 6 (0.4.0): reactions from deaths and from Redress, PANIC and session end are off by default.
        if (Version < 6)
        {
            ReactionSourcesOff ??= [];
            foreach (var source in new[] { Stripher.Core.ReactionSource.Death, Stripher.Core.ReactionSource.Other })
                if (!ReactionSourcesOff.Contains(source))
                    ReactionSourcesOff.Add(source);
        }

        // 7 (0.4.0): reactions from damage and healing are off by default too.
        if (Version < 7)
        {
            ReactionSourcesOff ??= [];
            foreach (var source in new[] { Stripher.Core.ReactionSource.Damage, Stripher.Core.ReactionSource.Healing })
                if (!ReactionSourcesOff.Contains(source))
                    ReactionSourcesOff.Add(source);
        }

        // 8 (0.6.0): strip templates hold a Strip Order of stages instead of a slot list (converted in StripTemplate.Normalize).
        Version = 8;
        if (Templates.Count == 0)
        {
            // A new install's Default template comes filled; templates made with + start empty.
            var first = new StripTemplate { Name = "Default", StripOrder = StripTemplate.BasicStrip() };
            if (_legacySlots != null)
                first.ConvertLegacy(_legacySlots, _legacyHideWeapon ?? true, StripTemplate.LegacyDefaultSequencing);
            if (_legacyRandomize is { } r)
                first.RandomizeOrder = r;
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

        // 0.6.0: say once, on the Strip Templates tab, that the slot lists became Strip Orders.
        if (Templates.Any(t => t.WasConverted))
            StripOrderConverted = true;

        NormalizeFolders();
        if (Templates.All(t => t.Id != ActiveTemplateId))
            ActiveTemplateId = Templates[0].Id;
        if (Templates.All(t => t.Id != DefaultTemplateId))
            DefaultTemplateId = (Templates.FirstOrDefault(t => t.Name.Trim().Equals("Default", StringComparison.OrdinalIgnoreCase)) ?? Templates[0]).Id;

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

        EnabledJobs    ??= new Dictionary<uint, bool>();
        JobMultipliers ??= new Dictionary<uint, float>();

        EmoteThresholds ??= new EmoteThresholdSet();
        EmoteThresholds.Normalize();
        GilThresholds ??= new GilThresholdSet();
        GilThresholds.Normalize();

        // Before 0.3.0 the titles came with the Triggers tab's emote table: they move to the Titles tab.
        if (EmoteThresholds.LegacyTitles is { } legacy)
        {
            Titles = legacy;
            EmoteThresholds.LegacyTitles = null;
        }

        Titles ??= new TitleSet();
        Titles.Normalize();
        PermanentTitles ??= new PermanentTitleSettings();
        PermanentTitles.Normalize();
        ModeTitles ??= new ModeTitleSettings();
        ModeTitles.Normalize();
        NormalizeConsent();
    }

    private void NormalizeConsent()
    {
        ConsentPolicies = (ConsentPolicies ?? []).Where(p => p != null).ToList();
        if (ConsentPolicies.All(p => !p.IsDefault))
            ConsentPolicies.Insert(0, ConsentPolicy.NewDefault());
        var ids = new HashSet<Guid>();
        foreach (var p in ConsentPolicies)
        {
            if (p.Id == Guid.Empty || !ids.Add(p.Id))
            {
                p.Id = Guid.NewGuid();
                ids.Add(p.Id);
            }

            p.Normalize();
        }

        // The Default policy always comes first.
        var d = DefaultPolicy;
        d.Folder = string.Empty;
        ConsentPolicies.Remove(d);
        ConsentPolicies.Insert(0, d);
        PolicyLayout ??= [];
        Stripher.Core.FolderOps.Sync(ConsentPolicies, PolicyLayout, 1);
        DamageConsent ??= new ConsentSettings();
        ReactionSourcesOff ??= [];
        ReactionSourcesOff = ReactionSourcesOff.Distinct().ToList();
        Performance   ??= new PerformanceSettings();
        Performance.Normalize();
        Gambling      ??= new GamblingSettings();
        Gambling.Normalize();
        Reactions     ??= new ReactionSet();
        Reactions.Normalize();
        foreach (var (get, set) in PolicyReferences().ToList())
            if (!ids.Contains(get()))
                set(ConsentPolicy.DefaultId);
    }

    public void Save()
        => Plugin.PluginInterface.SavePluginConfig(this);
}
