using System.Diagnostics;
using System.Net.Sockets;
using PKHeX.Core;
using PKHeX.Core.Searching;
using SysBot.Base;
using static SysBot.Base.SwitchButton;
using static SysBot.Pokemon.PokeDataOffsetsSV;
using static SysBot.Pokemon.SpecialRequests;

namespace SysBot.Pokemon;

// ReSharper disable once ClassWithVirtualMembersNeverInherited.Global
public class PokeTradeBotSV(PokeTradeHub<PK9> Hub, PokeBotState Config) : PokeRoutineExecutor9SV(Config), ICountBot
{
    private readonly TradeSettings TradeSettings = Hub.Config.Trade;
    public readonly TradeAbuseSettings AbuseSettings = Hub.Config.TradeAbuse;

    public ICountSettings Counts => TradeSettings;

    /// <summary>
    /// Folder to dump received trade data to.
    /// </summary>
    /// <remarks>If null, will skip dumping.</remarks>
    private readonly FolderSettings DumpSetting = Hub.Config.Folder;

    /// <summary>
    /// Synchronized start for multiple bots.
    /// </summary>
    public bool ShouldWaitAtBarrier { get; private set; }

    /// <summary>
    /// Tracks failed synchronized starts to attempt to re-sync.
    /// </summary>
    public int FailedBarrier { get; private set; }

    // Cached offsets that stay the same per session.
    private ulong BoxStartOffset;
    private ulong OverworldOffset;
    private ulong PortalOffset;
    private ulong ConnectedOffset;
    private ulong TradePartnerNIDOffset;
    private ulong TradePartnerOfferedOffset;

    // Store the current save's OT and TID/SID for comparison.
    private string OT = string.Empty;
    private uint DisplaySID;
    private uint DisplayTID;

    // Stores whether we returned all the way to the overworld, which repositions the cursor.
    private bool StartFromOverworld = true;
    // Stores whether the last trade was Distribution with fixed code, in which case we don't need to re-enter the code.
    private bool LastTradeDistributionFixed;
    // Stores whether we completed our first Surprise Trade cleanly inside the Poké Portal.
    private bool InitialCompleted;
    // Stores whether SV's X-menu cursor is already resting on Poké Portal after returning to the overworld.
    private bool XMenuCursorOnPortal;

    // Track the last Pokémon we were offered since it persists between trades.
    private byte[] lastOffered = new byte[8];

    public override async Task MainLoop(CancellationToken token)
    {
        try
        {
            await InitializeHardware(Hub.Config.Trade, token).ConfigureAwait(false);

            Log("Identifying trainer data of the host console.");
            var sav = await IdentifyTrainer(token).ConfigureAwait(false);
            OT = sav.OT;
            DisplaySID = sav.DisplaySID;
            DisplayTID = sav.DisplayTID;
            RecentTrainerCache.SetRecentTrainer(sav);
            await InitializeSessionOffsets(token).ConfigureAwait(false);

            // Force the bot to go through all the motions again on its first pass.
            StartFromOverworld = true;
            LastTradeDistributionFixed = false;
            InitialCompleted = false;
            XMenuCursorOnPortal = false;

            Log($"Starting main {nameof(PokeTradeBotSV)} loop.");
            await InnerLoop(sav, token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Log(e.Message);
        }

        Log($"Ending {nameof(PokeTradeBotSV)} loop.");
        await HardStop().ConfigureAwait(false);
    }

    public override Task HardStop()
    {
        UpdateBarrier(false);
        return CleanExit(CancellationToken.None);
    }

    private async Task InnerLoop(SAV9SV sav, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            Config.IterateNextRoutine();
            var task = Config.CurrentRoutineType switch
            {
                PokeRoutineType.Idle => DoNothing(token),
                PokeRoutineType.SurpriseTrade => DoSurpriseTrades(sav, token),
                _ => DoTrades(sav, token),
            };
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (SocketException e)
            {
                if (e.StackTrace != null)
                    Connection.LogError(e.StackTrace);
                var attempts = Hub.Config.Timings.ReconnectAttempts;
                var delay = Hub.Config.Timings.ExtraReconnectDelay;
                var protocol = Config.Connection.Protocol;
                if (!await TryReconnect(attempts, delay, protocol, token).ConfigureAwait(false))
                    return;
            }
        }
    }

    private async Task DoNothing(CancellationToken token)
    {
        Log("No task assigned. Waiting for new task assignment.");
        while (!token.IsCancellationRequested && Config.NextRoutineType == PokeRoutineType.Idle)
            await Task.Delay(1_000, token).ConfigureAwait(false);
    }

    private async Task DoTrades(SAV9SV sav, CancellationToken token)
    {
        var type = Config.CurrentRoutineType;
        int waitCounter = 0;
        await SetCurrentBox(0, token).ConfigureAwait(false);
        try
        {
            while (!token.IsCancellationRequested && Config.NextRoutineType == type)
            {
                if (Hub.Queues.TryDequeue(type, out var detail, out var priority))
                {
                    waitCounter = 0;
                    await ExecuteQueuedTrade(sav, detail, type, priority, token).ConfigureAwait(false);
                    continue;
                }

                if (Hub.Config.Distribution.SurpriseTradeWhileIdle && Hub.Surprise.Pool.TryGetRandomSurprise(out var surprisePkm))
                {
                    waitCounter = 0;
                    Hub.Config.Stream.IdleAssets(this);
                    _ = !InitialCompleted
                        ? await PerformSurpriseTradeInitial(sav, surprisePkm, token).ConfigureAwait(false)
                        : await PerformSurpriseTradeContinued(sav, surprisePkm, token).ConfigureAwait(false);
                    continue;
                }

                if (Hub.Queues.TryDequeueLedy(out detail))
                {
                    waitCounter = 0;
                    await ExecuteQueuedTrade(sav, detail, type, PokeTradePriorities.TierFree, token).ConfigureAwait(false);
                    continue;
                }

                await WaitForQueueStep(waitCounter++, token).ConfigureAwait(false);
            }
        }
        finally
        {
            if (InitialCompleted && !token.IsCancellationRequested)
                await DismissSurpriseContinuationPrompt(token).ConfigureAwait(false);
            InitialCompleted = false;
            StartFromOverworld = true;
        }
    }

    private async Task ExecuteQueuedTrade(SAV9SV sav, PokeTradeDetail<PK9> detail, PokeRoutineType type, uint priority, CancellationToken token)
    {
        await PrepareForLinkTradeFromSurprise(token).ConfigureAwait(false);
        detail.IsProcessing = true;
        string tradetype = $" ({detail.Type})";
        Log($"Starting next {type}{tradetype} Bot Trade. Getting data...");
        Hub.Config.Stream.StartTrade(this, detail, Hub);
        Hub.Queues.StartTrade(this, detail);

        await PerformTrade(sav, detail, type, priority, token).ConfigureAwait(false);
    }

    private async Task PrepareForLinkTradeFromSurprise(CancellationToken token)
    {
        if (!InitialCompleted)
            return;

        InitialCompleted = false;
        LastTradeDistributionFixed = false;
        StartFromOverworld = true;

        Log("Dismissing Surprise Trade continuation prompt for queued Link Trade.");
        await DismissSurpriseContinuationPrompt(token).ConfigureAwait(false);
    }

    private async Task DismissSurpriseContinuationPrompt(CancellationToken token)
    {
        // Decline "Do you want to begin another Surprise Trade?" and wait until overworld control returns.
        int tries = 0;
        while (!await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false) && tries++ < 15)
            await Click(B, 0_800, token).ConfigureAwait(false);

        if (!await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
            await RecoverToOverworld(token).ConfigureAwait(false);
    }

