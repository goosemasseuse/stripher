using System;
using Dalamud.Plugin.Services;
using Newtonsoft.Json.Linq;
using Stripher.Ipc;

namespace Stripher.Core;

/// <summary>
/// Editing one Replace stage's advanced dyes in Glamourer's own Advanced Dyes panel. While it runs, the stage's item (with its dyes
/// and advanced dyes) is on your character, and Glamourer's window is open on you. Save copies that slot's advanced dyes from
/// Glamourer into the stage. Either way, ending puts the slot back the way it was: the item, its dyes and its advanced dyes.
/// Only that one slot is put back; anything else changed in Glamourer meanwhile stays.
/// </summary>
public sealed class AdvancedDyePreview : IDisposable
{
    private readonly GlamourerIpc  _glamourer;
    private readonly IObjectTable  _objects;
    private readonly IClientState  _clientState;
    private readonly IChatGui      _chat;
    private readonly IPluginLog    _log;
    private readonly Func<bool>    _sessionActive;

    private int        _objectIndex;
    private SlotValue  _before;
    private ulong      _item;
    private JObject?   _dyesBefore;
    private bool       _swapped;
    private bool       _closeGlamourer;

    public StripChange? Stage { get; private set; }

    /// <summary> The item being dyed: the change's own, or the one in the slot at that point. </summary>
    public ulong ItemId
        => _item;
    public ManagedSlot Slot { get; private set; }

    /// <summary> Whether Glamourer's window could be opened on you (older Glamourer versions can't do it over IPC). </summary>
    public bool GlamourerOpened { get; private set; }

    public bool Active
        => Stage != null;

    public AdvancedDyePreview(GlamourerIpc glamourer, IObjectTable objects, IClientState clientState, IChatGui chat, IPluginLog log,
        Func<bool> sessionActive)
    {
        _glamourer     = glamourer;
        _objects       = objects;
        _clientState   = clientState;
        _chat          = chat;
        _log           = log;
        _sessionActive = sessionActive;
        _clientState.Logout += OnLogout;
    }

    public void Dispose()
    {
        _clientState.Logout -= OnLogout;
        End(save: false);
    }

    private void OnLogout(int type, int code)
    {
        // The character is gone, so there is nothing to put back.
        Stage = null;
    }

