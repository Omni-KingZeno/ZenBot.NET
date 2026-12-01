using PKHeX.Core;
using StbImageSharp;
using SysBot.Base;
using static System.Buffers.Binary.BinaryPrimitives;
using static SysBot.Base.SwitchButton;
using static SysBot.Pokemon.PokeDataOffsetsSV;

namespace SysBot.Pokemon;

public abstract class PokeRoutineExecutor9SV(PokeBotState Config) : PokeRoutineExecutor<PK9>(Config)
{
    protected PokeDataOffsetsSV Offsets { get; } = new();

    public override Task<PK9> ReadPokemon(ulong offset, CancellationToken token) => ReadPokemon(offset, BoxFormatSlotSize, token);

    public override async Task<PK9> ReadPokemon(ulong offset, int size, CancellationToken token)
    {
        var data = await SwitchConnection.ReadBytesAbsoluteAsync(offset, size, token).ConfigureAwait(false);
        return new PK9(Require(data, size));
    }

    public override async Task<PK9> ReadPokemonPointer(IEnumerable<long> jumps, int size, CancellationToken token)
    {
        var (valid, offset) = await ValidatePointerAll(jumps, token).ConfigureAwait(false);
        if (!valid)
            return new PK9();
        return await ReadPokemon(offset, token).ConfigureAwait(false);
    }

    public async Task<bool> ReadIsChanged(uint offset, ReadOnlyMemory<byte> original, CancellationToken token)
    {
        var result = await Connection.ReadBytesAsync(offset, original.Length, token).ConfigureAwait(false);
        return !result.AsSpan().SequenceEqual(original.Span);
    }

    public override Task<PK9> ReadBoxPokemon(int box, int slot, CancellationToken token)
    {
        // Shouldn't be reading anything but box1slot1 here. Slots are not consecutive.
        var jumps = Offsets.BoxStartPokemonPointer.ToArray();
        return ReadPokemonPointer(jumps, BoxFormatSlotSize, token);
    }

    public Task SetBoxPokemonAbsolute(ulong offset, PK9 pkm, CancellationToken token, ITrainerInfo? sav = null)
    {
        if (sav != null)
        {
            // Update PKM to the current save's handler data
            pkm.UpdateHandler(sav);
        }

        pkm.Heal();
        pkm.RefreshChecksum();
        Span<byte> data = stackalloc byte[pkm.SIZE_STORED];
        pkm.WriteEncryptedDataStored(data);
        return SwitchConnection.WriteBytesAbsoluteAsync(data.ToArray(), offset, token);
    }

    public Task SetCurrentBox(byte box, CancellationToken token)
    {
        return SwitchConnection.PointerPoke(new[] { box }, Offsets.CurrentBoxPointer, token);
    }

    public async Task<byte> GetCurrentBox(CancellationToken token)
    {
        var data = await SwitchConnection.PointerPeek(1, Offsets.CurrentBoxPointer, token).ConfigureAwait(false);
        return RequireByte(data);
    }

    public async Task<SAV9SV> IdentifyTrainer(CancellationToken token)
    {
        // Check if botbase is on the correct version or later.
        await VerifyBotbaseVersion(token).ConfigureAwait(false);

        // Check title so we can warn if mode is incorrect.
        string title = await SwitchConnection.GetTitleID(token).ConfigureAwait(false);
        if (title is not (ScarletID or VioletID))
            throw new Exception($"{title} is not a valid SV title. Is your mode correct?");

        // Verify the game version.
        var game_version = await SwitchConnection.GetGameInfo("version", token).ConfigureAwait(false);
        if (!game_version.SequenceEqual(SVGameVersion))
            throw new Exception($"Game version is not supported. Expected version {SVGameVersion}, and current game version is {game_version}.");

        var sav = await GetFakeTrainerSAV(token).ConfigureAwait(false);
        InitSaveData(sav);

        if (!IsValidTrainerData())
        {
            await CheckForRAMShiftingApps(token).ConfigureAwait(false);
            throw new Exception("Refer to the SysBot.NET wiki (https://github.com/kwsch/SysBot.NET/wiki/Troubleshooting) for more information.");
        }

        if (await GetTextSpeed(token).ConfigureAwait(false) < TextSpeedOption.Fast)
            throw new Exception("Text speed should be set to FAST. Fix this for correct operation.");

        return sav;
    }

