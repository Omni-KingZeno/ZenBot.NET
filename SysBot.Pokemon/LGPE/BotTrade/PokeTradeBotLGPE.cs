using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using PKHeX.Core;
using PKHeX.Core.Searching;
using SysBot.Base;
using static SysBot.Base.SwitchButton;
using static SysBot.Pokemon.PokeDataOffsetsLGPE;

namespace SysBot.Pokemon;

public class PokeTradeBotLGPE(PokeTradeHub<PB7> hub, PokeBotState cfg) : PokeRoutineExecutor7LGPE(cfg), ICountBot
{
    private readonly TradeSettings TradeSettings = hub.Config.Trade;
    private readonly TradeAbuseSettings AbuseSettings = hub.Config.TradeAbuse;
    public ICountSettings Counts => TradeSettings;

    /// <summary>
    /// Folder to dump received trade data to.
    /// </summary>
    /// <remarks>If null, will skip dumping.</remarks>
    private readonly IDumper DumpSetting = hub.Config.Folder;

    /// <summary>
    /// Synchronized start for multiple bots.
    /// </summary>
    public bool ShouldWaitAtBarrier { get; private set; }

    /// <summary>
    /// Tracks failed synchronized starts to attempt to re-sync.
    /// </summary>
    public int FailedBarrier { get; private set; }

