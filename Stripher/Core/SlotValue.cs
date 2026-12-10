using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Stripher.Core;

/// <summary> One equipment slot as Glamourer reports it: (custom) item id and the two dye channels. </summary>
public readonly record struct SlotValue(ulong ItemId, byte Stain1, byte Stain2);

/// <summary> The parts of Glamourer's GetState JSON that Stripher needs. </summary>
public sealed class AppearanceSnapshot
{
    /// <summary> Keyed by the Glamourer JSON slot key ("Head", "Body", ..., "MainHand", "OffHand"). </summary>
    public Dictionary<string, SlotValue> Slots { get; } = new();

    public bool WeaponVisible { get; set; } = true;

    /// <summary> Glamourer's advanced dyes ("Materials") at the time of the snapshot, or null. Only kept for the baseline. </summary>
    public JObject? Materials { get; set; }

    public static readonly string[] WeaponKeys = ["MainHand", "OffHand"];

    /// <summary>
    /// Parse the JObject returned by Glamourer.GetState. Format verified in Glamourer/Designs/DesignBase.cs (SerializeEquipment):
    /// { "Equipment": { "Head": { "ItemId": n, "Stain": n, "Stain2": n, ... }, ..., "Weapon": { "Show": bool, "Apply": bool } } }
    /// </summary>
    public static AppearanceSnapshot? FromGlamourerState(JObject? state)
    {
        if (state?["Equipment"] is not JObject equipment)
            return null;

        var ret = new AppearanceSnapshot();
        foreach (var property in equipment.Properties())
        {
            if (property.Value is not JObject slot || slot["ItemId"] is not { } idToken)
                continue;

            ret.Slots[property.Name] = new SlotValue(
                idToken.Value<ulong>(),
                slot["Stain"]?.Value<byte>() ?? 0,
                slot["Stain2"]?.Value<byte>() ?? 0);
        }

        if (equipment["Weapon"] is JObject weapon && weapon["Show"] is { } show)
            ret.WeaponVisible = show.Value<bool>();

        ret.Materials = AdvancedDyes.MaterialsOf(state)?.DeepClone() as JObject;

        return ret;
    }

    public SlotValue? Get(string key)
        => Slots.TryGetValue(key, out var v) ? v : null;

    public AppearanceSnapshot Clone()
    {
        var ret = new AppearanceSnapshot { WeaponVisible = WeaponVisible, Materials = Materials };
        foreach (var (k, v) in Slots)
            ret.Slots[k] = v;
        return ret;
    }
}
