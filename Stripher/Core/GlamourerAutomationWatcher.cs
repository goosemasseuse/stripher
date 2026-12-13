using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using Newtonsoft.Json.Linq;

namespace Stripher.Core;

/// <summary>
/// Finds out which design of your character's enabled Glamourer automation set is on top, and switches to the strip template
/// linked to that design.
/// <para>
/// Glamourer has no IPC for automation sets (Glamourer.Api/IpcSubscribers has Designs, Items, PluginState and State only), so this
/// reads Glamourer's own save file, pluginConfigs/Glamourer/automation.json (Glamourer/Services/FilenameService.cs, AutomationFile),
/// read-only. The format comes from Glamourer/Automation/AutoDesignSet.cs (Serialize) and AutoDesignManager.cs (LoadV1,
/// UpdateEnabled), Glamourer/Automation/AutoDesign.cs (one design row: "Design", "Type", "Conditions") and
/// Penumbra.GameData/Actors/ActorIdentifierJson.cs for the "Identifier" objects. If the format ever changes,
/// this finds no sets and template switching simply stays manual.
/// </para>
/// </summary>
public sealed class GlamourerAutomationWatcher : IDisposable
{
    // Glamourer writes automation.json 10 seconds after the last automation change (Glamourer's AutoDesignManager.Save calls
    // SaveService.DelaySave, whose standard delay is 10 seconds in release builds: OtterGui Classes/SaveService.cs, StandardDelay), so
    // that's the soonest a change can be seen. Checking the file's time stamp is cheap, so it's checked 4 times a second to add as
    // little as possible on top (0.3.0; it was every 2 seconds).
    private const double PollSeconds     = 0.25;
    private const double FastPollSeconds = 0.25;

    /// <summary> Set by the plugin: true while Stripher waits for Glamourer to save automation.json, so the file is checked more often. </summary>
    public Func<bool>? FastPoll { get; set; }

    /// <summary> Goes up by one each time Glamourer's automation file has been read again (after the template check that follows it). </summary>
    public int ReloadCount { get; private set; }

    /// <summary> Penumbra.GameData WorldId.AnyWorld: a set for "this name on any world". </summary>
    private const ushort AnyWorld = ushort.MaxValue;

    private readonly Configuration _config;
    private readonly IFramework    _framework;
    private readonly IObjectTable  _objects;
    private readonly IChatGui      _chat;
    private readonly IDataManager  _data;
    private readonly IPluginLog    _log;
    private readonly Func<bool>    _sessionActive;

    private List<AutomationSet> _sets = [];
    private DateTime _lastPoll  = DateTime.MinValue;
    private DateTime _fileStamp = DateTime.MinValue;
    private string?  _playerKey;
    private string?  _lastSeenKey;
    private bool     _needsEvaluation = true;

    public string FilePath { get; }

    /// <summary> Whether Glamourer's automation file exists and could be read. </summary>
    public bool FileReadable { get; private set; }

    /// <summary> Names of all automation sets, in Glamourer's order, without duplicates. </summary>
    public IReadOnlyList<string> SetNames { get; private set; } = [];

    /// <summary> The automation set Glamourer has enabled for your character right now, or null. </summary>
    public string? EnabledSetName { get; private set; }

    /// <summary> The design ids of the enabled set's rows that are on right now (first checkbox ticked, job/gearset matches), top first. </summary>
    public IReadOnlyList<string> EnabledDesigns { get; private set; } = [];

    /// <summary> The design ids in a set, in Glamourer's order, without duplicates. Empty if the set is unknown. </summary>
    public IReadOnlyList<string> DesignsIn(string setName)
        => _sets.FirstOrDefault(s => s.Name == setName) is { } set ? set.Rows.Select(r => r.Design).Distinct().ToList() : [];

    public GlamourerAutomationWatcher(Configuration config, IDalamudPluginInterface pi, IFramework framework, IObjectTable objects,
        IChatGui chat, IDataManager data, IPluginLog log, Func<bool> sessionActive)
    {
        _data          = data;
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
        if ((DateTime.UtcNow - _lastPoll).TotalSeconds < (FastPoll?.Invoke() == true ? FastPollSeconds : PollSeconds))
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
        var reloaded = ReloadIfChanged();
        try
        {
            Evaluate();
        }
        finally
        {
            // Counted after the template check, so anyone waiting on a reload sees the switch already made.
            if (reloaded)
                ++ReloadCount;
        }
    }

    private void Evaluate()
    {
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

        var set = FindEnabledSet(name, world);
        EnabledSetName = set?.Name;
        EnabledDesigns = set == null ? [] : set.Rows.Where(r => r.Type != 0 && ConditionMet(r, player.ClassJob.RowId)).Select(r => r.Design).ToList();

        // The top enabled design that any template links to decides; Glamourer gives the top row priority too (DesignMerger.Merge).
        string? linkedDesign = null;
        StripTemplate? template = null;
        if (set != null)
            foreach (var design in EnabledDesigns)
            {
                template = _config.Templates.FirstOrDefault(t => t.AutomationLinks.Any(l => l.Is(set.Name, design)));
                if (template == null)
                    continue;

                linkedDesign = design;
                break;
            }

        var seenKey = template == null ? null : $"{set!.Name}|{linkedDesign}|{template.Id}";
        if (!_needsEvaluation && seenKey == _lastSeenKey)
            return;

        _needsEvaluation = false;
        _lastSeenKey     = seenKey;
        if (template != null)
            SwitchTo(template, set!.Name, linkedDesign!);
    }

