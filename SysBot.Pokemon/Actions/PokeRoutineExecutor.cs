using System.Net.Sockets;
using PKHeX.Core;
using SysBot.Base;
using static SysBot.Base.SwitchButton;

namespace SysBot.Pokemon;

public abstract class PokeRoutineExecutor<T>(IConsoleBotManaged<IConsoleConnection, IConsoleConnectionAsync> Config)
    : PokeRoutineExecutorBase(Config)
    where T : PKM, new()
{
    private static readonly string? DefaultProfileTag = typeof(T) switch
    {
        var t when t == typeof(PB7) => nameof(GameMode.LGPE),
        var t when t == typeof(PK8) => nameof(GameMode.SWSH),
        var t when t == typeof(PB8) => nameof(GameMode.BDSP),
        var t when t == typeof(PA8) => nameof(GameMode.LA),
        var t when t == typeof(PK9) => nameof(GameMode.SV),
        var t when t == typeof(PA9) => nameof(GameMode.LZA),
        _ => null,
    };

    private string? _logProfileTag;
    public override string? LogProfileTag
    {
        get => string.IsNullOrWhiteSpace(_logProfileTag) ? DefaultProfileTag : _logProfileTag;
        set => _logProfileTag = value;
    }
    protected static byte[] Require(byte[] data, int length)
    {
        if (data.Length < length)
            throw new SocketException((int)SocketError.ConnectionReset);
        return data;
    }

    protected static byte RequireByte(byte[] data) => Require(data, 1)[0];

    public abstract Task<T> ReadPokemon(ulong offset, CancellationToken token);
    public abstract Task<T> ReadPokemon(ulong offset, int size, CancellationToken token);
    public abstract Task<T> ReadPokemonPointer(IEnumerable<long> jumps, int size, CancellationToken token);
    public abstract Task<T> ReadBoxPokemon(int box, int slot, CancellationToken token);

    public async Task<T?> ReadUntilPresent(ulong offset, int waitms, int waitInterval, int size, CancellationToken token)
    {
        int msWaited = 0;
        while (msWaited < waitms)
        {
            var pk = await ReadPokemon(offset, size, token).ConfigureAwait(false);
            if (pk.Species != 0 && pk.ChecksumValid)
                return pk;
            await Task.Delay(waitInterval, token).ConfigureAwait(false);
            msWaited += waitInterval;
        }
        return null;
    }

    public async Task<T?> ReadUntilPresentPointer(IReadOnlyList<long> jumps, int waitms, int waitInterval, int size, CancellationToken token)
    {
        int msWaited = 0;
        while (msWaited < waitms)
        {
            var pk = await ReadPokemonPointer(jumps, size, token).ConfigureAwait(false);
            if (pk.Species != 0 && pk.ChecksumValid)
                return pk;
            await Task.Delay(waitInterval, token).ConfigureAwait(false);
            msWaited += waitInterval;
        }
        return null;
    }

    protected async Task<(bool, ulong)> ValidatePointerAll(IEnumerable<long> jumps, CancellationToken token)
    {
        var solved = await SwitchConnection.PointerAll(jumps, token).ConfigureAwait(false);
        return (solved != 0, solved);
    }

    public static void DumpPokemon(string folder, string subfolder, T pk)
    {
        if (!Directory.Exists(folder))
            return;
        var dir = Path.Combine(folder, subfolder);
        Directory.CreateDirectory(dir);
        var fn = Path.Combine(dir, PathUtil.CleanFileName(pk.FileName));
        Span<byte> data = stackalloc byte[pk.SIZE_PARTY];
        pk.WriteDecryptedDataParty(data);
        File.WriteAllBytes(fn, data);
        LogUtil.LogInfo($"Saved file: {fn}");
    }

    public async Task<bool> TryReconnect(int attempts, int extraDelay, SwitchProtocol protocol, CancellationToken token)
    {
        // USB can have several reasons for connection loss, some of which is not recoverable (power loss, sleep).
        // Only deal with Wi-Fi for now.
        if (protocol is SwitchProtocol.WiFi)
        {
            // If ReconnectAttempts is set to -1, this should allow it to reconnect (essentially) indefinitely.
            for (int i = 0; i < (uint)attempts; i++)
            {
                LogUtil.LogInfo($"Trying to reconnect... ({i + 1})", Connection.Label);
                try
                {
                    Connection.Reset();
                }
                catch (Exception ex)
                {
                    LogUtil.LogError($"Reconnect attempt failed: {ex.Message}", Connection.Label);
                }

                if (Connection.Connected)
                    break;

                await Task.Delay(30_000 + extraDelay, token).ConfigureAwait(false);
            }
        }
        return Connection.Connected;
    }

    public async Task VerifyBotbaseVersion(CancellationToken token)
    {
        var data = await SwitchConnection.GetBotbaseVersion(token).ConfigureAwait(false);
        var version = System.Version.TryParse(data, out var v) ? v : null;
        if (version < BotbaseVersion || version is null)
        {
            var protocol = Config.Connection.Protocol;
            var msg = protocol is SwitchProtocol.WiFi ? "sys-botbase" : "usb-botbase";
            msg += $" version is not supported. Expected version {BotbaseVersion} or greater, and your current version is {data}. Please download the latest version from: ";
            if (protocol is SwitchProtocol.WiFi)
                msg += "https://github.com/olliz0r/sys-botbase/releases/latest";
            else
                msg += "https://github.com/Koi-3088/usb-botbase/releases/latest";
            throw new Exception(msg);
        }
    }

    // Check if either Tesla or dmnt are active if the sanity check for Trainer Data fails, as these are common culprits.
    private const ulong ovlloaderID = 0x420000000007e51a; // Tesla Menu
    private const ulong dmntID = 0x010000000000000d;      // dmnt used for cheats

    public async Task CheckForRAMShiftingApps(CancellationToken token)
    {
        Log("Trainer data is not valid.");

        bool found = false;
        var msg = "Found ";
        if (await TryIsProgramRunning(ovlloaderID, token).ConfigureAwait(false))
        {
            msg += "Tesla Menu";
            found = true;
        }

        if (await TryIsProgramRunning(dmntID, token).ConfigureAwait(false))
        {
            if (found)
                msg += " and ";
            msg += "dmnt (cheat codes?)";
            found = true;
        }

        if (found)
        {
            msg += ".";
            Log(msg);
            Log("Please remove interfering applications and reboot the Switch.");
        }
    }

    private async Task<bool> TryIsProgramRunning(ulong id, CancellationToken token)
    {
        try
        {
            return await SwitchConnection.IsProgramRunning(id, token).ConfigureAwait(false);
        }
        catch (SocketException ex)
        {
            Log($"Could not check for interfering apps: {ex.Message}");
            return false;
        }
    }

    public const ulong LibAppletErrorID = 0x0100000000001005; // System error dialog applet (e.g., communication error).

    public Task<bool> IsErrorDialogShowing(CancellationToken token) => SwitchConnection.IsProgramRunning(LibAppletErrorID, token);

    public async Task<bool> DismissErrorDialog(CancellationToken token)
    {
        bool dismissed = false;
        for (int i = 0; i < 5 && await IsErrorDialogShowing(token).ConfigureAwait(false); i++)
        {
            Log("System error dialog detected, dismissing...");
            await Click(A, 1_000, token).ConfigureAwait(false);
            dismissed = true;
        }
        if (dismissed)
            await Task.Delay(0_500, token).ConfigureAwait(false);
        return dismissed;
    }

    public const ulong LibAppletPlayerSelectID = 0x0100000000001007; // Profile picker applet shown before a game launches.

    private enum LaunchState { Nothing, ProfilePicker, GameRunning }

    // sys-botbase reports 0000000000000000 when no game is running.
    private static bool IsNoTitle(string titleID) => titleID.Trim().Trim('0').Length == 0;

    private async Task<LaunchState> GetLaunchState(CancellationToken token)
    {
        var title = await SwitchConnection.GetTitleID(token).ConfigureAwait(false);
        if (!IsNoTitle(title))
            return LaunchState.GameRunning;
        if (await SwitchConnection.IsProgramRunning(LibAppletPlayerSelectID, token).ConfigureAwait(false))
            return LaunchState.ProfilePicker;
        return LaunchState.Nothing;
    }

    private async Task<LaunchState> WaitForLaunchState(int timeoutMs, CancellationToken token)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var state = await GetLaunchState(token).ConfigureAwait(false);
            if (state != LaunchState.Nothing || sw.ElapsedMilliseconds >= timeoutMs)
                return state;
            await Task.Delay(0_250, token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Launches the selected game from the Home menu. Menus can go in the order: Update Prompt -> Profile -> Starts Game.
    /// After pressing A, if neither the game's title ID nor the profile picker shows up, we assume the system update
    /// prompt is on screen and decline it with DUP + A. If the profile picker shows, A selects the profile.
    /// </summary>
    protected async Task LaunchGameFromHome(TimingSettings timing, CancellationToken token)
    {
        var title = await SwitchConnection.GetTitleID(token).ConfigureAwait(false);
        if (!IsNoTitle(title))
        {
            Log($"Game ({title}) is still running, resuming it instead of launching.");
            await Click(A, 0_600, token).ConfigureAwait(false);
            return;
        }

        var waitMs = 3_000 + timing.ExtraTimeLoadProfile;
        await Click(A, 0_250, token).ConfigureAwait(false);
        var state = await WaitForLaunchState(waitMs, token).ConfigureAwait(false);

        if (state == LaunchState.Nothing)
        {
            Log("Looks like a system update prompt opened. Declining it...");
            await Click(DUP, 0_600, token).ConfigureAwait(false);
            await Click(A, 0_250, token).ConfigureAwait(false);
            state = await WaitForLaunchState(waitMs, token).ConfigureAwait(false);
        }

        if (state == LaunchState.ProfilePicker)
        {
            Log("Profile picker detected, selecting profile.");
            await Click(A, 0_600, token).ConfigureAwait(false);
        }
        else if (state == LaunchState.Nothing)
        {
            Log("Game still hasn't launched after declining the update prompt.");
        }
    }

    protected async Task<PokeTradeResult> CheckPartnerReputation(PokeRoutineExecutor<T> bot, PokeTradeDetail<T> poke, ulong TrainerNID, string TrainerName,
        TradeAbuseSettings AbuseSettings, CancellationToken token)
    {
        bool quit = false;
        var user = poke.Trainer;
        var isDistribution = poke.Type == PokeTradeType.Random;
        var useridmsg = isDistribution ? "" : $" ({user.ID})";
        var list = isDistribution ? PreviousUsersDistribution : PreviousUsers;

        // Matches to a list of banned NIDs, in case the user ever manages to enter a trade.
        var entry = AbuseSettings.BannedIDs.List.Find(z => z.ID == TrainerNID);
        if (entry != null)
        {
            if (AbuseSettings.BlockDetectedBannedUser && bot is PokeRoutineExecutor8SWSH)
                await BlockUser(token).ConfigureAwait(false);

            var msg = $"{user.TrainerName}{useridmsg} is a banned user and was encountered in-game using OT: {TrainerName}.";
            if (!string.IsNullOrWhiteSpace(entry.Comment))
                msg += $"\nUser was banned for: {entry.Comment}";
            if (!string.IsNullOrWhiteSpace(AbuseSettings.BannedIDMatchEchoMention))
                msg = $"{AbuseSettings.BannedIDMatchEchoMention} {msg}";
            EchoUtil.Echo(msg);
            return PokeTradeResult.SuspiciousActivity;
        }

        // Check within the trade type (distribution or non-Distribution).
        var previous = list.TryGetPreviousNID(TrainerNID);
        if (previous != null)
        {
            var delta = DateTime.UtcNow - previous.Time; // Time that has passed since last trade.
            Log($"Last traded with {user.TrainerName} {delta.TotalMinutes:F1} minutes ago (OT: {TrainerName}).");

            // Allows setting a cooldown for repeat trades. If the same user is encountered within the cooldown period for the same trade type, the user is warned and the trade will be ignored.
            var cd = AbuseSettings.TradeCooldown;     // Time they must wait before trading again.
            if (cd != 0 && TimeSpan.FromMinutes(cd) > delta)
            {
                var wait = TimeSpan.FromMinutes(cd) - delta;
                await poke.Notifier.SendNotification(bot, poke, $"You are still on trade cooldown and cannot trade for another {wait.TotalMinutes:F1} minute(s).").ConfigureAwait(false);
                var msg = $"Found {user.TrainerName}{useridmsg} ignoring the {cd} minute trade cooldown. Last encountered {delta.TotalMinutes:F1} minutes ago.";
                if (AbuseSettings.EchoNintendoOnlineIDCooldown)
                    msg += $"\nID: {TrainerNID}";
                if (!string.IsNullOrWhiteSpace(AbuseSettings.CooldownAbuseEchoMention))
                    msg = $"{AbuseSettings.CooldownAbuseEchoMention} {msg}";
                EchoUtil.Echo(msg);
                return PokeTradeResult.SuspiciousActivity;
            }

            // For non-Distribution trades, flag users using multiple Discord/Twitch accounts to send to the same in-game player within a time limit.
            // This is usually to evade a ban or a trade cooldown.
            if (!isDistribution && previous.NetworkID == TrainerNID && previous.RemoteID != user.ID)
            {
                if (delta < TimeSpan.FromMinutes(AbuseSettings.TradeAbuseExpiration) && AbuseSettings.TradeAbuseAction != TradeAbuseAction.Ignore)
                {
                    if (AbuseSettings.TradeAbuseAction == TradeAbuseAction.BlockAndQuit)
                    {
                        await BlockUser(token).ConfigureAwait(false);
                        if (AbuseSettings.BanIDWhenBlockingUser || bot is not PokeRoutineExecutor8SWSH) // Only ban ID if blocking in SWSH, always in other games.
                        {
                            AbuseSettings.BannedIDs.AddIfNew(GetReference(TrainerName, TrainerNID, "in-game block for multiple accounts"));
                            Log($"Added {TrainerNID} to the BannedIDs list.");
                        }
                    }
                    quit = true;
                }

                var msg = $"Found {user.TrainerName}{useridmsg} using multiple accounts.\nPreviously traded with {previous.Name} ({previous.RemoteID}) {delta.TotalMinutes:F1} minutes ago on OT: {TrainerName}.";
                if (AbuseSettings.EchoNintendoOnlineIDMulti)
                    msg += $"\nID: {TrainerNID}";
                if (!string.IsNullOrWhiteSpace(AbuseSettings.MultiAbuseEchoMention))
                    msg = $"{AbuseSettings.MultiAbuseEchoMention} {msg}";
                EchoUtil.Echo(msg);
            }
        }

        // For non-Distribution trades, we can optionally flag users sending to multiple in-game players.
        // Can trigger if the user gets sniped, but can also catch abusers sending to many people.
        if (!isDistribution)
        {
            var previous_remote = PreviousUsers.TryGetPreviousRemoteID(poke.Trainer.ID);
            if (previous_remote != null && previous_remote.Name != TrainerName)
            {
                if (AbuseSettings.TradeAbuseAction != TradeAbuseAction.Ignore)
                {
                    if (AbuseSettings.TradeAbuseAction == TradeAbuseAction.BlockAndQuit)
                    {
                        await BlockUser(token).ConfigureAwait(false);
                        if (AbuseSettings.BanIDWhenBlockingUser || bot is not PokeRoutineExecutor8SWSH) // Only ban ID if blocking in SWSH, always in other games.
                        {
                            AbuseSettings.BannedIDs.AddIfNew(GetReference(TrainerName, TrainerNID, "in-game block for sending to multiple in-game players"));
                            Log($"Added {TrainerNID} to the BannedIDs list.");
                        }
                    }
                    quit = true;
                }

                var msg = $"Found {user.TrainerName}{useridmsg} sending to multiple in-game players. Previous OT: {previous_remote.Name}, Current OT: {TrainerName}";
                if (AbuseSettings.EchoNintendoOnlineIDMultiRecipients)
                    msg += $"\nID: {TrainerNID}";
                if (!string.IsNullOrWhiteSpace(AbuseSettings.MultiRecipientEchoMention))
                    msg = $"{AbuseSettings.MultiRecipientEchoMention} {msg}";
                EchoUtil.Echo(msg);
            }
        }

        if (quit)
            return PokeTradeResult.SuspiciousActivity;

        return PokeTradeResult.Success;
    }

    public static void LogSuccessfulTrades(PokeTradeDetail<T> poke, ulong TrainerNID, string TrainerName)
    {
        // All users who traded, tracked by whether it was a targeted trade or distribution.
        if (poke.Type == PokeTradeType.Random)
            PreviousUsersDistribution.TryRegister(TrainerNID, TrainerName);
        else
            PreviousUsers.TryRegister(TrainerNID, TrainerName, poke.Trainer.ID);
    }

    private static RemoteControlAccess GetReference(string name, ulong id, string comment) => new()
    {
        ID = id,
        Name = name,
        Comment = $"Added automatically on {DateTime.Now:yyyy.MM.dd-hh:mm:ss} ({comment})",
    };

    // Blocks a user from the box during in-game trades (SWSH).
    private async Task BlockUser(CancellationToken token)
    {
        Log("Blocking user in-game...");
        await PressAndHold(RSTICK, 0_750, 0, token).ConfigureAwait(false);
        await Click(DUP, 0_300, token).ConfigureAwait(false);
        await Click(A, 1_300, token).ConfigureAwait(false);
        await Click(A, 1_300, token).ConfigureAwait(false);
        await Click(DUP, 0_300, token).ConfigureAwait(false);
        await Click(A, 1_100, token).ConfigureAwait(false);
        await Click(A, 1_100, token).ConfigureAwait(false);
    }
}
