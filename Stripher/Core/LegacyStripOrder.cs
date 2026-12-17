using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Stripher
{

// Strip orders from before 0.6.0: a list of slots, each either stripped or run through its own stages, with links between slots'
// steps, and an Interleaved or Consecutive sequencing that decided the order at runtime. These classes only read old settings and
// old Stripher codes; Core.LegacyStripOrder.Convert turns them into a Strip Order of stages once, and they are never written again.
// They keep their old names (SlotConfig, ReplaceStage, StageLink), so a config file that names its types still finds them.

public enum LegacyStripMode
{
    Strip,
    Replace,
}

/// <summary> What a stage did before 0.6.0. Saved by number. </summary>
public enum LegacyStageType
{
    ItemSwap,
    ModToggle,
    ModOption,
    Visor,
}

/// <summary> Before 0.6.0: "happen at the same time as" one step (a stage number, or -1 for the strip) of another slot. </summary>
[Serializable]
public class StageLink
{
    public const int StripStep = -1;

    public ManagedSlot Slot { get; set; }
    public int Instance { get; set; }
    public int Step { get; set; }
}

[Serializable]
public class ReplaceStage
{
    public LegacyStageType Type { get; set; } = LegacyStageType.ItemSwap;

    /// <summary> Settings from 0.1.7 and older saved this as "Kind". </summary>
    [JsonProperty("Kind")]
    public LegacyStageType LegacyKind { set => Type = value; }

    public ulong ItemId { get; set; }
    public byte Stain1 { get; set; }
    public byte Stain2 { get; set; }
    public JObject? AdvancedDyes { get; set; }

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> EnableMods { get; set; } = [];

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> DisableMods { get; set; } = [];

    public string OptionMod { get; set; } = string.Empty;
    public string OptionGroup { get; set; } = string.Empty;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> OptionValues { get; set; } = [];

    public bool VisorOn { get; set; } = true;
    public StageLink? Link { get; set; }
}

[Serializable]
public class SlotConfig
{
    public ManagedSlot Slot { get; set; }
    public int Instance { get; set; }
    public string DefaultMod { get; set; } = string.Empty;
    public bool Locked { get; set; }
    public LegacyStripMode Mode { get; set; } = LegacyStripMode.Strip;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<ReplaceStage> Stages { get; set; } = [];

    public bool FinalStrip { get; set; }
    public StageLink? StripLink { get; set; }

    [JsonIgnore]
    public bool IsBodyMod
        => Slot == ManagedSlot.BodyMod;

    public bool Is(StageLink link)
        => link.Slot == Slot && (Slot != ManagedSlot.BodyMod || link.Instance == Instance);

    public bool HasStep(int step)
        => step == StageLink.StripStep
            ? !IsBodyMod && (Mode == LegacyStripMode.Strip || FinalStrip)
            : Mode == LegacyStripMode.Replace && step >= 0 && step < Stages.Count;

    public StageLink? LinkOf(int step)
        => step == StageLink.StripStep ? StripLink : step >= 0 && step < Stages.Count ? Stages[step].Link : null;
}

}

