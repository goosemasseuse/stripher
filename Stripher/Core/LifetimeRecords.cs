using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Newtonsoft.Json;

namespace Stripher.Core;

/// <summary> The lifetime records: four gil records, and (0.4.0) stripping records. Saved by name, so new ones go at the end. </summary>
public enum RecordKind
{
    /// <summary> Gil received in trades that a strip entry (Strip or Add to Strip Pots) counted. </summary>
    EarnedStripping,

    /// <summary> Gil received in trades that a redress entry (Redress or Add to Redress Pots) counted. </summary>
    EarnedRedressing,

    /// <summary> Gil spent (paid out) in trades that a strip entry counted. </summary>
    PaidStripping,

    /// <summary> Gil spent (paid out) in trades that a redress entry counted. </summary>
    PaidRedressing,

    /// <summary> Gear pieces taken off by Stripher (0.4.0). </summary>
    PiecesStripped,

    /// <summary> Times every piece came off (0.4.0). </summary>
    TimesFullyStripped,

    /// <summary> Deaths during a strip session (0.4.0). </summary>
    DeathsWhileStripping,

    /// <summary> Emotes done on you that an emote threshold row counted, all kinds together (0.4.0). </summary>
    EmotesReceived,
}

public static class RecordKindExtensions
{
    public static bool IsGil(this RecordKind kind)
        => kind <= RecordKind.PaidRedressing;
}

/// <summary> One character's lifetime records (gil only before 0.4.0, hence the name). </summary>
[Serializable]
public sealed class GilRecord
{
    public long PiecesStripped { get; set; }
    public long TimesFullyStripped { get; set; }
    public long DeathsWhileStripping { get; set; }

    /// <summary> Emotes received by Emote sheet row (canonical id), counted by an emote threshold row. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public Dictionary<uint, long> Emotes { get; set; } = new();

    // "Stripping" and "Redressing" keep the names the first 0.3.0 test builds saved them under (they counted paid gil too then).
    public long Stripping { get; set; }
    public long Redressing { get; set; }
    public long PaidStripping { get; set; }
    public long PaidRedressing { get; set; }

    public long this[RecordKind kind]
    {
        get => kind switch
        {
            RecordKind.EarnedStripping  => Stripping,
            RecordKind.EarnedRedressing => Redressing,
            RecordKind.PaidStripping    => PaidStripping,
            RecordKind.PaidRedressing   => PaidRedressing,
            RecordKind.PiecesStripped   => PiecesStripped,
            RecordKind.TimesFullyStripped   => TimesFullyStripped,
            RecordKind.DeathsWhileStripping => DeathsWhileStripping,
            _                               => Emotes.Values.Aggregate(0L, (a, b) => a > long.MaxValue - b ? long.MaxValue : a + b),
        };
        set
        {
            switch (kind)
            {
                case RecordKind.EarnedStripping:  Stripping      = value; break;
                case RecordKind.EarnedRedressing: Redressing     = value; break;
                case RecordKind.PaidStripping:    PaidStripping  = value; break;
                case RecordKind.PaidRedressing:   PaidRedressing = value; break;
                case RecordKind.PiecesStripped:   PiecesStripped = value; break;
                case RecordKind.TimesFullyStripped:   TimesFullyStripped   = value; break;
                case RecordKind.DeathsWhileStripping: DeathsWhileStripping = value; break;
                default:
                    // Emotes received is a sum: only resetting it (to 0) means something.
                    if (value == 0)
                        Emotes.Clear();
                    break;
            }
        }
    }

    public GilRecord Clone()
        => new()
        {
            Stripping            = Stripping,
            Redressing           = Redressing,
            PaidStripping        = PaidStripping,
            PaidRedressing       = PaidRedressing,
            PiecesStripped       = PiecesStripped,
            TimesFullyStripped   = TimesFullyStripped,
            DeathsWhileStripping = DeathsWhileStripping,
            Emotes               = new Dictionary<uint, long>(Emotes),
        };
}

/// <summary>
/// Lifetime records per character, kept apart from the settings so they survive almost anything: they're never touched by Reset to
/// Default, Dalamud's "reset plugin data", a plugin update or a reinstall. They're saved twice, in Stripher's own config folder
/// (pluginConfigs/Stripher/lifetime-records.json) and as a backup in XIVLauncher's folder, outside pluginConfigs
/// (Stripher-lifetime-records.json). When loading, each character gets the higher of the two copies' numbers, so losing either file
/// loses nothing. Only resetting a record lowers it, and that writes both files.
/// </summary>
public sealed class LifetimeRecords
{
    private readonly IPluginLog _log;
    private readonly string     _primary;
    private readonly string?    _backup;
    private Dictionary<string, GilRecord> _records = new();

