using PKHeX.Core;
using PKHeX.Drawing.PokeSprite;

namespace SysBot.Pokemon.WinForms;

public static class InitUtil
{
    public static void InitializeStubs(GameMode mode)
    {
        var sav = GetFakeSaveFile(mode);
        SetupItemTradeSpecies(sav);
        SetUpSpriteCreator(sav);
    }

    public static void UpdateSpeciesVersion(GameMode mode)
    {
        var sav = GetFakeSaveFile(mode);
        SetupItemTradeSpecies(sav);
    }

    private static SaveFile GetFakeSaveFile(GameMode mode) => mode switch
    {
        GameMode.LGPE => new SAV7b(),
        GameMode.SWSH => new SAV8SWSH(),
        GameMode.BDSP => new SAV8BS(),
        GameMode.LA   => new SAV8LA(),
        GameMode.SV   => new SAV9SV(),
        GameMode.LZA  => new SAV9ZA(),
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    private static void SetUpSpriteCreator(SaveFile sav)
    {
        SpriteUtil.Initialize(sav);
        StreamSettings.CreateSpriteFile = (pk, fn) =>
        {
            var png = pk.Sprite();
            png.Save(fn);
        };
    }

    private static void SetupItemTradeSpecies(SaveFile sav)
    {
        ValidSpeciesConverter.Version = sav switch
        {
            SAV7b    => GameVersion.GG,
            SAV8SWSH => GameVersion.SWSH,
            SAV8BS   => GameVersion.BDSP,
            SAV8LA   => GameVersion.PLA,
            SAV9SV   => GameVersion.SV,
            _        => GameVersion.ZA,
        };
    }
}
