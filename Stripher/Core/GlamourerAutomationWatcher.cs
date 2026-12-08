using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Newtonsoft.Json.Linq;

namespace Stripher.Core;

/// <summary>
/// Finds out which Glamourer automation set is enabled for your character, and switches to the strip template linked to it.
/// <para>
/// Glamourer has no IPC for automation sets (Glamourer.Api/IpcSubscribers has Designs, Items, PluginState and State only), so this
/// reads Glamourer's own save file, pluginConfigs/Glamourer/automation.json (Glamourer/Services/FilenameService.cs, AutomationFile),
/// read-only. The format comes from Glamourer/Automation/AutoDesignSet.cs (Serialize) and AutoDesignManager.cs (LoadV1,
/// UpdateEnabled), and Penumbra.GameData/Actors/ActorIdentifierJson.cs for the "Identifier" objects. If the format ever changes,
/// this finds no sets and template switching simply stays manual.
/// </para>
/// </summary>
public sealed class GlamourerAutomationWatcher : IDisposable
{
    private const double PollSeconds = 2;

    /// <summary> Penumbra.GameData WorldId.AnyWorld: a set for "this name on any world". </summary>
    private const ushort AnyWorld = ushort.MaxValue;

    private readonly Configuration _config;
    private readonly IFramework    _framework;
    private readonly IObjectTable  _objects;
    private readonly IChatGui      _chat;
    private readonly IPluginLog    _log;
    private readonly Func<bool>    _sessionActive;

    private List<AutomationSet> _sets = [];
    private DateTime _lastPoll  = DateTime.MinValue;
    private DateTime _fileStamp = DateTime.MinValue;
    private string?  _playerKey;
    private string?  _lastSeenEnabled;
    private bool     _needsEvaluation = true;

    public string FilePath { get; }

    /// <summary> Whether Glamourer's automation file exists and could be read. </summary>
    public bool FileReadable { get; private set; }

    /// <summary> Names of all automation sets, in Glamourer's order, without duplicates. </summary>
    public IReadOnlyList<string> SetNames { get; private set; } = [];

    /// <summary> The automation set Glamourer has enabled for your character right now, or null. </summary>
    public string? EnabledSetName { get; private set; }

    public GlamourerAutomationWatcher(Configuration config, IDalamudPluginInterface pi, IFramework framework, IObjectTable objects,
        IChatGui chat, IPluginLog log, Func<bool> sessionActive)
    {
        _config        = config;
        _framework     = framework;
        _objects       = objects;
        _chat          = chat;
        _log           = log;
        _sessionActive = sessionActive;

        // Dalamud gives every plugin pluginConfigs/<InternalName>; Glamourer's InternalName is "Glamourer".
        var configRoot = pi.ConfigDirectory.Parent?.FullName ?? pi.ConfigDirectory.FullName;
        FilePath = Path.Combine(configRoot, "Glamourer", "automation.json");

        _framework.Update += OnUpdate;
    }

    public void Dispose()
        => _framework.Update -= OnUpdate;

    /// <summary> Look at the enabled set again on the next poll, even if it did not change (for example after a new link was added). </summary>
    public void Reevaluate()
    {
        _needsEvaluation = true;
        _lastPoll        = DateTime.MinValue;
    }

    private void OnUpdate(IFramework framework)
    {
        if ((DateTime.UtcNow - _lastPoll).TotalSeconds < PollSeconds)
            return;

        _lastPoll = DateTime.UtcNow;
        try
        {
            Poll();
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Could not check Glamourer automation.");
        }
    }

    private void Poll()
    {
        ReloadIfChanged();

        var player = _objects.LocalPlayer;
        if (player == null)
        {
            EnabledSetName = null;
            return;
        }

        var name  = player.Name.TextValue;
        var world = (ushort)player.HomeWorld.RowId;
        var key   = $"{name}@{world}";
        if (key != _playerKey)
        {
            // New login or character: always apply the link for the enabled set once.
            _playerKey       = key;
            _needsEvaluation = true;
        }

        EnabledSetName = FindEnabledSet(name, world)?.Name;
        if (!_needsEvaluation && EnabledSetName == _lastSeenEnabled)
            return;

        _needsEvaluation = false;
        _lastSeenEnabled = EnabledSetName;
        if (EnabledSetName != null)
            SwitchTo(EnabledSetName);
    }