namespace Stripher.Core
{

public static class LegacyStripOrder
{
    /// <summary>
    /// The Strip Order an old slot list ran as: the same sequencing the controller used before 0.6.0 (round-robin or one slot at a
    /// time, a linked step pulling its partners along and catching them up first), run once with every slot worn and nothing
    /// randomized. Each step becomes a stage, its first action the Main Change and the ones linked to it Linked Changes. Locked slots
    /// are left out; the weapon, when it was hidden at the end, is the last stage.
    /// </summary>
    public static List<StripStage> Convert(List<SlotConfig> slotList, bool hideWeaponAtEnd, SequencingMode sequencing)
    {
        // Same clean-up as the old Normalize: each gear slot once, Body (Mod) slots with their own instance numbers.
        var seen  = new HashSet<ManagedSlot>();
        var slots = slotList.Where(s => s != null && !s.Locked && (s.IsBodyMod || s.Slot.IsGear() && seen.Add(s.Slot))).ToList();
        foreach (var s in slots)
        {
            s.Stages ??= [];
            if (s.IsBodyMod)
                s.Mode = LegacyStripMode.Replace;
        }

        var queues = slots.Select(s =>
        {
            var q = new LinkedList<int>();
            if (s.Mode == LegacyStripMode.Strip && !s.IsBodyMod)
                q.AddLast(StageLink.StripStep);
            else
            {
                for (var i = 0; i < s.Stages.Count; ++i)
                    q.AddLast(i);
                if (s.FinalStrip && !s.IsBodyMod)
                    q.AddLast(StageLink.StripStep);
            }

            return (Config: s, Queue: q);
        }).Where(x => x.Queue.Count > 0).ToList();

        // A link only counted when its partner slot was in the order (unlocked) and had that step.
        StageLink? ActiveLink(SlotConfig s, int step)
            => s.LinkOf(step) is { } l && !s.Is(l) && slots.FirstOrDefault(p => p.Is(l)) is { } partner && partner.HasStep(l.Step) ? l : null;

        bool Waiting((SlotConfig Config, LinkedList<int> Queue) r)
            => r.Queue.Count > 0
             && ActiveLink(r.Config, r.Queue.First!.Value) is { } link
             && queues.Any(p => p.Config != r.Config && p.Config.Is(link) && p.Queue.Contains(link.Step));

        var order      = new List<StripStage>();
        var roundRobin = 0;
        for (var guard = 0; guard < 10000; ++guard)
        {
            (SlotConfig Config, LinkedList<int> Queue)? next = null;
            if (sequencing == SequencingMode.Consecutive)
            {
                var c = queues.FirstOrDefault(r => r.Queue.Count > 0 && !Waiting(r));
                if (c.Config != null)
                    next = c;
            }
            else
            {
                for (var i = 0; i < queues.Count; ++i)
                {
                    var idx = (roundRobin + i) % queues.Count;
                    if (queues[idx].Queue.Count == 0 || Waiting(queues[idx]))
                        continue;

                    roundRobin = idx + 1;
                    next       = queues[idx];
                    break;
                }
            }

            // Only slots waiting on each other are left: the first goes on its own, as the controller did.
            if (next == null && queues.FirstOrDefault(r => r.Queue.Count > 0) is { Config: not null } stuck)
                next = stuck;
            if (next is not { } n)
                break;

            var step  = n.Queue.First!.Value;
            n.Queue.RemoveFirst();
            var stage = new StripStage();
            RunWithLinked(n.Config, step, stage, 0);
            if (stage.Changes.Count > 0)
                order.Add(stage);
        }

        if (hideWeaponAtEnd)
            order.Add(StripStage.TakeOff(ManagedSlot.Weapon));
        return order;

        void RunWithLinked(SlotConfig slot, int step, StripStage stage, int depth)
        {
            stage.Changes.Add(ToChange(slot, step));
            if (depth > 20)
                return;

            foreach (var other in queues)
            {
                if (other.Config == slot || !other.Queue.Any(a => ActiveLink(other.Config, a) is { } l && slot.Is(l) && l.Step == step))
                    continue;

                // A linked slot first catches up: its earlier steps happen in the same stage, in order.
                while (other.Queue.Count > 0)
                {
                    var a      = other.Queue.First!.Value;
                    other.Queue.RemoveFirst();
                    var linked = ActiveLink(other.Config, a) is { } l && slot.Is(l) && l.Step == step;
                    RunWithLinked(other.Config, a, stage, depth + 1);
                    if (linked)
                        break;
                }
            }
        }
    }

    private static StripChange ToChange(SlotConfig slot, int step)
    {
        if (step == StageLink.StripStep || step < 0 || step >= slot.Stages.Count)
            return new StripChange { Slot = slot.Slot, Type = ChangeType.TakeOff };

        var st = slot.Stages[step];
        var c = new StripChange
        {
            Slot         = slot.Slot,
            ItemId       = st.ItemId,
            Stain1       = st.Stain1,
            Stain2       = st.Stain2,
            AdvancedDyes = st.AdvancedDyes,
            EnableMods   = [.. st.EnableMods ?? []],
            DisableMods  = [.. st.DisableMods ?? []],
            OptionMod    = st.OptionMod ?? string.Empty,
            OptionGroup  = st.OptionGroup ?? string.Empty,
            OptionValues = [.. st.OptionValues ?? []],
            VisorOn      = st.VisorOn,
            Type = st.Type switch
            {
                LegacyStageType.ItemSwap  => ChangeType.SwapItem,
                LegacyStageType.ModOption => ChangeType.SetModOption,
                LegacyStageType.Visor     => ChangeType.ToggleVisor,
                _                         => ChangeType.ToggleMods,
            },
        };
        c.Normalize();
        return c;
    }
}
}
