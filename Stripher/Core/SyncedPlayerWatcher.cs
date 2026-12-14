using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace Stripher.Core;

/// <summary>
/// Optional safety net (Advanced tab, off by default): goes into panic mode as soon as a player synced through Lightless, PlayerSync
/// or Snowcloak shows up near you.
///
/// Each of those sync plugins publishes "&lt;prefix&gt;.GetHandledAddresses", a Func returning List&lt;nint&gt;: the game object addresses
/// of the paired players it is applying mods to right now, which are the paired players loaded around you. Your own character is
/// left out (it only lists handlers that are not "owned objects"). Checked in their source:
/// - PlayerSync: universalconquistador/MareSynchronosClient, PlayerSync/Interop/Ipc/IpcProvider.cs ("PlayerSync.GetHandledAddresses").
///   It returns an empty list when called off the framework thread, so this class only calls it from IFramework.Update.
/// - Snowcloak: Eauldane/SnowcloakClient, Snowcloak/Interop/Ipc/IpcProvider.cs ("Snowcloak.GetHandledAddresses").
/// - Lightless: LightlessClient, LightlessSync/Interop/Ipc/IpcProvider.cs ("LightlessSync.GetHandledAddresses"; handlers that are not
///   player related, i.e. not your own character, pet or minion).
/// A plugin that is not installed (or still starting) throws IpcNotReadyError; it is simply treated as seeing nobody.
/// </summary>
public sealed class SyncedPlayerWatcher : IDisposable
{
    private static readonly (string Name, string Label)[] Sources =
    [
        ("Lightless", "LightlessSync.GetHandledAddresses"),
        ("PlayerSync", "PlayerSync.GetHandledAddresses"),
        ("Snowcloak", "Snowcloak.GetHandledAddresses"),
    ];

    private const double CheckIntervalSeconds = 1;

    private readonly Configuration        _config;
    private readonly StripController      _controller;
    private readonly IFramework           _framework;
    private readonly IObjectTable         _objects;
    private readonly IClientState         _clientState;
    private readonly INotificationManager _notifications;
    private readonly IPluginLog           _log;

    private readonly (string Name, ICallGateSubscriber<List<nint>> Ipc)[] _sources;

    /// <summary> Synced players seen at the last check, so only a newly arrived one triggers the panic. </summary>
    private HashSet<nint> _seen = [];

    private DateTime _nextCheck = DateTime.MinValue;

    /// <summary> Which sync plugins answered at the last check (for the Advanced tab). </summary>
    public IReadOnlyList<string> Responding { get; private set; } = [];

    /// <summary> The synced players around you at the last check (0.4.0: for consent policies that count only synced players). </summary>
    public IReadOnlyCollection<nint> SyncedAddresses
        => _seen;

    /// <summary> Set by the plugin: whether something else needs the synced players (a consent policy), so they're checked without the panic option. </summary>
    public Func<bool>? NeededElsewhere { get; set; }

    /// <summary> How many synced players were around at the last check. </summary>
    public int SyncedPlayersNearby
        => _seen.Count;

    public SyncedPlayerWatcher(Configuration config, StripController controller, IDalamudPluginInterface pi, IFramework framework,
        IObjectTable objects, IClientState clientState, INotificationManager notifications, IPluginLog log)
    {
        _config        = config;
        _controller    = controller;
        _framework     = framework;
        _objects       = objects;
        _clientState   = clientState;
        _notifications = notifications;
        _log           = log;
        _sources       = Sources.Select(s => (s.Name, pi.GetIpcSubscriber<List<nint>>(s.Label))).ToArray();
        _framework.Update += OnUpdate;
    }

    public void Dispose()
        => _framework.Update -= OnUpdate;

    private void OnUpdate(IFramework framework)
    {
        try
        {
            Tick();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Synced player check failed.");
        }
    }

    private void Tick()
    {
        var needed = _config.PanicOnSyncedPlayer || NeededElsewhere?.Invoke() == true;
        if (!needed || !_clientState.IsLoggedIn || _objects.LocalPlayer is not { } self)
        {
            _seen      = [];
            Responding = [];
            return;
        }

        var now = DateTime.UtcNow;
        if (now < _nextCheck)
            return;

        _nextCheck = now.AddSeconds(CheckIntervalSeconds);

        // Only real players around you count: IObjectTable.PlayerObjects is the player characters in object table slots 0-199.
        // Sync plugins also list GPose actors and characters you load saved character data onto (Lightless
        // Services/CharaData/CharaDataCharacterHandler.cs creates such handlers too); those live in slots 200 and up, so they are left out.
        var players = new Dictionary<nint, string>();
        foreach (var p in _objects.PlayerObjects)
            if (p.Address != nint.Zero && p.Address != self.Address)
                players.TryAdd(p.Address, p.Name.TextValue is { Length: > 0 } n ? n : "A synced player");

        var current    = new Dictionary<nint, string>();
        var responding = new List<string>();
        foreach (var (name, ipc) in _sources)
        {
            List<nint>? addresses;
            try
            {
                addresses = ipc.InvokeFunc();
            }
            catch
            {
                // Not installed, not started yet, or turned off.
                continue;
            }

            responding.Add(name);
            foreach (var address in addresses ?? [])
                if (players.ContainsKey(address))
                    current.TryAdd(address, name);
        }

        Responding = responding;
        var arrived = current.Keys.Where(a => !_seen.Contains(a)).ToList();
        _seen = current.Keys.ToHashSet();

        // Only a synced player who was not there at the last check triggers it. So after /stripher resume, the people already
        // around you don't put you straight back into panic; the next one who arrives does.
        if (arrived.Count == 0 || !_config.PanicOnSyncedPlayer || !_config.Enabled || _config.Panicked)
            return;

        var who = arrived.Select(a => $"{players[a]} ({current[a]})").ToList();
        _log.Information($"Synced player(s) sighted: {string.Join(", ", who)}. Going into panic mode.");
        _controller.CommandPanic($"Synced player sighted: {string.Join(", ", who)}! Stripher is now in PANIC mode. Type /stripher resume to re-arm.");
        _notifications.AddNotification(new Notification
        {
            Title           = "Stripher: synced player sighted!",
            Content         = $"{string.Join(", ", who)} can see you. Stripher redressed you and is now in PANIC mode.\n/stripher resume re-arms it.",
            Type            = NotificationType.Warning,
            Minimized       = false,
            InitialDuration = TimeSpan.FromSeconds(10),
        });
    }
}
