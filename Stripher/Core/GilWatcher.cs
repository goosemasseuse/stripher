using System;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace Stripher.Core;

/// <summary>
/// Sees gil that changes hands in a trade with another player. Dalamud has no trade event, so this watches your gil around the trade
/// window: it notes your gil when the window opens (the game's TradeOpen condition), and the first change after that, while the
/// window is open or up to a few seconds after it closes, is the trade. Gil going up was received, gil going down was paid. A
/// cancelled trade changes nothing. If both of you offered gil, only the difference shows. While the trade window is open nothing
/// else can change your gil (no shop, market board or retainer window can be used), so no other source is counted.
/// </summary>
public sealed unsafe class GilWatcher : IDisposable
{
    /// <summary> How long after the trade window closes a gil change still counts as the trade's. </summary>
    private const double GraceSeconds = 3;

    private readonly IFramework  _framework;
    private readonly ICondition  _condition;
    private readonly IClientState _clientState;
    private readonly IPluginLog  _log;

    /// <summary> Your gil when the trade window opened, while a trade is being watched. </summary>
    private long? _gilAtOpen;

    private DateTime? _closedAt;

    /// <summary>
    /// Gil changed hands in a trade: positive when you received it, negative when you paid it, and the trade partner (null if Stripher
    /// couldn't find them). Runs on the main thread.
    /// </summary>
    public event Action<long, IPlayerCharacter?>? TradeGil;

    /// <summary> The trade partner's entity id, noted while the trade window is open (0.4.0, for consent policies). </summary>
    private uint _partner;

    private readonly IObjectTable _objects;

    public GilWatcher(IFramework framework, ICondition condition, IClientState clientState, IObjectTable objects, IPluginLog log)
    {
        _objects     = objects;
        _framework   = framework;
        _condition   = condition;
        _clientState = clientState;
        _log         = log;
        _framework.Update += OnUpdate;
    }

    public void Dispose()
        => _framework.Update -= OnUpdate;

    /// <summary> The game keeps the trade partner's entity id while a trade is open. </summary>
    private static uint TradePartner()
    {
        var inv = InventoryManager.Instance();
        return inv == null ? 0 : inv->TradePartnerEntityId;
    }

    private static long? CurrentGil()
    {
        var inv = InventoryManager.Instance();
        return inv == null ? null : inv->GetGil();
    }

    private void OnUpdate(IFramework framework)
    {
        try
        {
            Tick();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Stripher gil watcher failed.");
            _gilAtOpen = null;
        }
    }

    private void Tick()
    {
        if (!_clientState.IsLoggedIn)
        {
            _gilAtOpen = null;
            return;
        }

        var open = _condition[ConditionFlag.TradeOpen];
        if (_gilAtOpen == null)
        {
            if (!open)
                return;

            _gilAtOpen = CurrentGil();
            _closedAt  = null;
            _partner   = TradePartner();
            return;
        }

        if (CurrentGil() is { } now && now != _gilAtOpen.Value)
        {
            var delta = now - _gilAtOpen.Value;
            _gilAtOpen = null;
            var partner = _partner != 0 ? _objects.SearchByEntityId(_partner) as IPlayerCharacter : null;
            _log.Information($"Trade: {(delta > 0 ? "received" : "paid")} {Math.Abs(delta):N0} gil{(partner != null ? $" with {partner.Name}" : string.Empty)}.");
            TradeGil?.Invoke(delta, partner);
            return;
        }

        if (open)
        {
            if (TradePartner() is var id and not 0)
                _partner = id;
            _closedAt = null;
            return;
        }

        _closedAt ??= DateTime.UtcNow;
        if ((DateTime.UtcNow - _closedAt.Value).TotalSeconds >= GraceSeconds)
            _gilAtOpen = null;
    }
}
