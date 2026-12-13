using System;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace Stripher.Core;

/// <summary>
/// Sees who heals you, for "Ignore self healing". Dalamud has no heal event, so this hooks the game's action effect handler
/// (FFXIVClientStructs ActionEffectHandler.Receive, the function damage and heal numbers come from). Every heal effect that lands on
/// you is reported with whether you cast it yourself. HoT ticks and natural HP regeneration don't go through it: Stripher tells them
/// apart by being in combat or not (see StripController.OnHpRise).
/// If a game update breaks the hook, <see cref="Available"/> is false and healing is counted as if the option were off.
/// </summary>
public sealed unsafe class HealWatcher : IDisposable
{
    /// <summary> ActionEffectType.Heal. </summary>
    private const byte EffectHeal = 4;

    /// <summary> Effect flags (the last flag byte): the value has a high part in Param3, and the effect lands on the caster. </summary>
    private const byte FlagBigValue = 0x40;
    private const byte FlagOnCaster = 0x80;

    private readonly IObjectTable _objects;
    private readonly IPluginLog   _log;
    private readonly Hook<ActionEffectHandler.Delegates.Receive>? _hook;

    /// <summary> A heal landed on you: the amount (overheal included) and whether you cast it. Runs on the game's main thread. </summary>
    public event Action<uint, bool>? HealOnMe;

    public bool Available
        => _hook is { IsEnabled: true };

    public HealWatcher(IGameInteropProvider interop, IObjectTable objects, IPluginLog log)
    {
        _objects = objects;
        _log     = log;
        try
        {
            _hook = interop.HookFromAddress<ActionEffectHandler.Delegates.Receive>(ActionEffectHandler.Addresses.Receive.Value, OnReceive);
            _hook.Enable();
        }
        catch (Exception ex)
        {
            _hook = null;
            _log.Error(ex, "Could not hook the game's action effect handler; \"Ignore self healing\" can't tell heals apart.");
        }
    }

    public void Dispose()
        => _hook?.Dispose();

    private void OnReceive(uint casterEntityId, Character* caster, System.Numerics.Vector3* targetPos, ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects, GameObjectId* targetIds)
    {
        _hook!.Original(casterEntityId, caster, targetPos, header, effects, targetIds);
        try
        {
            if (HealOnMe == null || _objects.LocalPlayer is not { } me || header == null || effects == null || targetIds == null)
                return;

            var myId     = me.EntityId;
            var fromSelf = casterEntityId == myId;
            for (var t = 0; t < header->NumTargets; ++t)
            {
                var targetIsMe = targetIds[t].ObjectId == myId;
                foreach (ref readonly var e in effects[t].Effects)
                {
                    if (e.Type != EffectHeal)
                        continue;

                    // A heal "on the caster" (drain, lifesteal) lands on whoever cast it, whatever the target.
                    var onMe = (e.Param4 & FlagOnCaster) != 0 ? fromSelf : targetIsMe;
                    if (!onMe)
                        continue;

                    var value = (uint)e.Value + ((e.Param4 & FlagBigValue) != 0 ? (uint)e.Param3 << 16 : 0);
                    if (value > 0)
                        HealOnMe(value, fromSelf);
                }
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Heal handling failed.");
        }
    }
}