    public async Task<SAV9SV> GetFakeTrainerSAV(CancellationToken token)
    {
        var sav = new SAV9SV();
        var info = sav.MyStatus;
        var read = await SwitchConnection.PointerPeek(info.Data.Length, Offsets.MyStatusPointer, token).ConfigureAwait(false);
        Require(read, info.Data.Length).CopyTo(info.Data);
        return sav;
    }

    public async Task<TradeMyStatus9> GetTradePartnerMyStatus(IReadOnlyList<long> pointer, CancellationToken token)
    {
        var info = new TradeMyStatus9();
        var read = await SwitchConnection.PointerPeek(info.Data.Length, pointer, token).ConfigureAwait(false);
        Require(read, info.Data.Length).CopyTo(info.Data, 0);
        return info;
    }

    public async Task InitializeHardware(IBotStateSettings settings, CancellationToken token)
    {
        Log("Detaching on startup.");
        await DetachController(token).ConfigureAwait(false);
        if (settings.ScreenOff)
        {
            Log("Turning off screen.");
            await SetScreen(ScreenState.Off, token).ConfigureAwait(false);
        }
        await SetController(SwitchController.ProController, token);
    }

    public async Task CleanExit(CancellationToken token)
    {
        await SetScreen(ScreenState.On, token).ConfigureAwait(false);
        Log("Detaching controllers on routine exit.");
        await DetachController(token).ConfigureAwait(false);
    }

    protected virtual async Task EnterLinkCode(int code, PokeTradeHubConfig config, CancellationToken token)
    {
        // Default implementation to just press directional arrows. Can do via Hid keys, but users are slower than bots at even the default code entry.
        var keys = TradeUtil.GetPresses(code);
        foreach (var key in keys)
        {
            int delay = config.Timings.KeypressTime;
            await Click(key, delay, token).ConfigureAwait(false);
        }
        // Confirm Code outside of this method (allow synchronization)
    }

    public async Task ReOpenGame(PokeTradeHubConfig config, CancellationToken token)
    {
        Log("Error detected, restarting the game!!");
        await CloseGame(config, token).ConfigureAwait(false);
        await StartGame(config, token).ConfigureAwait(false);
    }

    public async Task CloseGame(PokeTradeHubConfig config, CancellationToken token)
    {
        var timing = config.Timings;
        // Close out of the game
        await Click(B, 0_500, token).ConfigureAwait(false);
        await Click(HOME, 2_000 + timing.ExtraTimeReturnHome, token).ConfigureAwait(false);
        await Click(X, 1_000, token).ConfigureAwait(false);
        await Click(A, 5_000 + timing.ExtraTimeCloseGame, token).ConfigureAwait(false);
        Log("Closed out of the game!");
    }

    public async Task StartGame(PokeTradeHubConfig config, CancellationToken token)
    {
        var timing = config.Timings;
        // Open game.
        await Click(A, 1_000 + timing.ExtraTimeLoadProfile, token).ConfigureAwait(false);

        // Menus here can go in the order: Update Prompt -> Profile -> Starts Game
        // The user can optionally turn on the setting if they know of a breaking system update incoming.
        if (timing.AvoidSystemUpdate)
        {
            await Task.Delay(1_000, token).ConfigureAwait(false); // Reduce the chance of misclicking here.
            await Click(DUP, 0_600, token).ConfigureAwait(false);
            await Click(A, 1_000 + timing.ExtraTimeLoadProfile, token).ConfigureAwait(false);
        }

        await Click(A, 0_600, token).ConfigureAwait(false);

        Log("Restarting the game!");

        // Switch Logo and game load screen
        await Task.Delay(12_000 + timing.ExtraTimeLoadGame, token).ConfigureAwait(false);

        for (int i = 0; i < 8; i++)
            await Click(A, 1_000, token).ConfigureAwait(false);

        // Wait an extra 10 seconds for the game to load.
        await Task.Delay(10_000, token).ConfigureAwait(false);

        var timer = 60_000;
        while (!await IsOnOverworldTitle(token).ConfigureAwait(false))
        {
            await Task.Delay(1_000, token).ConfigureAwait(false);
            timer -= 1_000;
            // We haven't made it back to overworld after a minute, so press A every 6 seconds hoping to restart the game.
            // Don't risk it if hub is set to avoid updates.
            if (timer <= 0 && !timing.AvoidSystemUpdate)
            {
                Log("Still not in the game, initiating rescue protocol!");
                while (!await IsOnOverworldTitle(token).ConfigureAwait(false))
                    await Click(A, 6_000, token).ConfigureAwait(false);
                break;
            }
        }

        await Task.Delay(timing.ExtraTimeLoadOverworld, token).ConfigureAwait(false);
        Log("Back in the overworld!");
    }

