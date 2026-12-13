using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace Stripher.Core;

/// <summary> One combat job, from the game's ClassJob sheet. </summary>
public sealed record JobInfo(uint Id, string Name, string Abbreviation, RoleType Role, byte Priority);

/// <summary>
/// The combat jobs from the game's ClassJob sheet, read once, for the Job Types tab. Base classes (Gladiator, Arcanist and so on) have
/// no row of their own: each uses the settings of the first job that comes from it (ClassJobParent), so Gladiator uses Paladin's and
/// Arcanist uses Summoner's. Crafters, gatherers and other jobs without a combat role aren't listed and always count, with x1.
/// </summary>
public sealed class JobCatalog
{
    private readonly IDataManager _data;
    private List<JobInfo>? _jobs;
    private Dictionary<uint, uint>? _classToJob;

    public JobCatalog(IDataManager data)
        => _data = data;

    /// <summary> Every combat job, tanks first, then healers, then DPS, each in the game's own order. </summary>
    public IReadOnlyList<JobInfo> All
    {
        get
        {
            Load();
            return _jobs!;
        }
    }

    /// <summary> The job whose settings a ClassJob row uses: itself for a job, its job for a base class, null for anything else. </summary>
    public uint? JobFor(uint classJobId)
    {
        Load();
        return _classToJob!.TryGetValue(classJobId, out var j) ? j : null;
    }

    private void Load()
    {
        if (_jobs != null)
            return;

        _jobs       = [];
        _classToJob = [];
        var sheet = _data.GetExcelSheet<ClassJob>();
        foreach (var row in sheet)
        {
            if (row.JobIndex == 0 || Configuration.RoleFromSheet(row.Role) is not { } role)
                continue;

            var name = row.Name.ExtractText();
            if (name.Length == 0)
                continue;

            name = char.ToUpperInvariant(name[0]) + name[1..];
            _jobs.Add(new JobInfo(row.RowId, name, row.Abbreviation.ExtractText(), role, row.UIPriority));
            _classToJob[row.RowId] = row.RowId;
        }

        // Base classes: the first job (lowest row) made from each.
        foreach (var row in sheet.OrderBy(r => r.RowId))
        {
            if (row.JobIndex == 0 || !_classToJob.ContainsKey(row.RowId))
                continue;

            var parent = row.ClassJobParent.RowId;
            if (parent != row.RowId)
                _classToJob.TryAdd(parent, row.RowId);
        }

        _jobs = _jobs.OrderBy(j => j.Role switch { RoleType.Tank => 0, RoleType.Healer => 1, _ => 2 }).ThenBy(j => j.Priority).ToList();
    }
}