    public override async Task MainLoop(CancellationToken token)
    {
        try
        {
            await InitializeHardware(hub.Config.Trade, token).ConfigureAwait(false);

            Log("Identifying trainer data of the host console.");
            var sav = await IdentifyTrainer(token).ConfigureAwait(false);
            RecentTrainerCache.SetRecentTrainer(sav);

            Log($"Starting main {nameof(PokeTradeBotLGPE)} loop.");
            await InnerLoop(sav, token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Log(e.Message);
        }

        Log($"Ending {nameof(PokeTradeBotLGPE)} loop.");
        await HardStop().ConfigureAwait(false);
    }

    public override async Task HardStop()
    {
        UpdateBarrier(false);
        await CleanExit(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task InnerLoop(SAV7b sav, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            Config.IterateNextRoutine();
            var task = Config.CurrentRoutineType switch
            {
                PokeRoutineType.Idle => DoNothing(token),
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
                var attempts = hub.Config.Timings.ReconnectAttempts;
                var delay = hub.Config.Timings.ExtraReconnectDelay;
                var protocol = Config.Connection.Protocol;
                if (!await TryReconnect(attempts, delay, protocol, token).ConfigureAwait(false))
                    return;
            }
        }
    }

    private async Task DoNothing(CancellationToken token)
    {
        int waitCounter = 0;
        while (!token.IsCancellationRequested && Config.NextRoutineType == PokeRoutineType.Idle)
        {
            if (waitCounter == 0)
                Log("No task assigned. Waiting for new task assignment.");
            waitCounter++;
            if (waitCounter % 10 == 0 && hub.Config.AntiIdle)
                await Click(B, 1_000, token).ConfigureAwait(false);
            else
                await Task.Delay(1_000, token).ConfigureAwait(false);
        }
    }

    private async Task DoTrades(SAV7b sav, CancellationToken token)
    {
        var type = Config.CurrentRoutineType;
        int waitCounter = 0;
        while (!token.IsCancellationRequested && Config.NextRoutineType == type)
        {
            var (detail, priority) = GetTradeData(type);
            if (detail is null)
            {
                await WaitForQueueStep(waitCounter++, token).ConfigureAwait(false);
                continue;
            }
            waitCounter = 0;

            detail.IsProcessing = true;
            string tradetype = $" ({detail.Type})";
            Log($"Starting next {type}{tradetype} Bot Trade. Getting data...");
            hub.Config.Stream.StartTrade(this, detail, hub);
            hub.Queues.StartTrade(this, detail);

            await PerformTrade(sav, detail, type, priority, token).ConfigureAwait(false);
        }
    }

    private async Task WaitForQueueStep(int waitCounter, CancellationToken token)
    {
        if (waitCounter == 0)
        {
            // Updates the assets.
            hub.Config.Stream.IdleAssets(this);
            Log("Nothing to check, waiting for new users...");
        }

        const int interval = 10;
        if (waitCounter % interval == interval - 1 && hub.Config.AntiIdle)
            await Click(B, 1_000, token).ConfigureAwait(false);
        await Task.Delay(1_000, token).ConfigureAwait(false);
    }

    protected virtual (PokeTradeDetail<PB7>? detail, uint priority) GetTradeData(PokeRoutineType type)
    {
        if (hub.Queues.TryDequeue(type, out var detail, out var priority))
            return (detail, priority);
        if (hub.Queues.TryDequeueLedy(out detail))
            return (detail, PokeTradePriorities.TierFree);
        return (null, PokeTradePriorities.TierFree);
    }

    private async Task PerformTrade(SAV7b sav, PokeTradeDetail<PB7> detail, PokeRoutineType type, uint priority, CancellationToken token)
    {
        PokeTradeResult result;
        try
        {
            result = await PerformLinkCodeTrade(sav, detail, token).ConfigureAwait(false);
            if (result is PokeTradeResult.Success)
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

    private async Task HandleAbortedTrade(PokeTradeDetail<PB7> detail, PokeRoutineType type, uint priority, PokeTradeResult result)
    {
        detail.IsProcessing = false;
        if (result.ShouldAttemptRetry() && detail.Type != PokeTradeType.Random && !detail.IsRetry)
        {
            detail.IsRetry = true;
            hub.Queues.Enqueue(type, detail, Math.Min(priority, PokeTradePriorities.Tier2));
            await detail.SendNotification(this, "Oops! Something happened. I'll requeue you for another attempt.").ConfigureAwait(false);
        }
        else
        {
            await detail.SendNotification(this, $"Oops! Something happened. Canceling the trade: {result}.").ConfigureAwait(false);
            await detail.TradeCanceled(this, result).ConfigureAwait(false);
        }
    }

    private async Task<PokeTradeResult> PerformLinkCodeTrade(SAV7b sav, PokeTradeDetail<PB7> poke, CancellationToken token)
    {
        // Update Barrier Settings
        UpdateBarrier(poke.IsSynchronized);
        await poke.TradeInitialize(this).ConfigureAwait(false);
        hub.Config.Stream.EndEnterCode(this);

        var toSend = poke.TradeData;
        if (toSend.Species != 0)
            await SetBoxPokemon(toSend, 0, 0, token).ConfigureAwait(false);

        if (!await IsOnOverworld(token).ConfigureAwait(false))
        {
            await ExitTrade(true, token).ConfigureAwait(false);
            return PokeTradeResult.RecoverStart;
        }

        Log("Opening menu...");
        await Click(X, 2000, token).ConfigureAwait(false);
        while (await GetCurrentScreen(4, token).ConfigureAwait(false) is not ScreenScenario.Menu)
        {
            await Click(B, 2000, token).ConfigureAwait(false);
            await Click(X, 2000, token).ConfigureAwait(false);
        }

        Log("Selecting communicate...");
        await SetStick(SwitchStick.RIGHT, 30000, 0, 0, token).ConfigureAwait(false);
        await SetStick(SwitchStick.RIGHT, 0, 0, 0, token).ConfigureAwait(false);

        while (await GetCurrentScreen(2, token).ConfigureAwait(false) is ScreenScenario.Menu ||
               await GetCurrentScreen(4, token).ConfigureAwait(false) is ScreenScenario.WaitingToTrade)
        {
            await Click(A, 1000, token).ConfigureAwait(false);
            if (await GetCurrentScreen(2, token).ConfigureAwait(false) is ScreenScenario.Save or ScreenScenario.Save2)
            {
                while (!await IsOnOverworld(token).ConfigureAwait(false))
                    await Click(B, 1000, token).ConfigureAwait(false);

                await Click(X, 2000, token).ConfigureAwait(false);

                Log("Opening menu");
                while (await GetCurrentScreen(4, token).ConfigureAwait(false) is not ScreenScenario.Menu)
                {
                    await Click(B, 2000, token).ConfigureAwait(false);
                    await Click(X, 2000, token).ConfigureAwait(false);
                }

                Log("Selecting communicate");
                await SetStick(SwitchStick.RIGHT, 30000, 0, 0, token).ConfigureAwait(false);
                await SetStick(SwitchStick.RIGHT, 0, 0, 0, token).ConfigureAwait(false);
            }
        }

        await Task.Delay(2000, token);
        Log("Selecting faraway connection");
        await SetStick(SwitchStick.RIGHT, 0, -30000, 0, token).ConfigureAwait(false);
        await SetStick(SwitchStick.RIGHT, 0, 0, 0, token).ConfigureAwait(false);
        await Click(A, 10000, token).ConfigureAwait(false);

        await Click(A, 1000, token).ConfigureAwait(false);

        var lastOffered = poke.Type == PokeTradeType.Clone
            ? await Connection.ReadBytesAsync(TradePartnerPokemonOffset, 8, token).ConfigureAwait(false)
            : [];

        var codes = poke.PictoCodes;
        Log($"Entering Link Trade Code: {string.Join("-", codes.Select(c => c.ToString()))}");
        await EnterLinkCode(codes, token).ConfigureAwait(false);

        // Wait for Barrier to trigger all bots simultaneously.
        WaitAtBarrierIfApplicable(token);
        await poke.TradeSearching(this).ConfigureAwait(false);

        Log($"Searching for user {poke.Trainer.TrainerName}");
        await Task.Delay(3000, token);
        var btimeout = new Stopwatch();
        var tradeMaxWaitTime = hub.Config.Trade.TradeWaitTime * 1_000;
        btimeout.Restart();

        while (await IsInWaitingScreen(token).ConfigureAwait(false))
        {
            await Task.Delay(100, token);
            if (btimeout.ElapsedMilliseconds >= tradeMaxWaitTime)
            {
                await poke.TradeCanceled(this, PokeTradeResult.NoTrainerFound).ConfigureAwait(false);
                var msg = $"{poke.Trainer.TrainerName} not found";
                Log(msg);
                await poke.SendNotification(this, msg).ConfigureAwait(false);
                await ExitTrade(false, token).ConfigureAwait(false);
                hub.Config.Stream.EndEnterCode(this);
                return PokeTradeResult.NoTrainerFound;
            }
        }

        await Task.Delay(10000, token);
        var tradePartner = await GetTradePartnerInfo(sav, token).ConfigureAwait(false);
        if (!IsValidTradePartner(sav, tradePartner.OT, tradePartner.SID7))
        {
            await poke.TradeCanceled(this, PokeTradeResult.NoTrainerFound).ConfigureAwait(false);
            Log($"{poke.Trainer.TrainerName} not found");

            await ExitTrade(false, token).ConfigureAwait(false);
            hub.Config.Stream.EndEnterCode(this);
            return PokeTradeResult.NoTrainerFound;
        }

        var trainerNID = ulong.Parse(tradePartner.SyncID, NumberStyles.HexNumber);
        RecordUtil<PokeTradeBotLGPE>.Record($"Initiating\t{trainerNID:X16}\t{tradePartner.OT}\t{poke.Trainer.TrainerName}\t{poke.Trainer.ID}\t{poke.Id}\t{toSend.EncryptionConstant:X8}");
        var message = $"Found Link Trade partner: {tradePartner.OT}-{tradePartner.TID7:000000} (ID: {trainerNID})";
        Log(message);
        poke.PartnerName = tradePartner.OT;

        var partnerCheck = await CheckPartnerReputation(this, poke, trainerNID, tradePartner.OT, AbuseSettings, token);
        if (partnerCheck != PokeTradeResult.Success)
        {
            await ExitTrade(false, token).ConfigureAwait(false);
            return partnerCheck;
        }

        if (poke.Type == PokeTradeType.Dump)
        {
            await poke.SendNotification(this, message).ConfigureAwait(false);
            var result = await ProcessDumpTradeAsync(poke, token).ConfigureAwait(false);
            await ExitTrade(false, token).ConfigureAwait(false);
            return result;
        }

        if (poke.Type == PokeTradeType.Clone)
        {
            await poke.SendNotification(this, $"{message}. Waiting for a Pokémon...").ConfigureAwait(false);

            var tradeOffered = await ReadUntilChanged(TradePartnerPokemonOffset, lastOffered, 10_000, 0_500, token).ConfigureAwait(false);
            if (!tradeOffered)
            {
                await ExitTrade(false, token).ConfigureAwait(false);
                return PokeTradeResult.TrainerTooSlow;
            }

            var offered = await ReadUntilPresent(TradePartnerPokemonOffset, 25_000, 1_000, token).ConfigureAwait(false);
            var oldEC = await Connection.ReadBytesAsync(TradePartnerPokemonOffset, 8, token).ConfigureAwait(false);
            if (offered is null || offered.Species == 0 || !offered.ChecksumValid)
            {
                Log("Trade ended because a valid Pokémon was not offered.");
                await ExitTrade(false, token).ConfigureAwait(false);
                return PokeTradeResult.TrainerTooSlow;
            }

            (toSend, PokeTradeResult update) = await HandleClone(poke, offered, oldEC, token).ConfigureAwait(false);
            if (update != PokeTradeResult.Success)
            {
                await ExitTrade(false, token).ConfigureAwait(false);
                return update;
            }
        }
        else
        {
            await poke.SendNotification(this, message).ConfigureAwait(false);

            if (hub.Config.Trade.UseTradePartnerDetails && TradeExtensions<PB7>.TrySetPartnerDetails(this, tradePartner, poke, hub.Config, out var toSendEdited))
            {
                // Wait until the Trade Box screen is active so TradeBoxSlot1Offset (0xAD5DEB50) is allocated.
                var boxWait = Stopwatch.StartNew();
                while (await GetCurrentScreen(2, token).ConfigureAwait(false) is not ScreenScenario.Box)
                {
                    if (await IsOnOverworld(token).ConfigureAwait(false))
                        return PokeTradeResult.TrainerLeft;
                    if (boxWait.ElapsedMilliseconds >= 15_000)
                        break;
                    await Task.Delay(250, token).ConfigureAwait(false);
                }

                var screen = await GetCurrentScreen(2, token).ConfigureAwait(false);
                if (screen is ScreenScenario.Box)
                {
                    toSend = toSendEdited;
                    await InjectTradeBoxSlot1(toSendEdited, token).ConfigureAwait(false);
                }
                else
                {
                    Log($"Skipping Trade Box injection: expected Box screen, got {screen}.");
                }
            }
        }

        while (await GetCurrentScreen(2, token).ConfigureAwait(false) is ScreenScenario.Box)
            await Click(A, 1000, token).ConfigureAwait(false);

        if (poke.Type != PokeTradeType.Clone)
        {
            await poke.SendNotification(this, "Waiting for you to select your trade Pokémon...").ConfigureAwait(false);
            Log("Waiting for trade partner to select a Pokémon...");
            var waitResult = await WaitForTradePartnerSelection(token).ConfigureAwait(false);
            if (waitResult != PokeTradeResult.Success)
            {
                if (waitResult == PokeTradeResult.TrainerLeft)
                    Log("Trade canceled because trainer left the trade.");
                await ExitTrade(false, token).ConfigureAwait(false);
                return waitResult;
            }
        }

        var tradeResult = await ConfirmAndStartTrading(toSend, 0, token).ConfigureAwait(false);
        if (tradeResult != PokeTradeResult.Success)
        {
            if (tradeResult == PokeTradeResult.TrainerLeft)
                Log("Trade canceled because trainer left the trade.");
            await ExitTrade(false, token).ConfigureAwait(false);
            return tradeResult;
        }

        if (token.IsCancellationRequested)
        {
            await ExitTrade(false, token).ConfigureAwait(false);
            return PokeTradeResult.ExceptionInternal;
        }
        //trade was successful
        var received = await ReadBoxPokemon(0, 0, token).ConfigureAwait(false);
        // Pokémon in b1s1 is same as the one they were supposed to receive (was never sent).
        if (poke.Type != PokeTradeType.Clone && SearchUtil.HashByDetails(received) == SearchUtil.HashByDetails(toSend) && received.Checksum == toSend.Checksum)
        {
            Log("User did not complete the trade.");
            await ExitTrade(false, token).ConfigureAwait(false);
            return PokeTradeResult.TrainerTooSlow;
        }

        // As long as we got rid of our inject in b1s1, assume the trade went through.
        Log("User completed the trade.");
        await poke.TradeFinished(this, received).ConfigureAwait(false);

        // Only log if we completed the trade.
        UpdateCountsAndExport(poke, received, toSend);

        // Log for Trade Abuse tracking.
        LogSuccessfulTrades(poke, trainerNID, tradePartner.OT);

        // Still need to wait out the trade animation.
        for (var i = 0; i < 30; i++)
            await Click(B, 0_500, token).ConfigureAwait(false);

        await ExitTrade(false, token).ConfigureAwait(false);
        return PokeTradeResult.Success;
    }

    private void UpdateCountsAndExport(PokeTradeDetail<PB7> poke, PB7 received, PB7 toSend)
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

    private async Task<PokeTradeResult> WaitForTradePartnerSelection(CancellationToken token)
    {
        const int noSelectionTimeoutMs = 15_000;
        const int selectionSettleMs = 3_000;
        const int partnerHeaderOffset = (int)(TradePartnerPokemonOffset - TradeUpdateCounterOffset);
        const int partnerHeaderLength = 8;
        const int snapshotSize = partnerHeaderOffset + partnerHeaderLength;

        var maxWaitMs = Math.Max(hub.Config.Trade.TradeWaitTime * 1_000, noSelectionTimeoutMs);

        var initialSnapshot = Require(await Connection.ReadBytesAsync(TradeUpdateCounterOffset, snapshotSize, token).ConfigureAwait(false), snapshotSize);
        var lastUpdateCounter = BitConverter.ToUInt32(initialSnapshot, 0);
        var lastPartnerHeader = initialSnapshot[partnerHeaderOffset..snapshotSize];

        var waitTimer = Stopwatch.StartNew();
        var settleTimer = new Stopwatch();
        bool partnerSelectionChanged = false;

        while (waitTimer.ElapsedMilliseconds < maxWaitMs)
        {
            if (await IsOnOverworld(token).ConfigureAwait(false) ||
                await GetCurrentScreen(2, token).ConfigureAwait(false) is ScreenScenario.Box or ScreenScenario.Menu)
            {
                return PokeTradeResult.TrainerLeft;
            }

            var currentSnapshot = Require(await Connection.ReadBytesAsync(TradeUpdateCounterOffset, snapshotSize, token).ConfigureAwait(false), snapshotSize);
            var currentUpdateCounter = BitConverter.ToUInt32(currentSnapshot, 0);
            if (currentUpdateCounter != lastUpdateCounter || !currentSnapshot.AsSpan(partnerHeaderOffset, partnerHeaderLength).SequenceEqual(lastPartnerHeader))
            {
                lastUpdateCounter = currentUpdateCounter;
                currentSnapshot.AsSpan(partnerHeaderOffset, partnerHeaderLength).CopyTo(lastPartnerHeader);
                partnerSelectionChanged = true;
                settleTimer.Restart();
            }

            if (partnerSelectionChanged && settleTimer.ElapsedMilliseconds >= selectionSettleMs)
            {
                var partnerPokemon = await ReadPokemon(TradePartnerPokemonOffset, token).ConfigureAwait(false);
                if (partnerPokemon.Species != 0 && partnerPokemon.ChecksumValid)
                    return PokeTradeResult.Success;
            }

            if (!partnerSelectionChanged && waitTimer.ElapsedMilliseconds >= noSelectionTimeoutMs)
                return PokeTradeResult.Success;

            await Task.Delay(250, token).ConfigureAwait(false);
        }

        return PokeTradeResult.Success;
    }

    private async Task<PokeTradeResult> ConfirmAndStartTrading(PB7 toSend, int slot, CancellationToken token)
    {
        var offeredData = await SwitchConnection.ReadBytesAsync(TradePartnerPokemonOffset, 0x104, token);
        var offered = new PB7(offeredData);
        if (hub.Config.Trade.DisallowTradeEvolve && TradeEvolutions.WillTradeEvolve(offered.Species, offered.Form, offered.HeldItem, toSend.Species))
        {
            Log($"Trade cancelled because trainer offered a {GetSpeciesName(offered.Species)} that would evolve upon trade.");
            return PokeTradeResult.TradeEvolveNotAllowed;
        }
        // We'll keep watching B1S1 for a change to indicate a trade started -> should try quitting at that point.
        var oldEC = await Connection.ReadBytesAsync(GetSlotOffset(0, slot), 8, token).ConfigureAwait(false);
        Log("Confirming and initiating trade.");
        await Click(A, 3_000, token).ConfigureAwait(false);
        for (int i = 0; i < 10; i++)
        {
            if (await GetCurrentScreen(2, token).ConfigureAwait(false) is ScreenScenario.Box or ScreenScenario.Menu)
                return PokeTradeResult.TrainerLeft;

            await Click(A, 1_500, token).ConfigureAwait(false);
        }

        var tradeCounter = 0;
        Log("Checking for received pokemon in slot 1...");
        while (true)
        {

            var newEC = await Connection.ReadBytesAsync(GetSlotOffset(0, slot), 8, token).ConfigureAwait(false);
            if (!newEC.SequenceEqual(oldEC))
            {
                Log("Change detected in slot 1.");
                await Task.Delay(15_000, token).ConfigureAwait(false);
                return PokeTradeResult.Success;
            }

            tradeCounter++;

            if (tradeCounter >= hub.Config.Trade.MaxTradeConfirmTime)
            {
                // If we don't detect a B1S1 change, the trade didn't go through in that time.
                Log("did not detect a change in slot 1.");
                return PokeTradeResult.TrainerTooSlow;
            }

            if (await IsOnOverworld(token).ConfigureAwait(false))
                return PokeTradeResult.TrainerLeft;
            await Task.Delay(1000, token);
        }
    }

    private async Task InjectTradeBoxSlot1(PB7 pk, CancellationToken token)
    {
        // Move cursor off Slot 1, write the 232-byte encrypted PB7 to the live Trade Box working copy,
        // then return to Slot 1 so the trade UI refreshes its selection data.
        await SetStick(SwitchStick.RIGHT, 30000, 0, 200, token).ConfigureAwait(false);
        await SetStick(SwitchStick.RIGHT, 0, 0, 500, token).ConfigureAwait(false);
        await SetTradeBoxPokemon(pk, token).ConfigureAwait(false);
        await Task.Delay(250, token).ConfigureAwait(false);
        await SetStick(SwitchStick.RIGHT, -30000, 0, 200, token).ConfigureAwait(false);
        await SetStick(SwitchStick.RIGHT, 0, 0, 500, token).ConfigureAwait(false);
    }

    private async Task<(PB7 toSend, PokeTradeResult check)> HandleClone(PokeTradeDetail<PB7> poke, PB7 offered, byte[] oldEC, CancellationToken token)
    {
        if (hub.Config.Discord.ReturnPKMs)
            await poke.SendNotification(this, offered, "Here's what you showed me!").ConfigureAwait(false);

        var la = new LegalityAnalysis(offered);
        if (!la.Valid)
        {
            Log($"Clone request (from {poke.Trainer.TrainerName}) has detected an invalid Pokémon: {GetSpeciesName(offered.Species)}.");
            if (DumpSetting.Dump && !string.IsNullOrEmpty(DumpSetting.DumpFolder))
                DumpPokemon(DumpSetting.DumpFolder, "hacked", offered);

            var report = la.Report();
            Log(report);
            await poke.SendNotification(this, "This Pokémon is not legal per PKHeX's legality checks. I am forbidden from cloning this. Exiting trade.").ConfigureAwait(false);
            await poke.SendNotification(this, report).ConfigureAwait(false);

            return (offered, PokeTradeResult.IllegalTrade);
        }

        var clone = offered.Clone();
        var cloneSpecies = GetSpeciesName(clone.Species);
        await poke.SendNotification(this, $"**Cloned your {cloneSpecies}!**\nNow press B to cancel your offer and trade me a Pokémon you don't want.").ConfigureAwait(false);
        Log($"Cloned a {cloneSpecies}. Waiting for user to change their Pokémon...");

        // Separate this out from WaitForPokemonChanged since we compare to old EC from original read.
        var partnerFound = await ReadUntilChanged(TradePartnerPokemonOffset, oldEC, 15_000, 0_200, token).ConfigureAwait(false);
        if (!partnerFound)
        {
            await poke.SendNotification(this, "**HEY CHANGE IT NOW OR I AM LEAVING!!!**").ConfigureAwait(false);
            // They get one more chance.
            partnerFound = await ReadUntilChanged(TradePartnerPokemonOffset, oldEC, 15_000, 0_200, token).ConfigureAwait(false);
        }

        var pk2 = await ReadUntilPresent(TradePartnerPokemonOffset, 25_000, 1_000, token).ConfigureAwait(false);
        if (!partnerFound || pk2 is null || SearchUtil.HashByDetails(pk2) == SearchUtil.HashByDetails(offered))
        {
            Log("Trade partner did not change their Pokémon.");
            return (offered, PokeTradeResult.TrainerTooSlow);
        }

        await InjectTradeBoxSlot1(clone, token).ConfigureAwait(false);
        return (clone, PokeTradeResult.Success);
    }

    private async Task<PokeTradeResult> ProcessDumpTradeAsync(PokeTradeDetail<PB7> detail, CancellationToken token)
    {
        await detail.SendNotification(this, "Highlight the Pokemon in your box, you have 30 seconds").ConfigureAwait(false);
        var offered = await ReadPokemon(TradePartnerPokemonOffset, token).ConfigureAwait(false);
        await detail.SendNotification(this, offered, "Here's what you showed me!").ConfigureAwait(false);

        if (DumpSetting.Dump)
            DumpPokemon(DumpSetting.DumpFolder, detail.Type.ToString().ToLower(), offered);

        var quicktime = new Stopwatch();
        quicktime.Restart();
        while (quicktime.ElapsedMilliseconds <= 30_000)
        {
            var newOffered = await ReadPokemon(TradePartnerPokemonOffset, token).ConfigureAwait(false);
            if (SearchUtil.HashByDetails(offered) != SearchUtil.HashByDetails(newOffered))
            {
                await detail.SendNotification(this, newOffered, "Here's the pokemon you showed me").ConfigureAwait(false);
                offered = newOffered;

                if (DumpSetting.Dump)
                    DumpPokemon(DumpSetting.DumpFolder, detail.Type.ToString().ToLower(), offered);
            }
        }
        await detail.SendNotification(this, "Time is up!").ConfigureAwait(false);
        return PokeTradeResult.Success;
    }

    private async Task EnterLinkCode(PictoCode[] codes, CancellationToken token)
    {
        int currentPosition = 0;

        foreach (PictoCode code in codes)
        {
            int targetPosition = (int)code;
            await SelectPicto(currentPosition, targetPosition, token).ConfigureAwait(false);

            await Click(A, 200, token).ConfigureAwait(false);
            await Task.Delay(200, token).ConfigureAwait(false);

            currentPosition = targetPosition;
        }
    }

    private async Task SelectPicto(int currentPosition, int targetPosition, CancellationToken token)
    {
        if (currentPosition == targetPosition)
            return;

        int delay = hub.Config.Timings.KeypressTime;
        int currentRow = (currentPosition >= 5) ? 1 : 0;
        int currentColumn = currentPosition % 5;
        int targetRow = (targetPosition >= 5) ? 1 : 0;
        int targetColumn = targetPosition % 5;

        if (currentRow != targetRow)
        {
            var vDirection = (targetRow > currentRow) ? -30000 : 30000;
            await SetStick(SwitchStick.RIGHT, 0, (short)vDirection, 0, token).ConfigureAwait(false);
            await SetStick(SwitchStick.RIGHT, 0, 0, delay, token).ConfigureAwait(false);
            await Task.Delay(100, token).ConfigureAwait(false);
        }

        if (currentColumn != targetColumn)
        {
            var hDirection = (targetColumn > currentColumn) ? 30000 : -30000;
            int steps = Math.Abs(targetColumn - currentColumn);
            for (int i = 0; i < steps; i++)
            {
                await SetStick(SwitchStick.RIGHT, (short)hDirection, 0, 0, token).ConfigureAwait(false);
                await SetStick(SwitchStick.RIGHT, 0, 0, delay, token).ConfigureAwait(false);
                await Task.Delay(100, token).ConfigureAwait(false);
            }
        }
    }

    private async Task<TradePartnerLGPE> GetTradePartnerInfo(SAV7b host, CancellationToken token)
    {
        // We're able to see both users' MyStatus, but one of them will be ourselves.
        var partner = await GetTradePartnerMyStatus(Trader1MyStatusOffset, token).ConfigureAwait(false);
        if (!IsValidTradePartner(host, partner.OT, partner.DisplaySID))
            partner = await GetTradePartnerMyStatus(Trader2MyStatusOffset, token).ConfigureAwait(false);
        return new TradePartnerLGPE(partner);
    }

    private static bool IsValidTradePartner(SAV7b host, string partnerOT, uint partnerSID) =>
        !((partnerOT == host.OT && partnerSID == host.DisplaySID) || (partnerOT == string.Empty && partnerSID == 0));

    private void WaitAtBarrierIfApplicable(CancellationToken token)
    {
        if (!ShouldWaitAtBarrier)
            return;
        var opt = hub.Config.Distribution.SynchronizeBots;
        if (opt == BotSyncOption.NoSync)
            return;

        var timeoutAfter = hub.Config.Distribution.SynchronizeTimeout;
        if (FailedBarrier == 1) // failed last iteration
            timeoutAfter *= 2; // try to re-sync in the event things are too slow.

        var result = hub.BotSync.Barrier.SignalAndWait(TimeSpan.FromSeconds(timeoutAfter), token);

        if (result)
        {
            FailedBarrier = 0;
            return;
        }

        FailedBarrier++;
        Log($"Barrier sync timed out after {timeoutAfter} seconds. Continuing.");
    }

    private void UpdateBarrier(bool shouldWait)
    {
        if (ShouldWaitAtBarrier == shouldWait)
            return; // no change required

        ShouldWaitAtBarrier = shouldWait;
        if (shouldWait)
        {
            hub.BotSync.Barrier.AddParticipant();
            Log($"Joined the Barrier. Count: {hub.BotSync.Barrier.ParticipantCount}");
        }
        else
        {
            hub.BotSync.Barrier.RemoveParticipant();
            Log($"Left the Barrier. Count: {hub.BotSync.Barrier.ParticipantCount}");
        }
    }

    private async Task ExitTrade(bool unexpected, CancellationToken token)
    {
        if (unexpected)
            Log("Unexpected behavior, recovering position.");

        int ctr = 120_000;
        while (!await IsOnOverworld(token).ConfigureAwait(false))
        {
            if (ctr < 0)
            {
                await RestartGameLGPE(hub.Config, token).ConfigureAwait(false);
                return;
            }

            await Click(B, 1_000, token).ConfigureAwait(false);
            if (await IsOnOverworld(token).ConfigureAwait(false))
                return;

            await Click(await GetCurrentScreen(2, token).ConfigureAwait(false)
                is ScreenScenario.Box or ScreenScenario.YesNoSelector ? A : B, 1_000, token).ConfigureAwait(false);

            if (await IsOnOverworld(token).ConfigureAwait(false))
                return;

            await Click(B, 1_000, token).ConfigureAwait(false);
            if (await IsOnOverworld(token).ConfigureAwait(false))
                return;

            ctr -= 3_000;
        }
    }
}