    private Task WaitForQueueStep(int waitCounter, CancellationToken token)
    {
        if (waitCounter == 0)
        {
            // Updates the assets.
            Hub.Config.Stream.IdleAssets(this);
            Log("Nothing to check, waiting for new users...");
        }

        return Task.Delay(1_000, token);
    }

    protected virtual (PokeTradeDetail<PK9>? detail, uint priority) GetTradeData(PokeRoutineType type)
    {
        if (Hub.Queues.TryDequeue(type, out var detail, out var priority))
            return (detail, priority);
        if (Hub.Queues.TryDequeueLedy(out detail))
            return (detail, PokeTradePriorities.TierFree);
        return (null, PokeTradePriorities.TierFree);
    }

    private async Task PerformTrade(SAV9SV sav, PokeTradeDetail<PK9> detail, PokeRoutineType type, uint priority, CancellationToken token)
    {
        PokeTradeResult result;
        try
        {
            result = await PerformLinkCodeTrade(sav, detail, token).ConfigureAwait(false);
            if (result == PokeTradeResult.Success)
                return;
        }
        catch (SocketException socket)
        {
            Log(socket.Message);
            result = PokeTradeResult.ExceptionConnection;
            await HandleAbortedTrade(detail, type, priority, result).ConfigureAwait(false);
            throw; // let this interrupt the trade loop. re-entering the trade loop will recheck the connection.
        }
        catch (Exception e)
        {
            Log(e.Message);
            result = PokeTradeResult.ExceptionInternal;
        }

        await HandleAbortedTrade(detail, type, priority, result).ConfigureAwait(false);
    }

    private async Task DoSurpriseTrades(SAV9SV sav, CancellationToken token)
    {
        await SetCurrentBox(0, token).ConfigureAwait(false);
        InitialCompleted = false;
        StartFromOverworld = true;
        int waitCounter = 0;
        try
        {
            while (!token.IsCancellationRequested && Config.NextRoutineType == PokeRoutineType.SurpriseTrade)
            {
                if (!Hub.Surprise.Pool.TryGetRandomSurprise(out var pkm))
                {
                    if (waitCounter++ == 0)
                    {
                        Log(string.IsNullOrWhiteSpace(Hub.Config.Folder.SurpriseTradeFolder)
                            ? "Surprise Trade folder is not configured. Set Folder.SurpriseTradeFolder and reload the Surprise Trade pool."
                            : "Surprise Trade pool is empty. Add eligible Pokémon files to Folder.SurpriseTradeFolder and reload the pool.");
                    }
                    await Task.Delay(1_000, token).ConfigureAwait(false);
                    continue;
                }

                waitCounter = 0;
                _ = !InitialCompleted
                    ? await PerformSurpriseTradeInitial(sav, pkm, token).ConfigureAwait(false)
                    : await PerformSurpriseTradeContinued(sav, pkm, token).ConfigureAwait(false);
            }
        }
        finally
        {
            if (InitialCompleted && !token.IsCancellationRequested)
                await DismissSurpriseContinuationPrompt(token).ConfigureAwait(false);
            InitialCompleted = false;
            StartFromOverworld = true;
        }
    }