    public LifetimeRecords(IDalamudPluginInterface pi, IPluginLog log)
    {
        _log     = log;
        _primary = Path.Combine(pi.ConfigDirectory.FullName, "lifetime-records.json");
        // ConfigDirectory is ...\XIVLauncher\pluginConfigs\Stripher, so two levels up is XIVLauncher's own folder.
        _backup = pi.ConfigDirectory.Parent?.Parent is { } root ? Path.Combine(root.FullName, "Stripher-lifetime-records.json") : null;
        Load();
    }

    /// <summary> The key a character's records are kept under: "Name@WorldId". </summary>
    public static string Key(string name, uint world)
        => $"{name}@{world}";

    /// <summary> A copy of a character's records (all 0 if it has none). </summary>
    public GilRecord Get(string key)
        => _records.TryGetValue(key, out var r) ? r.Clone() : new GilRecord();

    /// <summary> Adds a trade's gil to some of a character's records and saves both copies. </summary>
    public void Add(string key, long amount, params RecordKind[] kinds)
    {
        if (amount <= 0 || kinds.Length == 0)
            return;

        if (!_records.TryGetValue(key, out var r))
            _records[key] = r = new GilRecord();
        foreach (var k in kinds)
            r[k] = SafeAdd(r[k], amount);
        Save();
    }

    /// <summary> Adds to one of a character's counted records (pieces, full strips, deaths) and saves. </summary>
    public void Count(string key, RecordKind kind, long n = 1)
    {
        if (n <= 0 || kind.IsGil() || kind == RecordKind.EmotesReceived)
            return;

        if (!_records.TryGetValue(key, out var r))
            _records[key] = r = new GilRecord();
        r[kind] = SafeAdd(r[kind], n);
        Save();
    }

    /// <summary> Counts one emote received and saves. </summary>
    public void CountEmote(string key, uint emoteId)
    {
        if (!_records.TryGetValue(key, out var r))
            _records[key] = r = new GilRecord();
        r.Emotes[emoteId] = SafeAdd(r.Emotes.GetValueOrDefault(emoteId), 1);
        Save();
    }

    public void ResetEmote(string key, uint emoteId)
    {
        if (_records.TryGetValue(key, out var r))
            r.Emotes.Remove(emoteId);
        Save();
    }

    public void Reset(string key, RecordKind kind)
    {
        if (_records.TryGetValue(key, out var r))
            r[kind] = 0;
        Save();
    }

    private static long SafeAdd(long a, long b)
        => a > long.MaxValue - b ? long.MaxValue : a + b;

    private void Load()
    {
        var primary = Read(_primary);
        var backup  = _backup != null ? Read(_backup) : null;
        _records = primary ?? new Dictionary<string, GilRecord>();
        foreach (var r in _records.Values)
            r.Emotes ??= new Dictionary<uint, long>();
        if (backup != null)
            foreach (var (key, b) in backup)
            {
                if (!_records.TryGetValue(key, out var r))
                {
                    _records[key] = b;
                    continue;
                }

                foreach (var k in Enum.GetValues<RecordKind>().Where(k => k != RecordKind.EmotesReceived))
                    r[k] = Math.Max(r[k], b[k]);
                r.Emotes ??= new Dictionary<uint, long>();
                foreach (var (emote, n) in b.Emotes ?? [])
                    r.Emotes[emote] = Math.Max(r.Emotes.GetValueOrDefault(emote), n);
            }

        // Write back, so a lost copy is made again.
        if (_records.Count > 0)
            Save();
    }

    private Dictionary<string, GilRecord>? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonConvert.DeserializeObject<Dictionary<string, GilRecord>>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, $"Could not read Stripher's lifetime records from {path}.");
            return null;
        }
    }

    private void Save()
    {
        var json = JsonConvert.SerializeObject(_records, Formatting.Indented);
        Write(_primary, json);
        if (_backup != null)
            Write(_backup, json);
    }

    /// <summary> Writes to a temporary file first and then swaps it in, so a crash mid-write never leaves a broken file. </summary>
    private void Write(string path, string json)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, true);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, $"Could not save Stripher's lifetime records to {path}.");
        }
    }
}