    public async Task<bool> IsConnectedOnline(ulong offset, CancellationToken token)
    {
        var data = await SwitchConnection.ReadBytesAbsoluteAsync(offset, 1, token).ConfigureAwait(false);
        if (RequireByte(data) != 1)
            return false;
        return !await IsErrorDialogShowing(token).ConfigureAwait(false);
    }

    public async Task<ulong> GetTradePartnerNID(ulong offset, CancellationToken token)
    {
        var data = await SwitchConnection.ReadBytesAbsoluteAsync(offset, 8, token).ConfigureAwait(false);
        return ReadUInt64LittleEndian(Require(data, 8));
    }

    public Task ClearTradePartnerNID(ulong offset, CancellationToken token)
    {
        var data = new byte[8];
        return SwitchConnection.WriteBytesAbsoluteAsync(data, offset, token);
    }

    public async Task<bool> IsOnOverworld(ulong offset, CancellationToken token)
    {
        var data = await SwitchConnection.ReadBytesAbsoluteAsync(offset, 1, token).ConfigureAwait(false);
        return RequireByte(data) == 0x11;
    }

    // Only used to check if we made it off the title screen; the pointer isn't viable until a few seconds after clicking A.
    private async Task<bool> IsOnOverworldTitle(CancellationToken token)
    {
        var (valid, offset) = await ValidatePointerAll(Offsets.OverworldPointer, token).ConfigureAwait(false);
        if (!valid)
            return false;
        return await IsOnOverworld(offset, token).ConfigureAwait(false);
    }

    // 0x10 if fully loaded into Poké Portal.
    public async Task<bool> IsInPokePortal(ulong offset, CancellationToken token)
    {
        var data = await SwitchConnection.ReadBytesAbsoluteAsync(offset, 1, token).ConfigureAwait(false);
        return RequireByte(data) == 0x10;
    }

    // 0x14 in a box and during trades, trade evolutions, and move learning.
    public async Task<bool> IsInBox(ulong offset, CancellationToken token)
    {
        var data = await SwitchConnection.ReadBytesAbsoluteAsync(offset, 1, token).ConfigureAwait(false);
        return RequireByte(data) == 0x14;
    }

    public async Task<TextSpeedOption> GetTextSpeed(CancellationToken token)
    {
        var data = await SwitchConnection.PointerPeek(1, Offsets.ConfigPointer, token).ConfigureAwait(false);
        return (TextSpeedOption)(RequireByte(data) & 3);
    }

    public enum SurpriseTradeState : byte
    {
        None = 0,
        Searching = 1,
        PartnerFound = 2,
        Completed = 3,
    }

    public static SurpriseTradeState ParseSurpriseTradeState(byte rawTradeState, byte? rawSearchState = null) => rawTradeState switch
    {
        2 => SurpriseTradeState.Completed,
        1 => rawSearchState switch
        {
            0x02 => SurpriseTradeState.PartnerFound,
            0x03 => SurpriseTradeState.Searching,
            _ => SurpriseTradeState.Searching,
        },
        _ => SurpriseTradeState.None,
    };

