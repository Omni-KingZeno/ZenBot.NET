using SysBot.Base;

namespace SysBot.Pokemon;

/// <summary>
/// Tracks the state of the bot and what it should execute next.
/// </summary>
[Serializable]
public sealed class PokeBotState : BotState<PokeRoutineType, SwitchConnectionConfig>
{
    /// <summary>
    /// Game mode this bot runs on. Null for legacy configs (falls back to <see cref="PokeTradeHubConfig.Mode"/>).
    /// </summary>
    public ProgramMode? Mode { get; set; }

    /// <summary>
    /// Optional profile name grouping bots onto the same hub/Discord bot (e.g. "SV", "SV-2").
    /// When null or empty, defaults to <see cref="Mode"/>'s name.
    /// </summary>
    public string? Profile { get; set; }

    /// <inheritdoc/>
    public override void IterateNextRoutine() => CurrentRoutineType = NextRoutineType;
    /// <inheritdoc/>
    public override void Initialize() => Resume();
    /// <inheritdoc/>
    public override void Pause() => NextRoutineType = PokeRoutineType.Idle;
    /// <inheritdoc/>
    public override void Resume() => NextRoutineType = InitialRoutine;
}