    /// <summary> Start editing. Returns why it can't, or null when it started. </summary>
    /// <param name="glamourerWasOpen"> Whether Glamourer's window was already open. If it wasn't, ending closes it again. </param>
    public string? Start(ManagedSlot slot, StripChange stage, bool glamourerWasOpen)
    {
        if (Active)
            End(save: false);

        if (!_glamourer.IsAvailable)
            return "Glamourer is not available.";
        if (_objects.LocalPlayer is not { } player)
            return "You need to be logged in.";
        if (_sessionActive())
            return "A strip session is running. Redress first (/stripher redress), then try again.";

        var idx = player.ObjectIndex;
        var (ec, state) = _glamourer.GetState(idx, 0);
        var snapshot = AppearanceSnapshot.FromGlamourerState(state);
        if (ec != GlamourerEc.Success || snapshot?.Get(slot.JsonKey()) is not { } before)
            return $"Couldn't read your appearance from Glamourer ({ec}).";

        _objectIndex = idx;
        _before      = before;
        _dyesBefore  = AdvancedDyes.Filter(AdvancedDyes.MaterialsOf(state), k => AdvancedDyes.IsForSlot(k, slot));
        // 0.6.0: a change that doesn't pick its own item dyes the one the Strip Order has in the slot by then, or the one you wear.
        _item        = stage.ShownItemId != 0 ? stage.ShownItemId : before.ItemId;
        _swapped     = before.ItemId != _item || before.Stain1 != stage.Stain1 || before.Stain2 != stage.Stain2;
        Stage        = stage;
        Slot         = slot;

        try
        {
            // Wear the stage's item with its dyes, then its advanced dyes (after the item, which drops the slot's old ones).
            if (_swapped)
            {
                var r = _glamourer.SetItem(idx, (byte)slot, _item, stage.Stain1, stage.Stain2, 0, GlamourerIpc.FlagOnce);
                if (r != GlamourerEc.Success)
                {
                    Stage = null;
                    return $"Glamourer refused to put the item on: {r}.";
                }
            }

            var d = AdvancedDyes.Set(_glamourer, idx, 0, k => AdvancedDyes.IsForSlot(k, slot), stage.AdvancedDyes);
            if (d is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                _log.Warning($"Could not show the stage's advanced dyes: {d}.");
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Advanced dye preview failed to start.");
            End(save: false);
            return "Something went wrong; see /xllog.";
        }

        GlamourerOpened = _glamourer.OpenActor(idx);
        _closeGlamourer = GlamourerOpened && !glamourerWasOpen;
        return null;
    }

    /// <summary>
    /// Remove the slot's advanced dyes on your character while editing (Ctrl + right-click on the palette button), so Glamourer's panel
    /// shows the item without them. Saving afterwards saves none, unless new ones are made in Glamourer first.
    /// </summary>
    public GlamourerEc ClearLive()
    {
        if (!Active)
            return GlamourerEc.NothingDone;

        var slot = Slot;
        return AdvancedDyes.Set(_glamourer, _objectIndex, 0, k => AdvancedDyes.IsForSlot(k, slot), null);
    }

    /// <summary> The item in that slot right now, or null if Glamourer can't say. </summary>
    public SlotValue? CurrentItem()
        => Active ? CurrentItem(Slot) : null;

    /// <summary> Stop editing. With save, the slot's advanced dyes in Glamourer go into the stage first. Then the slot is put back. </summary>
    /// <returns> With save: how many advanced dye rows were saved, or -1 if they couldn't be read. </returns>
    public int End(bool save)
    {
        if (Stage is not { } stage)
            return 0;

        var slot  = Slot;
        var saved = 0;
        Stage = null;

        // Glamourer's window goes away again if Stripher opened it (its Advanced Dyes panel is part of that window).
        if (_closeGlamourer)
            _glamourer.CloseMainWindow();
        _closeGlamourer = false;
        try
        {
            if (save)
            {
                var (ec, state) = _glamourer.GetState(_objectIndex, 0);
                if (ec == GlamourerEc.Success && state != null)
                {
                    stage.AdvancedDyes = AdvancedDyes.Filter(AdvancedDyes.MaterialsOf(state), k => AdvancedDyes.IsForSlot(k, slot));
                    saved              = AdvancedDyes.Count(stage.AdvancedDyes);
                }
                else
                {
                    saved = -1;
                    Print($"Couldn't read the advanced dyes from Glamourer ({ec}); the change keeps its old ones.");
                }
            }

            if (_objects.LocalPlayer is not { } player || player.ObjectIndex != _objectIndex)
                return saved;

            // Put the slot back: the item and dyes you wore, then the advanced dyes it had.
            var now = CurrentItem(slot);
            if (_swapped || now != _before)
            {
                var r = _glamourer.SetItem(_objectIndex, (byte)slot, _before.ItemId, _before.Stain1, _before.Stain2, 0, GlamourerIpc.FlagOnce);
                if (r is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                    Print($"Couldn't put your {slot.DisplayName()} back ({r}). Glamourer's revert button can fix it.");
            }

            var d = AdvancedDyes.Set(_glamourer, _objectIndex, 0, k => AdvancedDyes.IsForSlot(k, slot), _dyesBefore);
            if (d is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                _log.Warning($"Could not put the advanced dyes back: {d}.");
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Advanced dye preview failed to end cleanly.");
            Print("Couldn't fully put your outfit back; see /xllog. Glamourer's revert button can fix it.");
        }

        return saved;
    }

    private SlotValue? CurrentItem(ManagedSlot slot)
    {
        var (ec, state) = _glamourer.GetState(_objectIndex, 0);
        return ec == GlamourerEc.Success ? AppearanceSnapshot.FromGlamourerState(state)?.Get(slot.JsonKey()) : null;
    }

    private void Print(string message)
        => _chat.Print($"[Stripher] {message}");
}