    private void SwitchTo(string setName)
    {
        if (!_config.FollowGlamourerAutomation)
            return;

        // The first linked template in the list wins.
        var template = _config.Templates.FirstOrDefault(t => t.LinkedAutomations.Contains(setName));
        if (template == null || template.Id == _config.ActiveTemplateId)
            return;

        _config.ActiveTemplateId = template.Id;
        _config.Save();
        _log.Information($"Glamourer automation '{setName}' is enabled; switched to strip template '{template.Name}'.");
        _chat.Print($"[Stripher] Glamourer automation \"{setName}\" is on, so Stripher now uses the strip template \"{template.Name}\"."
          + (_sessionActive() ? " It takes over from your next fight." : string.Empty));
    }

    private void ReloadIfChanged()
    {
        if (!File.Exists(FilePath))
        {
            FileReadable = false;
            _sets        = [];
            SetNames     = [];
            _fileStamp   = DateTime.MinValue;
            return;
        }

        var stamp = File.GetLastWriteTimeUtc(FilePath);
        if (stamp == _fileStamp)
            return;

        try
        {
            // Glamourer may be writing the file right now, so share everything and retry on the next poll if it fails.
            using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            _sets        = Parse(JObject.Parse(reader.ReadToEnd()));
            SetNames     = _sets.Select(s => s.Name).Distinct().ToList();
            FileReadable = true;
            _fileStamp   = stamp;
        }
        catch (Exception ex)
        {
            _log.Debug($"Could not read Glamourer's automation.json yet: {ex.Message}");
        }
    }

    private static List<AutomationSet> Parse(JObject root)
    {
        var ret = new List<AutomationSet>();
        if (root["Data"] is not JArray data)
            return ret;

        foreach (var token in data.OfType<JObject>())
        {
            var name = token["Name"]?.Value<string>() ?? string.Empty;
            if (name.Length == 0)
                continue;

            var set = new AutomationSet(name, token["Enabled"]?.Value<bool>() ?? false, token["Priority"]?.Value<int>() ?? 0);
            if (token["Identifier"] is JObject primary && ParsePlayer(primary) is { } p)
                set.Primary = p;
            if (token["SecondaryIdentifiers"] is JArray secondary)
                foreach (var id in secondary.OfType<JObject>())
                    if (ParsePlayer(id) is { } sp)
                        set.Secondary.Add(sp);
            ret.Add(set);
        }

        return ret;
    }

    /// <summary> Only player identifiers matter for your own character. "Type" is written as the enum name ("Player"). </summary>
    private static (string Name, ushort World)? ParsePlayer(JObject id)
    {
        var type     = id["Type"];
        var isPlayer = type?.Type == JTokenType.String ? type.Value<string>() == "Player" : type?.Type == JTokenType.Integer && type.Value<int>() == 1;
        if (!isPlayer)
            return null;

        var name = id["PlayerName"]?.Value<string>();
        if (string.IsNullOrEmpty(name))
            return null;

        return (name, id["HomeWorld"]?.Value<ushort>() ?? AnyWorld);
    }

    /// <summary> Same order as Glamourer's AutoDesignManager.UpdateEnabled: primary identifiers first (first set wins), then
    /// secondary identifiers by descending priority. </summary>
    private AutomationSet? FindEnabledSet(string name, ushort world)
    {
        bool Matches((string Name, ushort World) id)
            => id.Name == name && (id.World == world || id.World == AnyWorld);

        var enabled = _sets.Where(s => s.Enabled).ToList();
        return enabled.FirstOrDefault(s => s.Primary is { } p && Matches(p))
            ?? enabled.OrderByDescending(s => s.Priority).FirstOrDefault(s => s.Secondary.Any(Matches));
    }

    private sealed class AutomationSet(string name, bool enabled, int priority)
    {
        public readonly string Name     = name;
        public readonly bool   Enabled  = enabled;
        public readonly int    Priority = priority;
        public (string Name, ushort World)? Primary;
        public readonly List<(string Name, ushort World)> Secondary = [];
    }
}
