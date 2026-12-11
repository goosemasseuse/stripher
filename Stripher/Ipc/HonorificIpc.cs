using System;
using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Newtonsoft.Json;

namespace Stripher.Ipc;

/// <summary>
/// Honorific's IPC, for the "Strip in X Turns" title. Labels and signatures from Caraxi/Honorific (IpcProvider.cs, API 3.2):
/// SetCharacterTitle(int objectIndex, string titleJson) gives a character a title that wins over the one set up in Honorific
/// (Plugin.TryGetTitle checks IPC titles first), and ClearCharacterTitle(int objectIndex) removes it, so your own title comes back.
/// Sync plugins only set titles on other players, never on you, so this does not fight them; Honorific tells them about your
/// title as usual, so synced players see the countdown too.
/// </summary>
public sealed class HonorificIpc
{
    public const uint RequiredMajor = 3;

    /// <summary> Honorific refuses longer titles (Plugin.MaxTitleLength). </summary>
    public const int MaxTitleLength = 32;

    private readonly ICallGateSubscriber<(uint, uint)>      _apiVersion;
    private readonly ICallGateSubscriber<int, string, object> _setCharacterTitle;
    private readonly ICallGateSubscriber<int, object>         _clearCharacterTitle;

    public HonorificIpc(IDalamudPluginInterface pi)
    {
        _apiVersion          = pi.GetIpcSubscriber<(uint, uint)>("Honorific.ApiVersion");
        _setCharacterTitle   = pi.GetIpcSubscriber<int, string, object>("Honorific.SetCharacterTitle");
        _clearCharacterTitle = pi.GetIpcSubscriber<int, object>("Honorific.ClearCharacterTitle");
    }

    public (uint Major, uint Minor)? ApiVersion()
    {
        try
        {
            return _apiVersion.InvokeFunc();
        }
        catch
        {
            return null;
        }
    }

    public bool IsAvailable
        => ApiVersion() is { Major: RequiredMajor };

    /// <summary>
    /// Give the character at this object table index a title. Above the name is Honorific's "prefix" (TitleData.IsPrefix). Color and
    /// Glow are RGB from 0 to 1, as in Honorific's TitleData (null: the game's own color); it serializes System.Numerics.Vector3 as {"X","Y","Z"}.
    /// </summary>
    public bool SetTitle(int objectIndex, string title, bool above, Vector3? color, Vector3? glow)
    {
        try
        {
            if (title.Length > MaxTitleLength)
                title = title[..MaxTitleLength];
            var json = JsonConvert.SerializeObject(new { Title = title, IsPrefix = above, Color = color, Glow = glow });
            _setCharacterTitle.InvokeAction(objectIndex, json);
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Honorific SetCharacterTitle failed.");
            return false;
        }
    }

    public void ClearTitle(int objectIndex)
    {
        try
        {
            _clearCharacterTitle.InvokeAction(objectIndex);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Honorific ClearCharacterTitle failed.");
        }
    }
}
