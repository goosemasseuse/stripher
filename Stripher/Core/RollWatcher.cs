using System;
using System.Linq;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;

namespace Stripher.Core;

/// <summary>
/// Sees /random rolls (0.4.0, Performance Mode). They come as LogMessage sheet rows, the same in every client language:
/// 856 "Random! You roll a {n}." and 3887 "Random! You roll a {n} (out of {max})." (xivapi/ffxiv-datamining csv/en/LogMessage.csv,
/// log kind 74). The game uses the same rows for other players' rolls, with them as the source. The roll is the first number
/// parameter. Dalamud's LogMessage event gives the rows with their parameters, so no chat text is read.
/// </summary>
public sealed class RollWatcher : IDisposable
{
    private static readonly uint[] RollMessages = [856, 3887];

    private readonly IChatGui     _chat;
    private readonly IObjectTable _objects;
    private readonly IPluginLog   _log;

    /// <summary>
    /// A roll: the number, its limit (null for a plain /random, which rolls 1 to 999), whether you rolled it, and the player who did
    /// (null for you or when not loaded).
    /// </summary>
    public event Action<int, int?, bool, IPlayerCharacter?>? Rolled;

    public RollWatcher(IChatGui chat, IObjectTable objects, IPluginLog log)
    {
        _chat    = chat;
        _objects = objects;
        _log     = log;
        _chat.LogMessage += OnLogMessage;
    }

    public void Dispose()
        => _chat.LogMessage -= OnLogMessage;

    private void OnLogMessage(ILogMessage message)
    {
        try
        {
            if (!RollMessages.Contains(message.LogMessageId))
                return;

            // The roll is the first number; 3887 ("out of") has the limit as the second.
            int? roll = null, max = null;
            for (var i = 0; i < message.ParameterCount && max == null; ++i)
                if (message.TryGetIntParameter(i, out var v))
                {
                    if (roll == null)
                        roll = v;
                    else if (message.LogMessageId == 3887)
                        max = v;
                }
            if (roll is not { } n)
            {
                _log.Debug($"Roll message without a number: {message.FormatLogMessageForDebugging()}");
                return;
            }

            var me     = _objects.LocalPlayer;
            var source = message.SourceEntity;
            var mine   = source == null || me == null
                      || (source.Name.ExtractText() == me.Name.TextValue && source.HomeWorldId == me.HomeWorld.RowId);
            IPlayerCharacter? who = null;
            if (!mine && source is { IsPlayer: true })
                who = _objects.PlayerObjects.OfType<IPlayerCharacter>()
                    .FirstOrDefault(p => p.Name.TextValue == source.Name.ExtractText() && p.HomeWorld.RowId == source.HomeWorldId);
            _log.Debug($"Roll: {n}{(max is { } m ? $" out of {m}" : string.Empty)} by {(mine ? "you" : source?.Name.ExtractText() ?? "?")}.");
            Rolled?.Invoke(n, max, mine, who);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Roll handling failed.");
        }
    }
}
