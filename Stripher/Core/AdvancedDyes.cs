using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Stripher.Ipc;

namespace Stripher.Core;

/// <summary>
/// Glamourer's advanced dyes (material color table rows), as they appear in Glamourer's state and design JSON:
/// <code>"Materials": { "01010203": { "Enabled": true, "Mode": "Dawntrail", "DiffuseR": 0.5, ... }, ... }</code>
/// Each key is a MaterialValueIndex written as 8 hex digits: draw object (1 = the character) in the top byte, then the equipment
/// slot index, the material index and the row index (Glamourer/Interop/Material/MaterialValueIndex.cs, ToKey; DesignBase.cs,
/// SerializeMaterials). Stripher never reads the values themselves, it only copies them between Glamourer and its stages, so they
/// stay exactly as Glamourer wrote them.
/// </summary>
public static class AdvancedDyes
{
    private const uint DrawObjectHuman = 1;

    /// <summary> Glamourer's slot index for a gear slot (Penumbra.GameData EquipSlot.ToIndex): Head 0 ... Left ring 9. </summary>
    public static int SlotIndex(ManagedSlot slot)
        => slot switch
        {
            ManagedSlot.Head    => 0,
            ManagedSlot.Body    => 1,
            ManagedSlot.Hands   => 2,
            ManagedSlot.Legs    => 3,
            ManagedSlot.Feet    => 4,
            ManagedSlot.Ears    => 5,
            ManagedSlot.Neck    => 6,
            ManagedSlot.Wrists  => 7,
            ManagedSlot.RFinger => 8,
            ManagedSlot.LFinger => 9,
            _                   => -1,
        };

    /// <summary> Whether a "Materials" key belongs to this gear slot. </summary>
    public static bool IsForSlot(string key, ManagedSlot slot)
        => uint.TryParse(key, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var k)
         && k >> 24 == DrawObjectHuman
         && (int)((k >> 16) & 0xFF) == SlotIndex(slot);

    /// <summary> Whether a "Materials" key belongs to any of the 10 gear slots. </summary>
    public static bool IsForGear(string key)
        => ManagedSlotExtensions.GearSlots.Any(s => IsForSlot(key, s));

    /// <summary> The "Materials" object of a Glamourer state, or null. </summary>
    public static JObject? MaterialsOf(JObject? state)
        => state?["Materials"] as JObject;

    /// <summary> A copy of the entries that match, or null if there are none. </summary>
    public static JObject? Filter(JObject? materials, Func<string, bool> keep)
    {
        if (materials == null)
            return null;

        var ret = new JObject();
        foreach (var p in materials.Properties().Where(p => keep(p.Name)))
            ret[p.Name] = p.Value.DeepClone();
        return ret.Count > 0 ? ret : null;
    }

    /// <summary> An entry that puts one row back to the game's own color (MaterialValueDesign with Revert, StateEditor.ApplyDesign). </summary>
    private static JObject RevertEntry()
        => new() { ["Enabled"] = true, ["Revert"] = true };

    /// <summary>
    /// The materials to apply so that the rows under <paramref name="keys"/> end up exactly as <paramref name="wanted"/>: wanted rows
    /// are set, and every other row in <paramref name="current"/> that <paramref name="keys"/> covers goes back to the game's color.
    /// </summary>
    public static JObject Replace(JObject? current, JObject? wanted, Func<string, bool> keys)
    {
        var ret = new JObject();
        if (current != null)
            foreach (var p in current.Properties().Where(p => keys(p.Name)))
                ret[p.Name] = RevertEntry();
        if (wanted != null)
            foreach (var p in wanted.Properties())
                ret[p.Name] = p.Value.DeepClone();
        return ret;
    }

    /// <summary>
    /// A JObject for Glamourer's ApplyState that changes nothing but the given materials: the current state with every "Apply..." switch
    /// turned off (Glamourer reads a missing or false switch as "don't apply", DesignBase.cs) and its "Materials" replaced.
    /// </summary>
    public static JObject MaterialsOnly(JObject currentState, JObject materials)
    {
        var ret = (JObject)currentState.DeepClone();
        TurnOffApply(ret);
        ret["Materials"] = materials.DeepClone();
        return ret;
    }

    private static void TurnOffApply(JToken token)
    {
        switch (token)
        {
            case JObject obj:
                foreach (var p in obj.Properties().ToList())
                {
                    if (p.Name.StartsWith("Apply", StringComparison.Ordinal) && p.Value.Type == JTokenType.Boolean)
                        p.Value = false;
                    else
                        TurnOffApply(p.Value);
                }

                break;
            case JArray arr:
                foreach (var item in arr)
                    TurnOffApply(item);
                break;
        }
    }

    /// <summary>
    /// Make the advanced dyes that <paramref name="keys"/> covers exactly <paramref name="wanted"/> (null: none) on an actor, through
    /// Glamourer's ApplyState with Once (Glamourer then treats them like its own manual edits: they stay on that item and are
    /// dropped by Glamourer when the item in that slot changes, Interop/Material/MaterialManager.cs).
    /// </summary>
    public static GlamourerEc Set(GlamourerIpc glamourer, int objectIndex, uint key, Func<string, bool> keys, JObject? wanted)
    {
        var (ec, state) = glamourer.GetState(objectIndex, key);
        if (ec != GlamourerEc.Success || state == null)
            return ec == GlamourerEc.Success ? GlamourerEc.InvalidState : ec;

        var materials = Replace(MaterialsOf(state), wanted, keys);
        if (materials.Count == 0)
            return GlamourerEc.NothingDone;

        return glamourer.ApplyState(MaterialsOnly(state, materials), objectIndex, key, GlamourerIpc.FlagOnce | GlamourerIpc.FlagEquipment);
    }

    public static int Count(JObject? materials)
        => materials?.Count ?? 0;

    public static IEnumerable<string> Keys(JObject? materials)
        => materials?.Properties().Select(p => p.Name) ?? [];
}
