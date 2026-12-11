using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace Stripher.Core;

/// <summary> One emote you can type, from the game's Emote sheet. </summary>
public sealed record EmoteInfo(uint Id, string Name, string Command, uint Icon, bool PlayerToPlayer)
{
    /// <summary> "Dote (/dote)" or "High Five (/highfive, /hifive)", as the emote dropdowns show it. </summary>
    public string Label
        => Command.Length > 0 ? $"{Name} ({Command})" : Name;
}

/// <summary>
/// The emotes from the game's Emote sheet, read once.
/// <para>
/// The game has no "player to player" emote category. Stripher counts an emote as player to player when the game has a message
/// for doing it to a target (the sheet's LogMessageTargeted, such as "You dote upon [target].") and it is a one-off motion rather than
/// a pose you stay in (EmoteMode 0). That keeps /dote, /hifive, /allsaintscharm and /throw, and leaves out /sit and /lean (no
/// targeted message) and /study (a pose you stay in, EmoteMode 82). Checked against xivapi/ffxiv-datamining csv/en/Emote.csv.
/// </para>
/// </summary>
public sealed class EmoteCatalog
{
    private readonly IDataManager _data;
    private List<EmoteInfo>? _emotes;
    private Dictionary<uint, EmoteInfo>? _byId;
    private Dictionary<uint, uint>? _canonical;

    public EmoteCatalog(IDataManager data)
        => _data = data;

    /// <summary> Every emote with a text command, sorted by name. </summary>
    public IReadOnlyList<EmoteInfo> All
    {
        get
        {
            Load();
            return _emotes!;
        }
    }

    public EmoteInfo? Get(uint id)
    {
        Load();
        return _byId!.GetValueOrDefault(id);
    }

    /// <summary>
    /// The emote row the dropdowns use for an emote the game reports. Some emotes have a second row without a text command (for
    /// example /dote has rows 146 and 147, the second one used while seated); those map to the row with the command, by name.
    /// </summary>
    public uint Canonical(uint id)
    {
        Load();
        return _canonical!.GetValueOrDefault(id, id);
    }

    private void Load()
    {
        if (_emotes != null)
            return;

        var list      = new List<EmoteInfo>();
        var canonical = new Dictionary<uint, uint>();
        var variants  = new List<(uint Id, string Name)>();
        try
        {
            foreach (var row in _data.GetExcelSheet<Emote>())
            {
                var name = row.Name.ExtractText();
                if (name.Length == 0)
                    continue;

                if (!row.TextCommand.IsValid || row.TextCommand.RowId == 0)
                {
                    variants.Add((row.RowId, name));
                    continue;
                }

                // Every way to type it, such as "/pet, /stroke" or "/highfive, /hifive". In the English data the alias is the
                // one the game's help shows first (/pet's command is /stroke, /sit's is /lounge).
                var tc  = row.TextCommand.Value;
                var cmd = string.Join(", ", new[] { tc.Alias, tc.Command, tc.ShortCommand, tc.ShortAlias }
                    .Select(c => c.ExtractText().Trim()).Where(c => c.Length > 0).Distinct());
                var targeted = row.LogMessageTargeted.RowId != 0 && row.LogMessageTargeted.IsValid
                 && row.LogMessageTargeted.Value.Text.ExtractText().Trim().Length > 0;
                var oneOff = row.EmoteMode.RowId == 0;
                // Emote icons are numbers like 246201, above 65535: 0.2.0 cut them to 16 bits and showed gear icons instead.
                list.Add(new EmoteInfo(row.RowId, name, cmd, row.Icon, targeted && oneOff));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Could not read the Emote sheet.");
        }

        // Some emotes share a name with others (three Grand Company salutes); the first row with a command wins.
        var byName = new Dictionary<string, uint>();
        foreach (var e in list)
            byName.TryAdd(e.Name, e.Id);
        foreach (var (id, name) in variants)
            if (byName.TryGetValue(name, out var main))
                canonical[id] = main;

        _byId      = list.ToDictionary(e => e.Id);
        _canonical = canonical;
        _emotes    = list.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Id).ToList();
    }
}
