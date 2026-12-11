using System;
using System.Linq;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace Stripher.Core;

/// <summary>
/// Sees emotes that other players do on you. Dalamud has no emote event, so this hooks the game's own emote handler, the same way
/// the PatMe plugin counts /pet and /dote (MgAl2O4/PatMeDalamud, plugin/EmoteReaderHooks.cs). The game calls it for every emote
/// done by a player loaded near you, with the emote and its target; only those targeting you are passed on.
/// If a game update moves the function, the hook fails to install and <see cref="Available"/> is false: emote thresholds then do
/// nothing, and the Thresholds tab says so. Everything else keeps working.
/// </summary>
public sealed class EmoteWatcher : IDisposable
{
    /// <summary> The call to the emote handler (PatMe's signature). </summary>
    private const string Signature = "E8 ?? ?? ?? ?? 48 8D 8B ?? ?? ?? ?? 4C 89 74 24";

    private delegate void OnEmoteDelegate(ulong unk, ulong instigatorAddress, ushort emoteId, ulong targetId, ulong unk2);

    private readonly IObjectTable _objects;
    private readonly IPluginLog   _log;
    private readonly Hook<OnEmoteDelegate>? _hook;

    /// <summary> Someone else did an emote on you: the player and the emote's sheet row. Runs on the game's main thread. </summary>
    public event Action<IPlayerCharacter, ushort>? EmoteOnMe;

    public bool Available
        => _hook is { IsEnabled: true };

    public EmoteWatcher(IGameInteropProvider interop, IObjectTable objects, IPluginLog log)
    {
        _objects = objects;
        _log     = log;
        try
        {
            _hook = interop.HookFromSignature<OnEmoteDelegate>(Signature, OnEmote);
            _hook.Enable();
        }
        catch (Exception ex)
        {
            _hook = null;
            _log.Error(ex, "Could not hook the game's emote handler; emote thresholds won't work until Stripher is updated.");
        }
    }

    public void Dispose()
        => _hook?.Dispose();

    private void OnEmote(ulong unk, ulong instigatorAddress, ushort emoteId, ulong targetId, ulong unk2)
    {
        _hook!.Original(unk, instigatorAddress, emoteId, targetId, unk2);
        try
        {
            if (_objects.LocalPlayer is not { } me || targetId != me.GameObjectId)
                return;

            // Only other players: your own emote on yourself does not count.
            if (_objects.FirstOrDefault(o => (ulong)o.Address == instigatorAddress) is not IPlayerCharacter from
             || from.GameObjectId == me.GameObjectId)
                return;

            EmoteOnMe?.Invoke(from, emoteId);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Emote handling failed.");
        }
    }
}