    private async Task<PokeTradeResult> PerformSurpriseTradeInitial(SAV9SV sav, PK9 pkm, CancellationToken token)
    {
        UpdateBarrier(false);
        if (StartFromOverworld && !await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
            await RecoverToOverworld(token).ConfigureAwait(false);

        if (!StartFromOverworld && (!await IsConnectedOnline(ConnectedOffset, token).ConfigureAwait(false) || !await IsInPokePortal(PortalOffset, token).ConfigureAwait(false)))
        {
            await RecoverToOverworld(token).ConfigureAwait(false);
            if (!await ConnectAndEnterPortal(token, PokePortalMenuOption.SurpriseTrade).ConfigureAwait(false))
            {
                await RecoverToOverworld(token).ConfigureAwait(false);
                return PokeTradeResult.RecoverStart;
            }
        }
        else if (StartFromOverworld)
        {
            if (!await ConnectAndEnterPortal(token, PokePortalMenuOption.SurpriseTrade).ConfigureAwait(false))
            {
                await RecoverToOverworld(token).ConfigureAwait(false);
                return PokeTradeResult.RecoverStart;
            }
        }
        else if (!await NavigatePokePortalTo(PokePortalMenuOption.SurpriseTrade, token).ConfigureAwait(false))
        {
            await RecoverToOverworld(token).ConfigureAwait(false);
            return PokeTradeResult.RecoverStart;
        }

        var existingState = await GetSurpriseTradeState(token).ConfigureAwait(false);
        if (existingState is SurpriseTradeState.Searching or SurpriseTradeState.PartnerFound)
        {
            Log($"Existing Surprise Trade detected ({existingState}); completing it before starting a new trade.");
            bool pendingCompleted;
            bool pendingReadyForContinued;
            if (existingState == SurpriseTradeState.PartnerFound)
            {
                (pendingCompleted, pendingReadyForContinued) = await WaitAndCompleteSurpriseTrade(token, alreadyInPortalOnSurpriseTrade: true).ConfigureAwait(false);
            }
            else
            {
                if (!await TryExitPortalToOverworld(token).ConfigureAwait(false))
                    await RecoverToOverworld(token).ConfigureAwait(false);
                (pendingCompleted, pendingReadyForContinued) = await WaitAndCompleteSurpriseTrade(token).ConfigureAwait(false);
            }
            return await FinishSurpriseTradeAsync(pendingCompleted, pendingReadyForContinued, token).ConfigureAwait(false);
        }

        // Inject to b1s1.
        Log("Starting next Surprise Trade. Getting data...");
        await SetBoxPokemonAbsolute(BoxStartOffset, pkm, token, sav).ConfigureAwait(false);

        Log("Selecting Surprise Trade.");
        await Click(A, 2_000, token).ConfigureAwait(false);
        await Task.Delay(0_750, token).ConfigureAwait(false);

        for (int attempt = 0; attempt < 10; attempt++)
        {
            if (await IsInBox(PortalOffset, token).ConfigureAwait(false))
                break;

            if (attempt is 3 or 6 && await IsInPokePortal(PortalOffset, token).ConfigureAwait(false))
                await Click(A, 0_800, token).ConfigureAwait(false);
            else
                await Task.Delay(0_500, token).ConfigureAwait(false);
        }

        if (!await IsInBox(PortalOffset, token).ConfigureAwait(false))
        {
            Log("Failed to open Surprise Trade box; recovering.");
            InitialCompleted = false;
            await RecoverToOverworld(token).ConfigureAwait(false);
            return PokeTradeResult.RecoverStart;
        }

        XMenuCursorOnPortal = true;
        var (completed, readyForContinued) = await CompleteSurpriseTrade(pkm, token).ConfigureAwait(false);
        return await FinishSurpriseTradeAsync(completed, readyForContinued, token).ConfigureAwait(false);
    }

    private async Task<PokeTradeResult> PerformSurpriseTradeContinued(SAV9SV sav, PK9 pkm, CancellationToken token)
    {
        var tries = 0;
        while (!await IsInBox(PortalOffset, token).ConfigureAwait(false))
        {
            if (++tries > 30)
            {
                Log("Failed to re-enter Surprise Trade box; recovering.");
                InitialCompleted = false;
                await RecoverToOverworld(token).ConfigureAwait(false);
                return PokeTradeResult.RecoverStart;
            }

            await Click(A, 0_700, token).ConfigureAwait(false);
            if (await IsInBox(PortalOffset, token).ConfigureAwait(false))
                break;
        }

        XMenuCursorOnPortal = true;
        Log("Starting next Surprise Trade. Getting data...");
        await SetBoxPokemonAbsolute(BoxStartOffset, pkm, token, sav).ConfigureAwait(false);

        await Click(A, 0_700, token).ConfigureAwait(false);

        var (completed, readyForContinued) = await CompleteSurpriseTrade(pkm, token).ConfigureAwait(false);
        return await FinishSurpriseTradeAsync(completed, readyForContinued, token).ConfigureAwait(false);
    }

    private async Task<PokeTradeResult> FinishSurpriseTradeAsync(bool completed, bool readyForContinued, CancellationToken token)
    {
        if (!completed)
        {
            InitialCompleted = false;
            await RecoverToOverworld(token).ConfigureAwait(false);
            return PokeTradeResult.RecoverStart;
        }

        var received = await ReadPokemon(BoxStartOffset, BoxFormatSlotSize, token).ConfigureAwait(false);
        if (received.Species != 0)
            Log($"Received {(Species)received.Species} (OT: {received.OriginalTrainerName}) from Surprise Trade.");

        if (DumpSetting.Dump && !string.IsNullOrEmpty(DumpSetting.DumpFolder))
            DumpPokemon(DumpSetting.DumpFolder, "surprise", received);

        TradeSettings.AddCompletedSurprise();
        InitialCompleted = readyForContinued;
        StartFromOverworld = true;
        if (!readyForContinued)
            await RecoverToOverworld(token).ConfigureAwait(false);

        return PokeTradeResult.Success;
    }

    public async Task<(bool Completed, bool ReadyForContinued)> CompleteSurpriseTrade(PK9 pkm, CancellationToken token)
    {
        Log($"Selecting Pokémon: {pkm.FileName}");

        int tries = 0;
        while (!await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
        {
            tries++;
            await Click(A, 0_500, token).ConfigureAwait(false);

            if (await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
                break;

            if (tries > 60)
            {
                if (await CheckIfSurpriseTradeExecuted(token).ConfigureAwait(false))
                    break;

                Log("Failed to return to overworld after selecting Surprise Trade Pokémon; recovering.");
                return (false, false);
            }
        }

        // Brief settle delay after returning to the overworld before polling for a trade partner.
        await Task.Delay(1_000, token).ConfigureAwait(false);
        return await WaitAndCompleteSurpriseTrade(token).ConfigureAwait(false);
    }

    private async Task<bool> TryExitPortalToOverworld(CancellationToken token)
    {
        int backTries = 0;
        while (!await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false) && backTries++ < 15)
            await Click(B, 0_800, token).ConfigureAwait(false);

        XMenuCursorOnPortal = false;
        return await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false);
    }

    private async Task<(bool Completed, bool ReadyForContinued)> WaitAndCompleteSurpriseTrade(CancellationToken token, bool alreadyInPortalOnSurpriseTrade = false)
    {
        if (!alreadyInPortalOnSurpriseTrade)
        {
            Log("Waiting for Surprise Trade partner...");
            var waitSw = Stopwatch.StartNew();
            int consecutiveDetects = 0;

            while (true)
            {
                var state = await GetSurpriseTradeState(token).ConfigureAwait(false);
                if (state == SurpriseTradeState.PartnerFound)
                {
                    if (++consecutiveDetects >= 2)
                        break;

                    await Task.Delay(0_500, token).ConfigureAwait(false);
                    continue;
                }

                consecutiveDetects = 0;
                if (!await IsConnectedOnline(ConnectedOffset, token).ConfigureAwait(false))
                {
                    Log("Disconnected while waiting for Surprise Trade; recovering.");
                    return (false, false);
                }

                if (state is SurpriseTradeState.None or SurpriseTradeState.Completed && waitSw.ElapsedMilliseconds >= 5_000)
                {
                    Log("Surprise Trade search ended unexpectedly; recovering.");
                    return (false, false);
                }

                if (waitSw.Elapsed.TotalSeconds >= 180)
                {
                    Log("Timed out waiting for Surprise Trade partner; recovering.");
                    return (false, false);
                }

                await Task.Delay(1_000, token).ConfigureAwait(false);
            }

            Log("Surprise Trade partner found!");

            if (!await ConnectAndEnterPortal(token, PokePortalMenuOption.SurpriseTrade, xMenuAlreadyOnPortal: XMenuCursorOnPortal).ConfigureAwait(false))
            {
                Log("Failed to open Poké Portal on Surprise Trade.");
                return (false, false);
            }
        }

        bool willTradeEvolve = false;
        var partner = await TryGetSurpriseTradePartner(token).ConfigureAwait(false);
        if (partner != null)
        {
            Log(partner.FormatLogSummary());
            willTradeEvolve = partner.WillTradeEvolve;
            if (willTradeEvolve)
                Log("Incoming Pokémon will trade-evolve; extending Surprise Trade completion timeout.");
        }

        var oldHeader = await SwitchConnection.ReadBytesAbsoluteAsync(BoxStartOffset, 8, token).ConfigureAwait(false);
        Log("Completing Surprise Trade...");
        await Click(A, 0_800, token).ConfigureAwait(false);
        await Task.Delay(2_500, token).ConfigureAwait(false);

        var sw = Stopwatch.StartNew();
        bool swapped = false;
        long lastAdvanceMs = 0;
        int completionTimeoutMs = willTradeEvolve ? 110_000 : 65_000;
        int advanceIntervalMs = willTradeEvolve ? 2_000 : 3_000;

        while (sw.ElapsedMilliseconds < completionTimeoutMs)
        {
            if (!swapped)
            {
                var curHeader = await SwitchConnection.ReadBytesAbsoluteAsync(BoxStartOffset, 8, token).ConfigureAwait(false);
                if ((curHeader.Length == oldHeader.Length && !curHeader.AsSpan().SequenceEqual(oldHeader))
                    || await GetSurpriseTradeState(token).ConfigureAwait(false) == SurpriseTradeState.Completed)
                {
                    swapped = true;
                }
            }

            if (swapped)
            {
                if (await CheckIfSurpriseTradeContinuePromptShown(token).ConfigureAwait(false))
                {
                    Log("Surprise Trade Complete!");
                    return (true, true);
                }

                if (await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
                {
                    Log("Surprise Trade Complete!");
                    return (true, false);
                }

                var postState = await GetSurpriseTradeState(token).ConfigureAwait(false);
                if (postState is SurpriseTradeState.Searching or SurpriseTradeState.PartnerFound)
                {
                    Log("Detected a newly queued Surprise Trade during completion; handing off to recovery.");
                    return (false, false);
                }

                if (sw.ElapsedMilliseconds >= 34_000 && (sw.ElapsedMilliseconds - lastAdvanceMs) >= advanceIntervalMs)
                {
                    if (await CheckIfSurpriseTradeContinuePromptShown(token).ConfigureAwait(false))
                    {
                        Log("Surprise Trade Complete!");
                        return (true, true);
                    }

                    // Advance Pokédex registration, evolution, or completion text with A (never B, which declines continuation).
                    await Click(A, 0_800, token).ConfigureAwait(false);
                    lastAdvanceMs = sw.ElapsedMilliseconds;
                }

                await Task.Delay(1_000, token).ConfigureAwait(false);
                continue;
            }

            await Task.Delay(0_500, token).ConfigureAwait(false);
        }

        if (!swapped)
        {
            var curHeader = await SwitchConnection.ReadBytesAbsoluteAsync(BoxStartOffset, 8, token).ConfigureAwait(false);
            swapped = (curHeader.Length == oldHeader.Length && !curHeader.AsSpan().SequenceEqual(oldHeader))
                || await GetSurpriseTradeState(token).ConfigureAwait(false) == SurpriseTradeState.Completed;
        }

        if (swapped)
        {
            Log("Surprise Trade completed, but continuation prompt was not detected in time; recovering.");
            return (true, false);
        }

        Log("Timed out waiting for Surprise Trade completion; recovering.");
        return (false, false);
    }

    private async Task HandleAbortedTrade(PokeTradeDetail<PK9> detail, PokeRoutineType type, uint priority, PokeTradeResult result)
    {
        detail.IsProcessing = false;
        if (result.ShouldAttemptRetry() && detail.Type != PokeTradeType.Random && !detail.IsRetry)
        {
            detail.IsRetry = true;
            Hub.Queues.Enqueue(type, detail, Math.Min(priority, PokeTradePriorities.Tier2));
            await detail.SendNotification(this, "Oops! Something happened. I'll requeue you for another attempt.").ConfigureAwait(false);
        }
        else
        {
            await detail.SendNotification(this, $"Oops! Something happened. Canceling the trade: {result}.").ConfigureAwait(false);
            await detail.TradeCanceled(this, result).ConfigureAwait(false);
        }
    }

    private async Task<PokeTradeResult> PerformLinkCodeTrade(SAV9SV sav, PokeTradeDetail<PK9> poke, CancellationToken token)
    {
        // Update Barrier Settings
        UpdateBarrier(poke.IsSynchronized);
        await poke.TradeInitialize(this).ConfigureAwait(false);
        Hub.Config.Stream.EndEnterCode(this);

        // StartFromOverworld can be true on first pass or if something went wrong last trade.
        if (StartFromOverworld && !await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
            await RecoverToOverworld(token).ConfigureAwait(false);

        // Handles getting into the portal. Will retry this until successful.
        // if we're not starting from overworld, then ensure we're online before opening link trade -- will break the bot otherwise.
        // If we're starting from overworld, then ensure we're online before opening the portal.
        if (!StartFromOverworld && !await IsConnectedOnline(ConnectedOffset, token).ConfigureAwait(false))
        {
            await RecoverToOverworld(token).ConfigureAwait(false);
            if (!await ConnectAndEnterPortal(token).ConfigureAwait(false))
            {
                await RecoverToOverworld(token).ConfigureAwait(false);
                return PokeTradeResult.RecoverStart;
            }
        }
        else if (StartFromOverworld)
        {
            if (!await ConnectAndEnterPortal(token).ConfigureAwait(false))
            {
                await RecoverToOverworld(token).ConfigureAwait(false);
                return PokeTradeResult.RecoverStart;
            }
        }
        else if (!await NavigatePokePortalTo(PokePortalMenuOption.LinkTrade, token).ConfigureAwait(false))
        {
            await RecoverToOverworld(token).ConfigureAwait(false);
            return PokeTradeResult.RecoverStart;
        }

        var toSend = poke.TradeData;
        if (toSend.Species != 0)
            await SetBoxPokemonAbsolute(BoxStartOffset, toSend, token, sav).ConfigureAwait(false);

        // Assumes we're freshly in the Portal and the cursor is over Link Trade.
        Log("Selecting Link Trade.");

        await Click(A, 1_500, token).ConfigureAwait(false);
        // Make sure we clear any Link Codes if we're not in Distribution with fixed code, and it wasn't entered last round.
        if (poke.Type != PokeTradeType.Random || !LastTradeDistributionFixed)
        {
            await Click(X, 1_000, token).ConfigureAwait(false);
            await Click(PLUS, 1_000, token).ConfigureAwait(false);

            // Loading code entry.
            if (poke.Type != PokeTradeType.Random)
                Hub.Config.Stream.StartEnterCode(this);
            await Task.Delay(Hub.Config.Timings.ExtraTimeOpenCodeEntry, token).ConfigureAwait(false);

            var code = poke.Code;
            Log($"Entering Link Trade code: {code:0000 0000}...");
            await EnterLinkCode(code, Hub.Config, token).ConfigureAwait(false);

            await Click(PLUS, 3_000, token).ConfigureAwait(false);
            StartFromOverworld = false;
        }

        LastTradeDistributionFixed = poke.Type == PokeTradeType.Random && !Hub.Config.Distribution.RandomCode;

        // Search for a trade partner for a Link Trade.
        await Click(A, 0_500, token).ConfigureAwait(false);
        await Click(A, 0_500, token).ConfigureAwait(false);

        // Clear it so we can detect it loading.
        await ClearTradePartnerNID(TradePartnerNIDOffset, token).ConfigureAwait(false);

        // Wait for Barrier to trigger all bots simultaneously.
        WaitAtBarrierIfApplicable(token);
        await Click(A, 1_000, token).ConfigureAwait(false);

        await poke.TradeSearching(this).ConfigureAwait(false);

        // Wait for a Trainer...
        var partnerFound = await WaitForTradePartner(token).ConfigureAwait(false);

        if (token.IsCancellationRequested)
        {
            StartFromOverworld = true;
            LastTradeDistributionFixed = false;
            await ExitTradeToPortal(false, token).ConfigureAwait(false);
            return PokeTradeResult.RoutineCancel;
        }
        if (!partnerFound)
        {
            if (!await RecoverToPortal(token).ConfigureAwait(false))
            {
                Log("Failed to recover to portal.");
                await RecoverToOverworld(token).ConfigureAwait(false);
            }
            return PokeTradeResult.NoTrainerFound;
        }

        Hub.Config.Stream.EndEnterCode(this);

        // Wait until we get into the box.
        var cnt = 0;
        while (!await IsInBox(PortalOffset, token).ConfigureAwait(false))
        {
            await Task.Delay(0_500, token).ConfigureAwait(false);
            if (++cnt > 20) // Didn't make it in after 10 seconds.
                return await RecoverOpenBox(token).ConfigureAwait(false);
        }
        await Task.Delay(3_000 + Hub.Config.Timings.ExtraTimeOpenBox, token).ConfigureAwait(false);

        var tradePartner = await GetTradePartnerInfo(token).ConfigureAwait(false);
        var trainerNID = await GetTradePartnerNID(TradePartnerNIDOffset, token).ConfigureAwait(false);
        RecordUtil<PokeTradeBotSV>.Record($"Initiating\t{trainerNID:X16}\t{tradePartner.TrainerName}\t{poke.Trainer.TrainerName}\t{poke.Trainer.ID}\t{poke.Id}\t{toSend.EncryptionConstant:X8}");
        Log($"Found Link Trade partner: {tradePartner.TrainerName}-{tradePartner.TID7} (ID: {trainerNID})");
        poke.PartnerName = tradePartner.TrainerName;

        var partnerCheck = await CheckPartnerReputation(this, poke, trainerNID, tradePartner.TrainerName, AbuseSettings, token).ConfigureAwait(false);
        if (partnerCheck != PokeTradeResult.Success)
        {
            await Click(A, 1_000, token).ConfigureAwait(false); // Ensures we dismiss a popup.
            await ExitTradeToPortal(false, token).ConfigureAwait(false);
            return partnerCheck;
        }

        if (Hub.Config.Trade.UseTradePartnerDetails && TradeExtensions<PK9>.TrySetPartnerDetails(this, tradePartner.MyInfo, poke, Hub.Config, out var toSendEdited))
        {
            toSend = toSendEdited;
            await SetBoxPokemonAbsolute(BoxStartOffset, toSend, token, sav).ConfigureAwait(false);
        }

        // Hard check to verify that the offset changed from the last thing offered from the previous trade.
        // This is because box opening times can vary per person, the offset persists between trades, and can also change offset between trades.
        var tradeOffered = await ReadUntilChanged(TradePartnerOfferedOffset, lastOffered, 10_000, 0_500, false, true, token).ConfigureAwait(false);
        if (!tradeOffered)
        {
            await ExitTradeToPortal(false, token).ConfigureAwait(false);
            return PokeTradeResult.TrainerTooSlow;
        }

        await poke.SendNotification(this, $"Found Link Trade Partner: **{tradePartner.TrainerName}** (TID: **{tradePartner.TID7}** | SID: **{tradePartner.SID7}**). Waiting for a Pokémon...").ConfigureAwait(false);

        if (poke.Type == PokeTradeType.Dump)
        {
            var result = await ProcessDumpTradeAsync(poke, token).ConfigureAwait(false);
            await ExitTradeToPortal(false, token).ConfigureAwait(false);
            return result;
        }

        // Wait for user input...
        var offered = await ReadUntilPresent(TradePartnerOfferedOffset, 25_000, 1_000, BoxFormatSlotSize, token).ConfigureAwait(false);
        var oldEC = await SwitchConnection.ReadBytesAbsoluteAsync(TradePartnerOfferedOffset, 8, token).ConfigureAwait(false);
        if (offered == null || offered.Species == 0 || !offered.ChecksumValid)
        {
            Log("Trade ended because a valid Pokémon was not offered.");
            await ExitTradeToPortal(false, token).ConfigureAwait(false);
            return PokeTradeResult.TrainerTooSlow;
        }

        var itemReq = poke.Type == PokeTradeType.SpecialRequest
            ? CheckItemRequest(ref offered, this, poke, tradePartner.TrainerName, uint.Parse(tradePartner.TID7), uint.Parse(tradePartner.SID7))
            : SpecialTradeType.None;

        if (itemReq == SpecialTradeType.FailReturn)
        {
            await ExitTradeToPortal(false, token).ConfigureAwait(false);
            return PokeTradeResult.IllegalTrade;
        }

        var trainer = new PartnerDataHolder(0, tradePartner.TrainerName, tradePartner.TID7);
        (toSend, PokeTradeResult update) = await GetEntityToSend(sav, poke, offered, oldEC, toSend, trainer, token).ConfigureAwait(false);
        if (update != PokeTradeResult.Success)
        {
            await ExitTradeToPortal(false, token).ConfigureAwait(false);
            return update;
        }

        var spec = GetSpeciesName(offered.Species);
        if (itemReq != SpecialTradeType.None && itemReq != SpecialTradeType.Shinify)
        {
            await poke.SendNotification(this, "Special request successful!").ConfigureAwait(false);
            Log($"Successfully modified their {spec}!");
        }
        else if (itemReq == SpecialTradeType.Shinify)
        {
            await poke.SendNotification(this, "Shinify success!").ConfigureAwait(false);
            Log($"Shinified their {spec}!");
        }

        if (Hub.Config.Trade.DisallowTradeEvolve && TradeEvolutions.WillTradeEvolve(offered.Species, offered.Form, offered.HeldItem, toSend.Species))
        {
            Log($"Trade cancelled because trainer offered a {spec} that would evolve upon trade.");
            await ExitTradeToPortal(false, token).ConfigureAwait(false);
            return PokeTradeResult.TradeEvolveNotAllowed;
        }

        Log("Confirming trade.");
        var tradeResult = await ConfirmAndStartTrading(poke, token).ConfigureAwait(false);
        if (tradeResult != PokeTradeResult.Success)
        {
            if (itemReq != SpecialTradeType.None)
            {
                await poke.SendNotification(this, "Your request wasn't legal! Please try again with a different Pokémon or request.").ConfigureAwait(false);
            }

            await ExitTradeToPortal(false, token).ConfigureAwait(false);
            return tradeResult;
        }

        if (token.IsCancellationRequested)
        {
            StartFromOverworld = true;
            LastTradeDistributionFixed = false;
            await ExitTradeToPortal(false, token).ConfigureAwait(false);
            return PokeTradeResult.RoutineCancel;
        }

        // Trade was successful!
        var received = await ReadPokemon(BoxStartOffset, BoxFormatSlotSize, token).ConfigureAwait(false);
        // Pokémon in b1s1 is same as the one they were supposed to receive (was never sent).
        if (SearchUtil.HashByDetails(received) == SearchUtil.HashByDetails(toSend) && received.Checksum == toSend.Checksum)
        {
            Log("User did not complete the trade.");
            await ExitTradeToPortal(false, token).ConfigureAwait(false);
            return PokeTradeResult.TrainerTooSlow;
        }

        // As long as we got rid of our inject in b1s1, assume the trade went through.
        Log("User completed the trade.");
        await poke.TradeFinished(this, received).ConfigureAwait(false);

        // Only log if we completed the trade.
        UpdateCountsAndExport(poke, received, toSend);

        // Log for Trade Abuse tracking.
        LogSuccessfulTrades(poke, trainerNID, tradePartner.TrainerName);

        // Sometimes they offered another mon, so store that immediately upon leaving Union Room.
        lastOffered = await SwitchConnection.ReadBytesAbsoluteAsync(TradePartnerOfferedOffset, 8, token).ConfigureAwait(false);

        await ExitTradeToPortal(false, token).ConfigureAwait(false);
        return PokeTradeResult.Success;
    }

    private async Task<PokeTradeResult> RecoverOpenBox(CancellationToken token)
    {
        await Click(A, 1_000, token).ConfigureAwait(false); // Ensures we dismiss a popup.
        if (await RecoverToPortal(token).ConfigureAwait(false))
            return PokeTradeResult.RecoverOpenBox;

        Log("Failed to recover to portal.");
        await RecoverToOverworld(token).ConfigureAwait(false);
        return PokeTradeResult.RecoverOpenBox;
    }

    private void UpdateCountsAndExport(PokeTradeDetail<PK9> poke, PK9 received, PK9 toSend)
    {
        var counts = TradeSettings;
        if (poke.Type == PokeTradeType.Random)
            counts.AddCompletedDistribution();
        else if (poke.Type == PokeTradeType.Clone)
            counts.AddCompletedClones();
        else
            counts.AddCompletedTrade();

        if (DumpSetting.Dump && !string.IsNullOrEmpty(DumpSetting.DumpFolder))
        {
            var subfolder = poke.Type.ToString().ToLower();
            DumpPokemon(DumpSetting.DumpFolder, subfolder, received); // received by bot
            if (poke.Type is PokeTradeType.Specific or PokeTradeType.Clone)
                DumpPokemon(DumpSetting.DumpFolder, "traded", toSend); // sent to partner
        }
    }

    private async Task<PokeTradeResult> ConfirmAndStartTrading(PokeTradeDetail<PK9> detail, CancellationToken token)
    {
        // We'll keep watching B1S1 for a change to indicate a trade started -> should try quitting at that point.
        var oldEC = await SwitchConnection.ReadBytesAbsoluteAsync(BoxStartOffset, 8, token).ConfigureAwait(false);

        await Click(A, 3_000, token).ConfigureAwait(false);
        for (int i = 0; i < Hub.Config.Trade.MaxTradeConfirmTime; i++)
        {
            if (await IsUserBeingShifty(detail, token).ConfigureAwait(false))
                return PokeTradeResult.SuspiciousActivity;

            // We can fall out of the box if the user offers, then quits.
            if (!await IsInBox(PortalOffset, token).ConfigureAwait(false))
                return PokeTradeResult.TrainerLeft;

            await Click(A, 1_000, token).ConfigureAwait(false);

            // EC is detectable at the start of the animation.
            var newEC = await SwitchConnection.ReadBytesAbsoluteAsync(BoxStartOffset, 8, token).ConfigureAwait(false);
            if (!newEC.SequenceEqual(oldEC))
            {
                await Task.Delay(25_000, token).ConfigureAwait(false);
                return PokeTradeResult.Success;
            }
        }
        // If we don't detect a B1S1 change, the trade didn't go through in that time.
        return PokeTradeResult.TrainerTooSlow;
    }

    // Upon connecting, their Nintendo ID will instantly update.
    protected virtual async Task<bool> WaitForTradePartner(CancellationToken token)
    {
        Log("Waiting for trainer...");
        int ctr = (Hub.Config.Trade.TradeWaitTime * 1_000) - 2_000;
        await Task.Delay(2_000, token).ConfigureAwait(false);
        while (ctr > 0)
        {
            await Task.Delay(1_000, token).ConfigureAwait(false);
            ctr -= 1_000;
            var newNID = await GetTradePartnerNID(TradePartnerNIDOffset, token).ConfigureAwait(false);
            if (newNID != 0)
            {
                TradePartnerOfferedOffset = await SwitchConnection.PointerAll(Offsets.LinkTradePartnerPokemonPointer, token).ConfigureAwait(false);
                return true;
            }

            // Fully load into the box.
            await Task.Delay(1_000, token).ConfigureAwait(false);
        }
        return false;
    }

    // If we can't manually recover to overworld, reset the game.
    // Try to avoid pressing A which can put us back in the portal with the long load time.
    private async Task<bool> RecoverToOverworld(CancellationToken token)
    {
        bool dismissedError = await DismissErrorDialog(token).ConfigureAwait(false);
        if (await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
        {
            if (dismissedError)
            {
                StartFromOverworld = true;
                LastTradeDistributionFixed = false;
            }
            return true;
        }

        Log("Attempting to recover to overworld.");
        var attempts = 0;
        while (!await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
        {
            attempts++;
            if (attempts >= 30)
                break;

            await Click(B, 1_000, token).ConfigureAwait(false);
            if (await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
                break;

            await Click(B, 1_000, token).ConfigureAwait(false);
            if (await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
                break;

            if (await IsInBox(PortalOffset, token).ConfigureAwait(false))
                await Click(A, 1_000, token).ConfigureAwait(false);
        }

        XMenuCursorOnPortal = false;

        // We didn't make it for some reason.
        if (!await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
        {
            Log("Failed to recover to overworld, rebooting the game.");
            await RestartGameSV(token).ConfigureAwait(false);
        }
        await Task.Delay(1_000, token).ConfigureAwait(false);

        // Force the bot to go through all the motions again on its first pass.
        StartFromOverworld = true;
        LastTradeDistributionFixed = false;
        InitialCompleted = false;
        return true;
    }

    // If we didn't find a trainer, we're still in the portal but there can be 
    // different numbers of pop-ups we have to dismiss to get back to when we can trade.
    // Rather than resetting to overworld, try to reset out of portal and immediately go back in.
    private async Task<bool> RecoverToPortal(CancellationToken token)
    {
        if (await DismissErrorDialog(token).ConfigureAwait(false))
            return false;

        Log("Reorienting to Poké Portal.");
        var attempts = 0;
        while (await IsInPokePortal(PortalOffset, token).ConfigureAwait(false))
        {
            await Click(B, 2_500, token).ConfigureAwait(false);
            if (++attempts >= 30)
            {
                Log("Failed to recover to Poké Portal.");
                return false;
            }
        }

        // Should be in the X menu hovered over Poké Portal.
        await Click(A, 1_000, token).ConfigureAwait(false);

        return await SetUpPortalCursor(token).ConfigureAwait(false);
    }

    // Polls for the news applet instead of a single check since it can take a moment to launch.
    private async Task<bool> IsNewsShowing(CancellationToken token)
    {
        for (int i = 0; i < 6; i++)
        {
            if (await SwitchConnection.IsProgramRunning(LibAppletWeID, token).ConfigureAwait(false))
            {
                return true;
            }
            await Task.Delay(500, token).ConfigureAwait(false);
        }
        return false;
    }

    // Should be used from the overworld. Opens X menu, attempts to connect online, enters the Portal,
    // and navigates the Poké Portal menu cursor to the requested option.
    private async Task<bool> ConnectAndEnterPortal(CancellationToken token, PokePortalMenuOption target = PokePortalMenuOption.LinkTrade, bool xMenuAlreadyOnPortal = false)
    {
        if (!await IsOnOverworld(OverworldOffset, token).ConfigureAwait(false))
            await RecoverToOverworld(token).ConfigureAwait(false);

        Log("Opening the Poké Portal.");

        // Open the X Menu.
        await Click(X, 1_000, token).ConfigureAwait(false);

        // Handle the news popping up.
        if (await IsNewsShowing(token).ConfigureAwait(false))
        {
            Log("News detected, will close once it's loaded!");
            await Task.Delay(5_000, token).ConfigureAwait(false);
            await Click(B, 2_000, token).ConfigureAwait(false);
        }

        if (!xMenuAlreadyOnPortal)
        {
            // Scroll to the bottom of the Main Menu, so we don't need to care if Picnic is unlocked.
            await Click(DRIGHT, 0_300, token).ConfigureAwait(false);
            await PressAndHold(DDOWN, 1_000, 1_000, token).ConfigureAwait(false);
            await Click(DUP, 0_200, token).ConfigureAwait(false);
            await Click(DUP, 0_200, token).ConfigureAwait(false);
            await Click(DUP, 0_200, token).ConfigureAwait(false);
        }
        await Click(A, 1_000, token).ConfigureAwait(false);

        return await SetUpPortalCursor(token, target).ConfigureAwait(false);
    }

    // Waits for the Portal to load (slow), connects online if needed, and navigates the cursor to target.
    private async Task<bool> SetUpPortalCursor(CancellationToken token, PokePortalMenuOption target = PokePortalMenuOption.LinkTrade)
    {
        // Wait for the portal to load.
        var attempts = 0;
        while (!await IsInPokePortal(PortalOffset, token).ConfigureAwait(false))
        {
            await Task.Delay(0_500, token).ConfigureAwait(false);
            if (++attempts > 30)
            {
                Log("Failed to load the Poké Portal.");
                return false;
            }
        }
        await Task.Delay(2_000 + Hub.Config.Timings.ExtraTimeLoadPortal, token).ConfigureAwait(false);

        // Connect online if not already.
        bool wasOnline = await IsConnectedOnline(ConnectedOffset, token).ConfigureAwait(false);
        if (!wasOnline && !await ConnectToOnline(Hub.Config, token).ConfigureAwait(false))
        {
            Log("Failed to connect to online.");
            return false; // Failed, either due to connection or softban.
        }

        // Handle the news popping up.
        if ((!wasOnline && await IsNewsShowing(token).ConfigureAwait(false)) || (wasOnline && await SwitchConnection.IsProgramRunning(LibAppletWeID, token).ConfigureAwait(false)))
        {
            Log("News detected, will close once it's loaded!");
            await Task.Delay(5_000, token).ConfigureAwait(false);
            await Click(B, 2_000 + Hub.Config.Timings.ExtraTimeLoadPortal, token).ConfigureAwait(false);
        }

        if (!await NavigatePokePortalTo(target, token).ConfigureAwait(false))
        {
            Log($"Failed to position Poké Portal cursor on {target}.");
            return false;
        }
        return true;
    }

    private async Task<bool> NavigatePokePortalTo(PokePortalMenuOption target, CancellationToken token)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            var current = await GetPokePortalSelection(token).ConfigureAwait(false);
            if (current == target)
                return true;

            if (current == PokePortalMenuOption.None)
            {
                await Task.Delay(0_500, token).ConfigureAwait(false);
                continue;
            }

            int delta = (int)target - (int)current;
            var btn = delta > 0 ? DDOWN : DUP;
            int steps = Math.Abs(delta);
            for (int i = 0; i < steps; i++)
                await Click(btn, 0_300, token).ConfigureAwait(false);

            await Task.Delay(0_250, token).ConfigureAwait(false);
        }

        return await GetPokePortalSelection(token).ConfigureAwait(false) == target;
    }

    // Connects online if not already. Assumes the user to be in the X menu to avoid a news screen.
    private async Task<bool> ConnectToOnline(PokeTradeHubConfig config, CancellationToken token)
    {
        if (await IsConnectedOnline(ConnectedOffset, token).ConfigureAwait(false))
            return true;

        Log("Connecting to the internet...");
        await Click(L, 1_000, token).ConfigureAwait(false);
        await Click(A, 4_000, token).ConfigureAwait(false);

        var wait = 0;
        while (!await IsConnectedOnline(ConnectedOffset, token).ConfigureAwait(false))
        {
            await Task.Delay(0_500, token).ConfigureAwait(false);
            if (++wait > 30) // More than 15 seconds without a connection.
                return false;
        }

        // There are several seconds after connection is established before we can dismiss the menu.
        await Task.Delay(3_000 + config.Timings.ExtraTimeConnectOnline, token).ConfigureAwait(false);
        Log("Connected!");
        await Click(A, 1_000, token).ConfigureAwait(false);
        return true;
    }

    private async Task ExitTradeToPortal(bool unexpected, CancellationToken token)
    {
        await Task.Delay(1_000, token).ConfigureAwait(false);
        if (await IsInPokePortal(PortalOffset, token).ConfigureAwait(false))
            return;

        if (unexpected)
            Log("Unexpected behavior, recovering to Portal.");

        // Ensure we're not in the box first.
        // Takes a long time for the Portal to load up, so once we exit the box, wait 5 seconds.
        Log("Leaving the box...");
        var attempts = 0;
        while (await IsInBox(PortalOffset, token).ConfigureAwait(false))
        {
            await Click(B, 1_000, token).ConfigureAwait(false);
            if (!await IsInBox(PortalOffset, token).ConfigureAwait(false))
            {
                await Task.Delay(1_000, token).ConfigureAwait(false);
                break;
            }

            await Click(A, 1_000, token).ConfigureAwait(false);
            if (!await IsInBox(PortalOffset, token).ConfigureAwait(false))
            {
                await Task.Delay(1_000, token).ConfigureAwait(false);
                break;
            }

            await Click(B, 1_000, token).ConfigureAwait(false);
            if (!await IsInBox(PortalOffset, token).ConfigureAwait(false))
            {
                await Task.Delay(1_000, token).ConfigureAwait(false);
                break;
            }

            // Didn't make it out of the box for some reason.
            if (++attempts > 20)
            {
                Log("Failed to exit box, rebooting the game.");
                if (!await RecoverToOverworld(token).ConfigureAwait(false))
                    await RestartGameSV(token).ConfigureAwait(false);
                await ConnectAndEnterPortal(token).ConfigureAwait(false);
                return;
            }
        }

        // Wait for the portal to load.
        Log("Waiting on the portal to load...");
        attempts = 0;
        while (!await IsInPokePortal(PortalOffset, token).ConfigureAwait(false))
        {
            await Task.Delay(1_000, token).ConfigureAwait(false);
            if (await IsInPokePortal(PortalOffset, token).ConfigureAwait(false))
                break;

            // Didn't make it into the portal for some reason.
            if (++attempts > 40)
            {
                Log("Failed to load the portal, rebooting the game.");
                if (!await RecoverToOverworld(token).ConfigureAwait(false))
                    await RestartGameSV(token).ConfigureAwait(false);
                await ConnectAndEnterPortal(token).ConfigureAwait(false);
                return;
            }
        }
    }

    // These don't change per session, and we access them frequently, so set these each time we start.
    private async Task InitializeSessionOffsets(CancellationToken token)
    {
        Log("Caching session offsets...");
        BoxStartOffset = await SwitchConnection.PointerAll(Offsets.BoxStartPokemonPointer, token).ConfigureAwait(false);
        OverworldOffset = await SwitchConnection.PointerAll(Offsets.OverworldPointer, token).ConfigureAwait(false);
        PortalOffset = await SwitchConnection.PointerAll(Offsets.PortalBoxStatusPointer, token).ConfigureAwait(false);
        ConnectedOffset = await SwitchConnection.PointerAll(Offsets.IsConnectedPointer, token).ConfigureAwait(false);
        TradePartnerNIDOffset = await SwitchConnection.PointerAll(Offsets.LinkTradePartnerNIDPointer, token).ConfigureAwait(false);
    }

    // todo: future
    protected virtual async Task<bool> IsUserBeingShifty(PokeTradeDetail<PK9> detail, CancellationToken token)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        return false;
    }

    private async Task RestartGameSV(CancellationToken token)
    {
        InitialCompleted = false;
        XMenuCursorOnPortal = false;
        await ReOpenGame(Hub.Config, token).ConfigureAwait(false);
        await InitializeSessionOffsets(token).ConfigureAwait(false);
    }

    private async Task<PokeTradeResult> ProcessDumpTradeAsync(PokeTradeDetail<PK9> detail, CancellationToken token)
    {
        int ctr = 0;
        var time = TimeSpan.FromSeconds(Hub.Config.Trade.MaxDumpTradeTime);
        var start = DateTime.UtcNow;

        var pkprev = new PK9();
        var bctr = 0;
        while (ctr < Hub.Config.Trade.MaxDumpsPerTrade && DateTime.UtcNow - start < time)
        {
            if (!await IsInBox(PortalOffset, token).ConfigureAwait(false))
                break;
            if (bctr++ % 3 == 0)
                await Click(B, 0_100, token).ConfigureAwait(false);

            // Wait for user input... Needs to be different from the previously offered Pokémon.
            var pk = await ReadUntilPresent(TradePartnerOfferedOffset, 3_000, 0_050, BoxFormatSlotSize, token).ConfigureAwait(false);
            if (pk == null || pk.Species == 0 || !pk.ChecksumValid || SearchUtil.HashByDetails(pk) == SearchUtil.HashByDetails(pkprev))
                continue;

            // Save the new Pokémon for comparison next round.
            pkprev = pk;

            // Send results from separate thread; the bot doesn't need to wait for things to be calculated.
            if (DumpSetting.Dump)
            {
                var subfolder = detail.Type.ToString().ToLower();
                DumpPokemon(DumpSetting.DumpFolder, subfolder, pk); // received
            }

            var la = new LegalityAnalysis(pk);
            var verbose = $"```{la.Report(true)}```";
            Log($"Shown Pokémon is: {(la.Valid ? "Valid" : "Invalid")}.");

            ctr++;
            var msg = Hub.Config.Trade.DumpTradeLegalityCheck ? verbose : $"File {ctr}";

            // Extra information about trainer data for people requesting with their own trainer data.
            var ot = pk.OriginalTrainerName;
            var ot_gender = pk.OriginalTrainerGender == 0 ? "Male" : "Female";
            var tid = pk.GetDisplayTID().ToString(pk.GetTrainerIDFormat().GetTrainerIDFormatStringTID());
            var sid = pk.GetDisplaySID().ToString(pk.GetTrainerIDFormat().GetTrainerIDFormatStringSID());
            msg += $"\n**Trainer Data**\n```OT: {ot}\nOTGender: {ot_gender}\nTID: {tid}\nSID: {sid}```";

            // Extra information for shiny eggs, because of people dumping to skip hatching.
            var eggstring = pk.IsEgg ? "Egg " : string.Empty;
            msg += pk.IsShiny ? $"\n**This Pokémon {eggstring}is shiny!**" : string.Empty;
            await detail.SendNotification(this, pk, msg).ConfigureAwait(false);
        }

        Log($"Ended Dump loop after processing {ctr} Pokémon.");
        if (ctr == 0)
            return PokeTradeResult.TrainerTooSlow;

        TradeSettings.AddCompletedDumps();
        await detail.Notifier.SendNotification(this, detail, $"Dumped {ctr} Pokémon.").ConfigureAwait(false);
        await detail.Notifier.TradeFinished(this, detail, detail.TradeData).ConfigureAwait(false); // blank PK9
        return PokeTradeResult.Success;
    }

    private async Task<TradePartnerSV> GetTradePartnerInfo(CancellationToken token)
    {
        // We're able to see both users' MyStatus, but one of them will be ourselves.
        var trader_info = await GetTradePartnerMyStatus(Offsets.Trader1MyStatusPointer, token).ConfigureAwait(false);
        if (trader_info.OT == OT && trader_info.SID7 == DisplaySID && trader_info.TID7 == DisplayTID) // This one matches ourselves.
            trader_info = await GetTradePartnerMyStatus(Offsets.Trader2MyStatusPointer, token).ConfigureAwait(false);
        return new TradePartnerSV(trader_info);
    }

    protected virtual async Task<(PK9 toSend, PokeTradeResult check)> GetEntityToSend(SAV9SV sav, PokeTradeDetail<PK9> poke, PK9 offered, byte[] oldEC, PK9 toSend, PartnerDataHolder partnerID, CancellationToken token)
    {
        return poke.Type switch
        {
            PokeTradeType.Random => await HandleRandomLedy(sav, poke, offered, toSend, partnerID, token).ConfigureAwait(false),
            PokeTradeType.Clone or PokeTradeType.SpecialRequest => await HandleClone(sav, poke, offered, oldEC, token).ConfigureAwait(false),
            _ => (toSend, PokeTradeResult.Success),
        };
    }

    private async Task<(PK9 toSend, PokeTradeResult check)> HandleClone(SAV9SV sav, PokeTradeDetail<PK9> poke, PK9 offered, byte[] oldEC, CancellationToken token)
    {
        if (Hub.Config.Discord.ReturnPKMs)
            await poke.SendNotification(this, offered, "Here's what you showed me!").ConfigureAwait(false);

        var la = new LegalityAnalysis(offered);
        if (!la.Valid)
        {
            Log($"Clone request (from {poke.Trainer.TrainerName}) has detected an invalid Pokémon: {GetSpeciesName(offered.Species)}.");
            if (DumpSetting.Dump)
                DumpPokemon(DumpSetting.DumpFolder, "hacked", offered);

            var report = la.Report();
            Log(report);
            await poke.SendNotification(this, "This Pokémon is not legal per PKHeX's legality checks. I am forbidden from cloning this. Exiting trade.").ConfigureAwait(false);
            await poke.SendNotification(this, report).ConfigureAwait(false);

            return (offered, PokeTradeResult.IllegalTrade);
        }

        var clone = offered.Clone();
        if (Hub.Config.Legality.ResetHOMETracker)
            clone.Tracker = 0;

        var cloneSpecies = GetSpeciesName(clone.Species);
        await poke.SendNotification(this, $"**Cloned your {cloneSpecies}!**\nNow press B to cancel your offer and trade me a Pokémon you don't want.").ConfigureAwait(false);
        Log($"Cloned a {cloneSpecies}. Waiting for user to change their Pokémon...");

        // Separate this out from WaitForPokemonChanged since we compare to old EC from original read.
        var partnerFound = await ReadUntilChanged(TradePartnerOfferedOffset, oldEC, 15_000, 0_200, false, true, token).ConfigureAwait(false);
        if (!partnerFound)
        {
            await poke.SendNotification(this, "**HEY CHANGE IT NOW OR I AM LEAVING!!!**").ConfigureAwait(false);
            // They get one more chance.
            partnerFound = await ReadUntilChanged(TradePartnerOfferedOffset, oldEC, 15_000, 0_200, false, true, token).ConfigureAwait(false);
        }

        var pk2 = await ReadUntilPresent(TradePartnerOfferedOffset, 25_000, 1_000, BoxFormatSlotSize, token).ConfigureAwait(false);
        if (!partnerFound || pk2 is null || SearchUtil.HashByDetails(pk2) == SearchUtil.HashByDetails(offered))
        {
            Log("Trade partner did not change their Pokémon.");
            return (offered, PokeTradeResult.TrainerTooSlow);
        }

        await Click(A, 0_800, token).ConfigureAwait(false);
        await SetBoxPokemonAbsolute(BoxStartOffset, clone, token, sav).ConfigureAwait(false);

        return (clone, PokeTradeResult.Success);
    }

    private async Task<(PK9 toSend, PokeTradeResult check)> HandleRandomLedy(SAV9SV sav, PokeTradeDetail<PK9> poke, PK9 offered, PK9 toSend, PartnerDataHolder partner, CancellationToken token)
    {
        // Allow the trade partner to do a Ledy swap.
        var config = Hub.Config.Distribution;
        var trade = Hub.Ledy.GetLedyTrade(offered, partner.TrainerOnlineID, config.LedySpecies);
        if (trade != null)
        {
            if (trade.Type == LedyResponseType.AbuseDetected)
            {
                var msg = $"Found {partner.TrainerName} has been detected for abusing Ledy trades.";
                if (AbuseSettings.EchoNintendoOnlineIDLedy)
                    msg += $"\nID: {partner.TrainerOnlineID}";
                if (!string.IsNullOrWhiteSpace(AbuseSettings.LedyAbuseEchoMention))
                    msg = $"{AbuseSettings.LedyAbuseEchoMention} {msg}";
                EchoUtil.Echo(msg);

                return (toSend, PokeTradeResult.SuspiciousActivity);
            }

            toSend = trade.Receive;
            poke.TradeData = toSend;

            await poke.SendNotification(this, "Injecting the requested Pokémon.").ConfigureAwait(false);
            await SetBoxPokemonAbsolute(BoxStartOffset, toSend, token, sav).ConfigureAwait(false);
        }
        else if (config.LedyQuitIfNoMatch)
        {
            var nickname = offered.IsNicknamed ? $" (Nickname: \"{offered.Nickname}\")" : string.Empty;
            await poke.SendNotification(this, $"No match found for the offered {GetSpeciesName(offered.Species)}{nickname}.").ConfigureAwait(false);
            return (toSend, PokeTradeResult.TrainerRequestBad);
        }

        return (toSend, PokeTradeResult.Success);
    }

    private void WaitAtBarrierIfApplicable(CancellationToken token)
    {
        if (!ShouldWaitAtBarrier)
            return;
        var opt = Hub.Config.Distribution.SynchronizeBots;
        if (opt == BotSyncOption.NoSync)
            return;

        var timeoutAfter = Hub.Config.Distribution.SynchronizeTimeout;
        if (FailedBarrier == 1) // failed last iteration
            timeoutAfter *= 2; // try to re-sync in the event things are too slow.

        var result = Hub.BotSync.Barrier.SignalAndWait(TimeSpan.FromSeconds(timeoutAfter), token);

        if (result)
        {
            FailedBarrier = 0;
            return;
        }

        FailedBarrier++;
        Log($"Barrier sync timed out after {timeoutAfter} seconds. Continuing.");
    }

    /// <summary>
    /// Checks if the barrier needs to get updated to consider this bot.
    /// If it should be considered, it adds it to the barrier if it is not already added.
    /// If it should not be considered, it removes it from the barrier if not already removed.
    /// </summary>
    private void UpdateBarrier(bool shouldWait)
    {
        if (ShouldWaitAtBarrier == shouldWait)
            return; // no change required

        ShouldWaitAtBarrier = shouldWait;
        if (shouldWait)
        {
            Hub.BotSync.Barrier.AddParticipant();
            Log($"Joined the Barrier. Count: {Hub.BotSync.Barrier.ParticipantCount}");
        }
        else
        {
            Hub.BotSync.Barrier.RemoveParticipant();
            Log($"Left the Barrier. Count: {Hub.BotSync.Barrier.ParticipantCount}");
        }
    }
}