    private void SwitchTo(StripTemplate template, string setName, string design)
    {
        if (!_config.FollowGlamourerAutomation || template.Id == _config.ActiveTemplateId)
            return;

        _config.ActiveTemplateId = template.Id;
        _config.Save();
        var designName = DesignName(design);
        _log.Information($"Glamourer automation '{setName}' has '{designName}' on top; switched to strip template '{template.Name}'.");
        _chat.Print($"[Stripher] Glamourer automation \"{setName}\" is using \"{designName}\", so Stripher now uses the strip template \"{template.Name}\"."
          + (_sessionActive() ? " It takes over when stripping next starts over (new outfit or next fight)." : string.Empty));
    }

    // ---------------------------------------------------------------- design names

    private Dictionary<Guid, string> _designNames = [];
    private DateTime _designNamesFetched = DateTime.MinValue;

    /// <summary> Set by the plugin: Glamourer's design list (GUID to name), or null if Glamourer is not available. </summary>
    public Func<Dictionary<Guid, string>?>? DesignListSource { get; set; }

    /// <summary> A design's name for display. Special entries are the ones in Glamourer/Designs/Special (SerializedName). </summary>
    public string DesignName(string design)
    {
        switch (design)
        {
            case "//Revert":         return "Revert (game state)";
            case "//Random":         return "Random design";
            case "//QuickSelection": return "Quick Design Bar selection";
        }

        if ((DateTime.UtcNow - _designNamesFetched).TotalSeconds > 10)
        {
            _designNamesFetched = DateTime.UtcNow;
            try
            {
                _designNames = DesignListSource?.Invoke() ?? _designNames;
            }
            catch (Exception ex)
            {
                _log.Debug($"Could not get Glamourer's design list: {ex.Message}");
            }
        }

        return Guid.TryParse(design, out var id) && _designNames.TryGetValue(id, out var name) ? name : $"Unknown design ({design})";
    }

    // ---------------------------------------------------------------- conditions

    /// <summary>
    /// A row's job or gearset condition, as in Glamourer/Designs/DesignConditions.cs (Match): no "Conditions" means always,
    /// "Gearset" compares with the current gearset (AutoDesignApplier.CheckGearset), "JobGroup" is a ClassJobCategory row that must
    /// contain your job (Penumbra.GameData/Structs/JobGroup.cs reads the category's bool column at RowOffset + 4 + job id).
    /// </summary>
    private unsafe bool ConditionMet(DesignRow row, uint job)
    {
        if (row.Gearset >= 0)
        {
            var module = RaptureGearsetModule.Instance();
            return module != null && module->CurrentGearsetIndex == row.Gearset;
        }

        if (row.JobGroup <= 0)
            return true;

        if (!_data.GetExcelSheet<ClassJobCategory>().TryGetRow((uint)row.JobGroup, out var category))
            return false;

        return category.ExcelPage.ReadBool(category.RowOffset + 4 + job);
    }

    /// <summary> Reads the file again if it changed. Returns whether it was read. </summary>
    private bool ReloadIfChanged()
    {
        if (!File.Exists(FilePath))
        {
            FileReadable = false;
            _sets        = [];
            SetNames     = [];
            _fileStamp   = DateTime.MinValue;
            return false;
        }

        var stamp = File.GetLastWriteTimeUtc(FilePath);
        if (stamp == _fileStamp)
            return false;

        try
        {
            // Glamourer may be writing the file right now, so share everything and retry on the next poll if it fails.
            using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            _sets        = Parse(JObject.Parse(reader.ReadToEnd()));
            SetNames     = _sets.Select(s => s.Name).Distinct().ToList();
            FileReadable = true;
            _fileStamp   = stamp;
            return true;
        }
        catch (Exception ex)
        {
            _log.Debug($"Could not read Glamourer's automation.json yet: {ex.Message}");
            return false;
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
            if (token["Designs"] is JArray designs)
                foreach (var d in designs.OfType<JObject>())
                {
                    var design = d["Design"]?.Value<string>();
                    if (string.IsNullOrEmpty(design))
                        continue;

                    var conditions = d["Conditions"] as JObject;
                    set.Rows.Add(new DesignRow(design, d["Type"]?.Value<int>() ?? 0,
                        conditions?["JobGroup"]?.Value<int>() ?? -1, conditions?["Gearset"]?.Value<short>() ?? (short)-1));
                }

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
        public readonly List<DesignRow> Rows = [];
    }

    /// <summary> One design row of an automation set. Type 0 means none of its application boxes are ticked: it applies nothing. </summary>
    private readonly record struct DesignRow(string Design, int Type, int JobGroup, short Gearset);
}
