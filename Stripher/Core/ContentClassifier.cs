using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace Stripher.Core;

/// <summary>
/// Maps the current territory to one of the spec's content categories, using the game's own data sheets
/// (TerritoryType -> ContentFinderCondition -> ContentType). The ContentType row ids below are game data, not code we could
/// read in a repository; the config window shows the detected category so it can be checked in game.
/// </summary>
public sealed class ContentClassifier(IDataManager data, IClientState clientState)
{
    // ContentType sheet row ids.
    private const uint ContentTypeDungeons     = 2;
    private const uint ContentTypeTrials       = 4;
    private const uint ContentTypeRaids        = 5;
    private const uint ContentTypePvP          = 6;
    private const uint ContentTypeDeepDungeons = 21;
    private const uint ContentTypeUltimate     = 28;

    private uint            _cachedTerritory = uint.MaxValue;
    private ContentCategory _cachedCategory  = ContentCategory.Other;
    private string          _cachedName      = string.Empty;

    public string CurrentDutyName
    {
        get
        {
            Refresh();
            return _cachedName;
        }
    }

    /// <summary> TerritoryIntendedUse sheet row for open world field zones (towns are 0, inns 2, housing 13 and 14). </summary>
    private const uint IntendedUseOpenWorld = 1;

    /// <summary>
    /// Whether you're somewhere peaceful outside duties: a resting area (the game's own sanctuary flag, which also covers the camps
    /// and aetheryte plazas inside field zones), or a zone that isn't an open world field (cities, housing, inns).
    /// </summary>
    public unsafe bool InSanctuary
    {
        get
        {
            var info = FFXIVClientStructs.FFXIV.Client.Game.UI.TerritoryInfo.Instance();
            if (info != null && info->InSanctuary)
                return true;

            return !(data.GetExcelSheet<TerritoryType>().TryGetRow(clientState.TerritoryType, out var t)
                  && t.TerritoryIntendedUse.RowId == IntendedUseOpenWorld);
        }
    }

    public ContentCategory Current
    {
        get
        {
            Refresh();
            return _cachedCategory;
        }
    }

    private void Refresh()
    {
        var territory = clientState.TerritoryType;
        if (territory == _cachedTerritory)
            return;

        _cachedTerritory = territory;
        (_cachedCategory, _cachedName) = Classify(territory);
    }

    private (ContentCategory, string) Classify(uint territoryId)
    {
        if (clientState.IsPvP)
            return (ContentCategory.PvP, "PvP");

        var sheet = data.GetExcelSheet<TerritoryType>();
        if (!sheet.TryGetRow(territoryId, out var territory))
            return (ContentCategory.Other, string.Empty);

        if (territory.IsPvpZone)
            return (ContentCategory.PvP, "PvP");

        var cfcId = territory.ContentFinderCondition.RowId;
        if (cfcId == 0 || !territory.ContentFinderCondition.IsValid)
        {
            var placeName = territory.PlaceName.IsValid ? territory.PlaceName.Value.Name.ExtractText() : string.Empty;
            return (ContentCategory.Overworld, placeName);
        }

        var cfc  = territory.ContentFinderCondition.Value;
        var name = cfc.Name.ExtractText();
        if (cfc.PvP)
            return (ContentCategory.PvP, name);

        var type = cfc.ContentType.RowId;
        return type switch
        {
            ContentTypeDungeons     => (ContentCategory.Dungeon, name),
            ContentTypeTrials       => (ContentCategory.Trial, name),
            ContentTypeDeepDungeons => (ContentCategory.DeepDungeon, name),
            ContentTypeUltimate     => (ContentCategory.SavageUltimate, name),
            ContentTypePvP          => (ContentCategory.PvP, name),
            ContentTypeRaids when IsSavage(name)          => (ContentCategory.SavageUltimate, name),
            ContentTypeRaids when cfc.QueueMaxPlayers > 8 => (ContentCategory.AllianceRaid, name),
            ContentTypeRaids                              => (ContentCategory.NormalRaid, name),
            _                                             => (ContentCategory.Other, name),
        };
    }

    /// <summary>
    /// Savage raids have ContentType 5 like normal raids; the game marks them only in the duty name. These are the markers in every
    /// language the global client has, checked against the ContentFinderCondition sheet of each language (xivapi/ffxiv-datamining,
    /// csv/{en,de,fr,ja}): every Savage raid has its marker and no normal raid does. Ultimate raids have their own ContentType (28),
    /// so they need no name check in any language.
    /// </summary>
    private static readonly string[] SavageMarkers =
    [
        "(Savage)",  // English
        "(episch)",  // German
        "(sadique)", // French
        "零式",      // Japanese
    ];

    private static bool IsSavage(string name)
        => SavageMarkers.Any(m => name.Contains(m, System.StringComparison.OrdinalIgnoreCase));
}