    public async Task<SurpriseTradeState> GetSurpriseTradeState(CancellationToken token)
    {
        var (valid, offset) = await ValidatePointerAll(Offsets.SurpriseTradeStatePointer, token).ConfigureAwait(false);
        if (!valid)
            return SurpriseTradeState.None;

        var rawTradeState = RequireByte(await SwitchConnection.ReadBytesAbsoluteAsync(offset, 1, token).ConfigureAwait(false));
        if (rawTradeState != 1)
            return ParseSurpriseTradeState(rawTradeState);

        var (searchValid, searchOffset) = await ValidatePointerAll(Offsets.SurpriseTradeSearchPointer, token).ConfigureAwait(false);
        if (!searchValid)
            return SurpriseTradeState.Searching;

        var rawSearchState = RequireByte(await SwitchConnection.ReadBytesAbsoluteAsync(searchOffset, 1, token).ConfigureAwait(false));
        return ParseSurpriseTradeState(rawTradeState, rawSearchState);
    }

    public async Task<bool> CheckIfSurpriseTradeExecuted(CancellationToken token) =>
        await GetSurpriseTradeState(token).ConfigureAwait(false) == SurpriseTradeState.PartnerFound;

    /// <summary>
    /// Reads the live Surprise Trade partner header and incoming Pokémon payload when a match is ready before claiming.
    /// </summary>
    public async Task<SurpriseTradePartnerSV?> TryGetSurpriseTradePartner(CancellationToken token)
    {
        try
        {
            if (await GetSurpriseTradeState(token).ConfigureAwait(false) != SurpriseTradeState.PartnerFound)
                return null;

            var (valid, offset) = await ValidatePointerAll(Offsets.SurpriseTradeSessionPointer, token).ConfigureAwait(false);
            if (!valid)
                return null;

            var payload = await SwitchConnection.ReadBytesAbsoluteAsync(offset, 0x16C, token).ConfigureAwait(false);
            var partner = new SurpriseTradePartnerSV(new SurpriseTradeMyStatus9(payload));
            return partner.IsValid ? partner : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public async Task<bool> CheckIfSurpriseTradeContinuePromptShown(CancellationToken token)
    {
        try
        {
            var bytes = await SwitchConnection.PixelPeek(token).ConfigureAwait(false);
            if (bytes.Length == 0)
                return false;

            var img = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
            return IsSurpriseTradeContinuePromptPixels(img.Data, img.Width, img.Height);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    public static bool IsSurpriseTradeContinuePromptPixels(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (width < 320 || height < 180 || rgba.Length < width * height * 4)
            return false;

        int pyYes = (425 * height) / 720;
        int pyNo = (480 * height) / 720;
        int pyDlg = (615 * height) / 720;

        ReadOnlySpan<int> optionX = [1060, 1100, 1130];
        foreach (var refX in optionX)
        {
            int px = (refX * width) / 1280;
            int yesOff = ((pyYes * width) + px) * 4;
            if (!IsContinuePromptYesBar(rgba[yesOff], rgba[yesOff + 1], rgba[yesOff + 2]))
                return false;

            int noOff = ((pyNo * width) + px) * 4;
            if (!IsContinuePromptNoBar(rgba[noOff], rgba[noOff + 1], rgba[noOff + 2]))
                return false;
        }

        ReadOnlySpan<int> dlgX = [480, 640, 800];
        foreach (var refX in dlgX)
        {
            int px = (refX * width) / 1280;
            int dlgOff = ((pyDlg * width) + px) * 4;
            if (!IsContinuePromptDialogueBox(rgba[dlgOff], rgba[dlgOff + 1], rgba[dlgOff + 2]))
                return false;
        }

        return true;
    }

    private static bool IsGoldHighlightBar(byte r, byte g, byte b) =>
        r >= 220 && g >= 175 && g <= 230 && b <= 45;

    private static bool IsContinuePromptYesBar(byte r, byte g, byte b) =>
        IsGoldHighlightBar(r, g, b);

    private static bool IsContinuePromptNoBar(byte r, byte g, byte b) =>
        r >= 215 && g >= 215 && b >= 215 && Math.Abs(r - g) <= 20 && Math.Abs(g - b) <= 20;

    private static bool IsContinuePromptDialogueBox(byte r, byte g, byte b) =>
        r <= 40 && g >= 15 && g <= 55 && b >= 20 && b <= 65;

    public enum PokePortalMenuOption : sbyte
    {
        None = -1,
        UnionCircle = 0,
        TeraRaidBattle = 1,
        LinkTrade = 2,
        SurpriseTrade = 3,
        LinkBattle = 4,
        BattleStadium = 5,
        MysteryGift = 6,
    }

    private readonly record struct PortalMenuRow(PokePortalMenuOption Option, int YTop, int YMid, int YBot);

    private static readonly PortalMenuRow[] PokePortalRows =
    [
        new(PokePortalMenuOption.UnionCircle, 183, 196, 209),
        new(PokePortalMenuOption.TeraRaidBattle, 303, 316, 329),
        new(PokePortalMenuOption.LinkTrade, 350, 362, 375),
        new(PokePortalMenuOption.SurpriseTrade, 396, 410, 423),
        new(PokePortalMenuOption.LinkBattle, 444, 456, 469),
        new(PokePortalMenuOption.BattleStadium, 490, 502, 515),
        new(PokePortalMenuOption.MysteryGift, 536, 550, 563),
    ];

    public async Task<PokePortalMenuOption> GetPokePortalSelection(CancellationToken token)
    {
        try
        {
            var bytes = await SwitchConnection.PixelPeek(token).ConfigureAwait(false);
            if (bytes.Length == 0)
                return PokePortalMenuOption.None;

            var img = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
            return GetPokePortalSelectionPixels(img.Data, img.Width, img.Height);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return PokePortalMenuOption.None;
        }
    }

    public static PokePortalMenuOption GetPokePortalSelectionPixels(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (width < 320 || height < 180 || rgba.Length < width * height * 4)
            return PokePortalMenuOption.None;

        ReadOnlySpan<int> sampleX = [260, 290, 320, 350, 370];
        var matched = PokePortalMenuOption.None;
        int matchedCount = 0;

        foreach (var row in PokePortalRows)
        {
            int pyTop = (row.YTop * height) / 720;
            int pyBot = (row.YBot * height) / 720;
            int hits = 0;

            foreach (var refX in sampleX)
            {
                int px = (refX * width) / 1280;
                int topOff = ((pyTop * width) + px) * 4;
                if (IsGoldHighlightBar(rgba[topOff], rgba[topOff + 1], rgba[topOff + 2]))
                    hits++;

                int botOff = ((pyBot * width) + px) * 4;
                if (IsGoldHighlightBar(rgba[botOff], rgba[botOff + 1], rgba[botOff + 2]))
                    hits++;
            }

            if (hits >= 6)
            {
                matched = row.Option;
                matchedCount++;
            }
        }

        if (matchedCount != 1)
            return PokePortalMenuOption.None;

        int unselectedLowerMatches = 0;
        int pxLeft = (290 * width) / 1280;
        int pxRight = (320 * width) / 1280;

        for (int i = 2; i < PokePortalRows.Length; i++)
        {
            var row = PokePortalRows[i];
            if (row.Option == matched)
                continue;

            int pyMid = (row.YMid * height) / 720;
            int leftOff = ((pyMid * width) + pxLeft) * 4;
            int rightOff = ((pyMid * width) + pxRight) * 4;
            if (IsPortalUnselectedRow(rgba[leftOff], rgba[leftOff + 1], rgba[leftOff + 2])
                && IsPortalUnselectedRow(rgba[rightOff], rgba[rightOff + 1], rgba[rightOff + 2]))
            {
                unselectedLowerMatches++;
            }
        }

        return unselectedLowerMatches >= 3 ? matched : PokePortalMenuOption.None;
    }

    private static bool IsPortalUnselectedRow(byte r, byte g, byte b) =>
        r <= 65 && g >= 25 && g <= 95 && b >= 50 && b <= 130;
}
