using System;
using Dalamud.Plugin.Services;
using Newtonsoft.Json.Linq;
using Stripher.Ipc;

namespace Stripher.Core;

/// <summary>
/// Live preview for a Replace stage's standard dye dropdown. While the dropdown is open, the stage's item is on your character with
/// the dye under the mouse (or the stage's own dyes when the mouse is on no dye). When the dropdown closes, the slot goes back the
/// way it was: the item, its dyes and its advanced dyes. Only that one slot is put back.
/// </summary>
/// <remarks>
/// The dropdown calls <see cref="KeepAlive"/> every frame it is open; <see cref="EndFrame"/> runs after every frame's drawing and ends
/// the preview when the dropdown wasn't drawn, so it also ends when the dropdown closes because of a click elsewhere, a tab change,
/// or the settings window closing or collapsing. Glamourer reloads the slot's model for every dye change, so a dye is only put on
/// after the mouse has rested on it for <see cref="ApplyDelayMs"/>, not for every dye the mouse passes over.
/// </remarks>
public sealed class StandardDyePreview : IDisposable
{
    private const long ApplyDelayMs = 90;

    private readonly GlamourerIpc  _glamourer;
    private readonly IObjectTable  _objects;
    private readonly IClientState  _clientState;
    private readonly IChatGui      _chat;
    private readonly IPluginLog    _log;
    private readonly Func<bool>    _blocked;

    private int       _objectIndex;
    private SlotValue _before;
    private ulong     _item;
    private JObject?  _dyesBefore;
    private bool      _alive;

    // What is on the character now, what should be, and since when that has been wanted.
    private (byte, byte) _shown;
    private (byte, byte) _wanted;
    private long         _wantedSince;

    public StripChange? Stage { get; private set; }
    public ManagedSlot Slot { get; private set; }

    /// <summary> Which dye channel's dropdown is open: 1 or 2. </summary>
    public int Channel { get; private set; }

    public bool Active
        => Stage != null;

    /// <param name="blocked"> True while no preview may start: a strip session is running, or advanced dyes are being edited. </param>
    public StandardDyePreview(GlamourerIpc glamourer, IObjectTable objects, IClientState clientState, IChatGui chat, IPluginLog log,
        Func<bool> blocked)
    {
        _glamourer   = glamourer;
        _objects     = objects;
        _clientState = clientState;
        _chat        = chat;
        _log         = log;
        _blocked     = blocked;
        _clientState.Logout += OnLogout;
    }

    public void Dispose()
    {
        _clientState.Logout -= OnLogout;
        End();
    }

    private void OnLogout(int type, int code)
        => Stage = null;

    /// <summary> Whether this stage's dropdown for this channel is the one being previewed. </summary>
    public bool IsFor(StripChange stage, int channel)
        => Active && ReferenceEquals(Stage, stage) && Channel == channel;

    /// <summary> Start previewing when a dye dropdown opens. Does nothing (and returns false) when a preview isn't possible. </summary>
    public bool Start(ManagedSlot slot, StripChange stage, int channel)
    {
        End();
        if (_blocked() || !_glamourer.IsAvailable || _objects.LocalPlayer is not { } player)
            return false;

        var idx = player.ObjectIndex;
        var (ec, state) = _glamourer.GetState(idx, 0);
        if (ec != GlamourerEc.Success || AppearanceSnapshot.FromGlamourerState(state)?.Get(slot.JsonKey()) is not { } before)
            return false;

        _objectIndex = idx;
        _before      = before;
        // 0.6.0: a change that doesn't pick its own item dyes the one the Strip Order has in the slot by then, or the one you wear.
        _item        = stage.ShownItemId != 0 ? stage.ShownItemId : before.ItemId;
        if (_item == 0)
            return false;
        _dyesBefore  = AdvancedDyes.Filter(AdvancedDyes.MaterialsOf(state), k => AdvancedDyes.IsForSlot(k, slot));
        Stage        = stage;
        Slot         = slot;
        Channel      = channel;
        _alive       = true;
        _shown       = (0, 0);
        _wanted      = (stage.Stain1, stage.Stain2);
        _wantedSince = 0;

        // The stage's own look first: its item, dyes and advanced dyes.
        if (!Apply(_wanted, withStageDyes: true))
        {
            End();
            return false;
        }

        return true;
    }

    /// <summary> Called every frame the dropdown is open, with the dye under the mouse, or null when the mouse is on no dye. </summary>
    public void KeepAlive(byte? hovered)
    {
        if (Stage is not { } stage)
            return;

        _alive = true;
        var wanted = hovered is { } h
            ? Channel == 1 ? (h, stage.Stain2) : (stage.Stain1, h)
            : (stage.Stain1, stage.Stain2);
        if (wanted != _wanted)
        {
            _wanted      = wanted;
            _wantedSince = Environment.TickCount64;
        }

        if (_wanted != _shown && Environment.TickCount64 - _wantedSince >= ApplyDelayMs)
            Apply(_wanted, withStageDyes: _wanted == (stage.Stain1, stage.Stain2));
    }

    /// <summary> After all windows are drawn: ends the preview if its dropdown wasn't drawn this frame. </summary>
    public void EndFrame()
    {
        if (!Active)
            return;

        if (!_alive)
            End();
        _alive = false;
    }

    private bool Apply((byte, byte) stains, bool withStageDyes)
    {
        if (Stage is not { } stage)
            return false;

        try
        {
            var r = _glamourer.SetItem(_objectIndex, (byte)Slot, _item, stains.Item1, stains.Item2, 0, GlamourerIpc.FlagOnce);
            if (r is not (GlamourerEc.Success or GlamourerEc.NothingDone))
            {
                _log.Debug($"Dye preview: Glamourer refused the item ({r}).");
                return false;
            }

            _shown = stains;

            // A different dye drops the slot's advanced dyes in Glamourer (Interop/Material/MaterialManager.cs, UpdateMaterialValues),
            // so the stage's advanced dyes are only shown with the stage's own dyes. Picking another dye replaces them anyway.
            var wanted = withStageDyes ? stage.AdvancedDyes : null;
            var d      = AdvancedDyes.Set(_glamourer, _objectIndex, 0, k => AdvancedDyes.IsForSlot(k, Slot), wanted);
            if (d is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                _log.Debug($"Dye preview: could not set the advanced dyes ({d}).");
            return true;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Dye preview failed.");
            return false;
        }
    }

    /// <summary> Stop previewing and put the slot back: the item and dyes you wore, then the advanced dyes it had. </summary>
    public void End()
    {
        if (Stage == null)
            return;

        var slot = Slot;
        Stage = null;
        try
        {
            if (_objects.LocalPlayer is not { } player || player.ObjectIndex != _objectIndex)
                return;

            var r = _glamourer.SetItem(_objectIndex, (byte)slot, _before.ItemId, _before.Stain1, _before.Stain2, 0, GlamourerIpc.FlagOnce);
            if (r is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                _chat.Print($"[Stripher] Couldn't put your {slot.DisplayName()} back ({r}). Glamourer's revert button can fix it.");

            var d = AdvancedDyes.Set(_glamourer, _objectIndex, 0, k => AdvancedDyes.IsForSlot(k, slot), _dyesBefore);
            if (d is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                _log.Warning($"Dye preview: could not put the advanced dyes back: {d}.");
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Dye preview failed to end cleanly.");
            _chat.Print("[Stripher] Couldn't fully put your outfit back; see /xllog. Glamourer's revert button can fix it.");
        }
    }
}
