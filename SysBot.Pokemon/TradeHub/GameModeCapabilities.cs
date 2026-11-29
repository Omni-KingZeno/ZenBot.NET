using PKHeX.Core;

namespace SysBot.Pokemon;

/// <summary>
/// Per-<see cref="GameMode"/> gameplay capabilities and defaults.
/// Add a row here whenever a new <see cref="GameMode"/> is introduced.
/// </summary>
public readonly record struct GameCapabilities(
    bool HasEggs,
    bool HasHeldItems,
    Species DefaultItemTradeSpecies,
    GameVersion PKHeXVersion);

public static class GameModeExtensions
{
    public static GameCapabilities GetCapabilities(this GameMode mode) => mode switch
    {
        GameMode.LGPE => new(HasEggs: false, HasHeldItems: false, DefaultItemTradeSpecies: Species.None,     PKHeXVersion: GameVersion.GG),
        GameMode.SWSH => new(HasEggs: true,  HasHeldItems: true,  DefaultItemTradeSpecies: Species.Yamper,   PKHeXVersion: GameVersion.SWSH),
        GameMode.BDSP => new(HasEggs: true,  HasHeldItems: true,  DefaultItemTradeSpecies: Species.Pelipper, PKHeXVersion: GameVersion.BDSP),
        GameMode.LA   => new(HasEggs: false, HasHeldItems: false, DefaultItemTradeSpecies: Species.None,     PKHeXVersion: GameVersion.PLA),
        GameMode.SV   => new(HasEggs: true,  HasHeldItems: true,  DefaultItemTradeSpecies: Species.Greavard, PKHeXVersion: GameVersion.SV),
        GameMode.LZA  => new(HasEggs: false, HasHeldItems: true,  DefaultItemTradeSpecies: Species.Delibird, PKHeXVersion: GameVersion.ZA),
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported game mode."),
    };

    public static bool HasEggs(this GameMode mode) => mode.GetCapabilities().HasEggs;
    public static bool HasHeldItems(this GameMode mode) => mode.GetCapabilities().HasHeldItems;
    public static Species DefaultItemTradeSpecies(this GameMode mode) => mode.GetCapabilities().DefaultItemTradeSpecies;
    public static GameVersion GetGameVersion(this GameMode mode) => mode.GetCapabilities().PKHeXVersion;
}

