using System.Buffers.Binary;
using System.Text.Json;
using FluentAssertions;
using PKHeX.Core;
using SysBot.Base;
using SysBot.Pokemon;
using Xunit;

namespace SysBot.Tests;

public class PokeHubTests
{
    [Fact]
    public void TestHub() => Test<PK8>();

    [Fact]
    public void TestMultiGameProgramConfigRoundTrip()
    {
        var cfg = new ProgramConfig
        {
            Hub = { Mode = GameMode.LZA },
            Bots =
            [
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "192.168.0.10", Port = 6000 }, Mode = GameMode.LZA, InitialRoutine = PokeRoutineType.FlexTrade },
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "192.168.0.11", Port = 6000 }, Mode = GameMode.SV, InitialRoutine = PokeRoutineType.LinkTrade },
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "192.168.0.12", Port = 6000 }, Mode = null, InitialRoutine = PokeRoutineType.FlexTrade },
            ],
        };

        cfg.EnsurePrimaryHubSynced();
        var lzaGame = cfg.GetProfileSettings(GameMode.LZA);
        lzaGame.Token = "lza-token";
        lzaGame.HelloResponse = "Dede {0}!";
        lzaGame.TradeEmbedSettings.UsePlusMoveEmoji = true;
        lzaGame.Distribution.DistributeWhileIdle = true;
        lzaGame.Timings.ExtraTimeLoadGame = 500;
        lzaGame.Queues.CanQueue = true;
        lzaGame.ItemTradeSpecies = Species.Pikachu;

        var svGame = cfg.GetProfileSettings(GameMode.SV);
        svGame.Token = "sv-token";
        svGame.HelloResponse = "Hi {0}!";
        svGame.TradeEmbedSettings.UseTeraEmoji = true;
        svGame.Distribution.DistributeWhileIdle = false;
        svGame.Distribution.SurpriseTradeWhileIdle = true;
        svGame.Timings.ExtraTimeLoadGame = 1500;
        svGame.Queues.CanQueue = false;
        svGame.ItemTradeSpecies = Species.Lechonk;

        cfg.Hub.Discord.DonationLink = "https://example.com/donate";
        cfg.Hub.Folder.DistributeFolder = "shared-distribute";

        var json = JsonSerializer.Serialize(cfg, ProgramConfigContext.Default.ProgramConfig);
        var loaded = JsonSerializer.Deserialize(json, ProgramConfigContext.Default.ProgramConfig);

        loaded.Should().NotBeNull();
        loaded!.EnsurePrimaryHubSynced();
        loaded.Bots.Should().HaveCount(3);
        loaded.Bots[0].Mode.Should().Be(GameMode.LZA);
        loaded.Bots[1].Mode.Should().Be(GameMode.SV);
        loaded.Bots[2].Mode.Should().BeNull();

        var builtLza = loaded.BuildHubConfig(GameMode.LZA);
        var builtSv = loaded.BuildHubConfig(GameMode.SV);

        builtLza.Discord.Token.Should().Be("lza-token");
        builtSv.Discord.Token.Should().Be("sv-token");
        builtLza.Discord.HelloResponse.Should().Be("Dede {0}!");
        builtSv.Discord.HelloResponse.Should().Be("Hi {0}!");
        builtLza.Discord.TradeEmbedSettings.UsePlusMoveEmoji.Should().BeTrue();
        builtSv.Discord.TradeEmbedSettings.UsePlusMoveEmoji.Should().BeFalse();
        builtSv.Discord.TradeEmbedSettings.UseTeraEmoji.Should().BeTrue();
        builtLza.Distribution.DistributeWhileIdle.Should().BeTrue();
        builtSv.Distribution.DistributeWhileIdle.Should().BeFalse();
        builtLza.Distribution.SurpriseTradeWhileIdle.Should().BeFalse();
        builtSv.Distribution.SurpriseTradeWhileIdle.Should().BeTrue();
        builtLza.Timings.ExtraTimeLoadGame.Should().Be(500);
        builtSv.Timings.ExtraTimeLoadGame.Should().Be(1500);
        builtLza.Queues.CanQueue.Should().BeTrue();
        builtSv.Queues.CanQueue.Should().BeFalse();
        builtLza.Trade.ItemTradeSpecies.Should().Be(Species.Pikachu);
        builtSv.Trade.ItemTradeSpecies.Should().Be(Species.Lechonk);
        builtLza.Trade.BannedTradeCodes.Should().BeSameAs(builtSv.Trade.BannedTradeCodes);

        // Shared settings stay shared across games (including by reference for lists/folders).
        builtLza.Discord.DonationLink.Should().Be("https://example.com/donate");
        builtSv.Discord.DonationLink.Should().Be("https://example.com/donate");
        builtLza.Folder.Should().BeSameAs(builtSv.Folder);
        builtLza.TradeAbuse.Should().BeSameAs(builtSv.TradeAbuse);
        builtLza.Discord.UserBlacklist.Should().BeSameAs(builtSv.Discord.UserBlacklist);
    }

    [Fact]
    public void TestMultipleProfilesSameGameMode()
    {
        var cfg = new ProgramConfig
        {
            Hub = { Mode = GameMode.SV },
            Bots =
            [
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "10.0.0.1", Port = 6000 }, Mode = GameMode.SV, Profile = "SV-Main", InitialRoutine = PokeRoutineType.FlexTrade },
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "10.0.0.2", Port = 6000 }, Mode = GameMode.SV, Profile = "SV-Main", InitialRoutine = PokeRoutineType.FlexTrade },
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "10.0.0.3", Port = 6000 }, Mode = GameMode.SV, Profile = "SV-Alt", InitialRoutine = PokeRoutineType.FlexTrade },
            ],
        };

        var mainHub = cfg.GetProfileSettings("SV-Main", GameMode.SV);
        mainHub.Token = "token-sv-main";
        mainHub.HelloResponse = "Main {0}!";

        var altHub = cfg.GetProfileSettings("SV-Alt", GameMode.SV);
        altHub.Token = "token-sv-alt";
        altHub.HelloResponse = "Alt {0}!";
        altHub.Distribution.DistributeWhileIdle = false;

        var json = JsonSerializer.Serialize(cfg, ProgramConfigContext.Default.ProgramConfig);
        var loaded = JsonSerializer.Deserialize(json, ProgramConfigContext.Default.ProgramConfig);

        loaded.Should().NotBeNull();
        loaded!.EnsurePrimaryHubSynced();
        loaded.GetBotProfile(loaded.Bots[0]).Should().Be("SV-Main");
        loaded.GetBotProfile(loaded.Bots[1]).Should().Be("SV-Main");
        loaded.GetBotProfile(loaded.Bots[2]).Should().Be("SV-Alt");
        loaded.GetProfileMode("SV-Main").Should().Be(GameMode.SV);
        loaded.GetProfileMode("SV-Alt").Should().Be(GameMode.SV);

        var builtMain = loaded.BuildHubConfig("SV-Main", GameMode.SV);
        var builtAlt = loaded.BuildHubConfig("SV-Alt", GameMode.SV);

        builtMain.Mode.Should().Be(GameMode.SV);
        builtAlt.Mode.Should().Be(GameMode.SV);
        builtMain.Discord.Token.Should().Be("token-sv-main");
        builtAlt.Discord.Token.Should().Be("token-sv-alt");
        builtMain.Discord.HelloResponse.Should().Be("Main {0}!");
        builtAlt.Discord.HelloResponse.Should().Be("Alt {0}!");
        builtMain.Discord.UserBlacklist.Should().BeSameAs(builtAlt.Discord.UserBlacklist);

        // SyncHubConfig should mutate Discord/Trade in place so live DiscordManager references never go stale.
        var originalDiscordRef = builtMain.Discord;
        var originalTradeRef = builtMain.Trade;
        loaded.Hub.Discord.AllowGlobalSudo = !loaded.Hub.Discord.AllowGlobalSudo;
        loaded.Hub.Trade.TradeWaitTime = 42;
        loaded.SyncHubConfig(builtMain, "SV-Main");

        builtMain.Discord.Should().BeSameAs(originalDiscordRef);
        builtMain.Trade.Should().BeSameAs(originalTradeRef);
        originalDiscordRef.AllowGlobalSudo.Should().Be(loaded.Hub.Discord.AllowGlobalSudo);
        originalTradeRef.TradeWaitTime.Should().Be(42);
    }

    [Fact]
    public void TestProfileSettingsCopier()
    {
        var source = new ProfileHubSettings
        {
            Mode = GameMode.SV,
            Token = "secret-source-token",
            HelloResponse = "Welcome {0}!",
        };
        source.TradeEmbedSettings.MoveTypesEmojiCodes.FireEmojiCode = "<:fire:111>";
        source.TradeEmbedSettings.MoveTypesEmojiCodes.WaterEmojiCode = "<:water:222>";
        source.TradeEmbedSettings.EmbedDisplayedInfo = [DisplayedInfo.SpeciesFormHeldItem, DisplayedInfo.Shiny];
        source.ChannelWhitelist.AllowIfEmpty = false;
        source.ChannelWhitelist.AddIfNew([new RemoteControlAccess { ID = 999, Name = "trades" }]);

        var target = new ProfileHubSettings
        {
            Mode = GameMode.LZA,
            Token = "secret-target-token",
            HelloResponse = "Old {0}",
        };
        var originalWhitelistRef = target.ChannelWhitelist;
        var originalEmojiRef = target.TradeEmbedSettings.MoveTypesEmojiCodes;

        // Protected properties (Mode, Token) must never be copied.
        ProfileSettingsCopier.CopyPropertyPath(source, target, [nameof(ProfileHubSettings.Mode)]).Should().BeFalse();
        ProfileSettingsCopier.CopyPropertyPath(source, target, [nameof(ProfileHubSettings.Token)]).Should().BeFalse();
        target.Mode.Should().Be(GameMode.LZA);
        target.Token.Should().Be("secret-target-token");

        // Nested block copy updates in place and deep-clones without sharing mutable state.
        ProfileSettingsCopier.CopyPropertyPath(source, target, [nameof(ProfileHubSettings.TradeEmbedSettings), nameof(TradeEmbedSettings.MoveTypesEmojiCodes)]).Should().BeTrue();
        target.TradeEmbedSettings.MoveTypesEmojiCodes.Should().BeSameAs(originalEmojiRef);
        target.TradeEmbedSettings.MoveTypesEmojiCodes.FireEmojiCode.Should().Be("<:fire:111>");
        target.TradeEmbedSettings.MoveTypesEmojiCodes.WaterEmojiCode.Should().Be("<:water:222>");
        source.TradeEmbedSettings.MoveTypesEmojiCodes.FireEmojiCode = "<:changed:999>";
        target.TradeEmbedSettings.MoveTypesEmojiCodes.FireEmojiCode.Should().Be("<:fire:111>");

        // Array copy deep-clones without sharing array reference.
        ProfileSettingsCopier.CopyPropertyPath(source, target, [nameof(ProfileHubSettings.TradeEmbedSettings), nameof(TradeEmbedSettings.EmbedDisplayedInfo)]).Should().BeTrue();
        target.TradeEmbedSettings.EmbedDisplayedInfo.Should().Equal(DisplayedInfo.SpeciesFormHeldItem, DisplayedInfo.Shiny);
        target.TradeEmbedSettings.EmbedDisplayedInfo.Should().NotBeSameAs(source.TradeEmbedSettings.EmbedDisplayedInfo);

        // RemoteControlAccessList updates in place while cloning entries.
        ProfileSettingsCopier.CopyPropertyPath(source, target, [nameof(ProfileHubSettings.ChannelWhitelist)]).Should().BeTrue();
        target.ChannelWhitelist.Should().BeSameAs(originalWhitelistRef);
        target.ChannelWhitelist.AllowIfEmpty.Should().BeFalse();
        target.ChannelWhitelist.Contains(999).Should().BeTrue();
        source.ChannelWhitelist.Clear();
        target.ChannelWhitelist.Contains(999).Should().BeTrue();

        // Single leaf property copy works too.
        ProfileSettingsCopier.CopyPropertyPath(source, target, [nameof(ProfileHubSettings.HelloResponse)]).Should().BeTrue();
        target.HelloResponse.Should().Be("Welcome {0}!");
    }

    [Fact]
    public void TestProfileHubVisibility()
    {
        // LGPE-only / non-LGPE distribution settings
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.LGPETradeCode)], GameMode.LGPE).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.LGPETradeCode)], GameMode.SV).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.TradeCode)], GameMode.LGPE).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.TradeCode)], GameMode.LZA).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.LedySpecies)], GameMode.LGPE).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.LedySpecies)], GameMode.SV).Should().BeTrue();

        // SWSH-only profile modules
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.SeedCheckSWSH)], GameMode.SWSH).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.SeedCheckSWSH)], GameMode.SV).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.EncounterSWSH)], GameMode.SWSH).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.EncounterSWSH)], GameMode.LZA).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.RaidSWSH)], GameMode.SWSH).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.RaidSWSH)], GameMode.BDSP).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.StopConditions)], GameMode.SWSH).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.StopConditions)], GameMode.SV).Should().BeFalse();

        // SWSH profile instantiates SWSH modules; non-SWSH profiles keep them null (omitted from JSON).
        var cfg = new ProgramConfig { Hub = { Mode = GameMode.SV } };
        cfg.Hub.SeedCheckSWSH.ShowAllZ3Results = true;
        var svSettings = cfg.GetProfileSettings("SV", GameMode.SV);
        svSettings.SeedCheckSWSH.Should().BeNull();
        svSettings.EncounterSWSH.Should().BeNull();
        svSettings.RaidSWSH.Should().BeNull();
        svSettings.StopConditions.Should().BeNull();

        var swshSettings = cfg.GetProfileSettings("SWSH", GameMode.SWSH);
        swshSettings.SeedCheckSWSH.Should().NotBeNull();
        swshSettings.SeedCheckSWSH!.ShowAllZ3Results.Should().BeTrue();
        swshSettings.EncounterSWSH.Should().NotBeNull();
        swshSettings.RaidSWSH.Should().NotBeNull();
        swshSettings.StopConditions.Should().NotBeNull();

        // BDSP-only settings
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.RemainInUnionRoomBDSP)], GameMode.BDSP).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.RemainInUnionRoomBDSP)], GameMode.SV).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.SurpriseTradeWhileIdle)], GameMode.SV).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.SurpriseTradeWhileIdle)], GameMode.SWSH).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.SurpriseTradeWhileIdle)], GameMode.LZA).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.SurpriseTradeWhileIdle)], GameMode.LGPE).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.SurpriseTradeWhileIdle)], GameMode.BDSP).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Distribution), nameof(DistributionSettings.SurpriseTradeWhileIdle)], GameMode.LA).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Timings), nameof(TimingSettings.ExtraTimeJoinUnionRoom)], GameMode.BDSP).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Timings), nameof(TimingSettings.ExtraTimeJoinUnionRoom)], GameMode.LZA).Should().BeFalse();

        // SV vs LZA embed & timing settings
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.TradeEmbedSettings), nameof(TradeEmbedSettings.TeraTypesEmojiCodes)], GameMode.SV).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.TradeEmbedSettings), nameof(TradeEmbedSettings.TeraTypesEmojiCodes)], GameMode.LZA).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.TradeEmbedSettings), nameof(TradeEmbedSettings.PlusMoveEmojiCode)], GameMode.LZA).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.TradeEmbedSettings), nameof(TradeEmbedSettings.PlusMoveEmojiCode)], GameMode.SV).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Timings), nameof(TimingSettings.ExtraTimeLoadPortal)], GameMode.SV).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Timings), nameof(TimingSettings.ExtraTimeLoadPortal)], GameMode.LZA).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Timings), nameof(TimingSettings.ExtraTimeOpenLinkPlayMenu)], GameMode.LZA).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Timings), nameof(TimingSettings.ExtraTimeOpenLinkPlayMenu)], GameMode.SV).Should().BeFalse();

        // SWSH-only raid/seed-check settings
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Timings), nameof(TimingSettings.ExtraTimeLoadRaid)], GameMode.SWSH).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Timings), nameof(TimingSettings.ExtraTimeLoadRaid)], GameMode.SV).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Queues), nameof(QueueSettings.YieldMultCountSeedCheck)], GameMode.SWSH).Should().BeTrue();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.Queues), nameof(QueueSettings.YieldMultCountSeedCheck)], GameMode.SV).Should().BeFalse();

        // ItemTradeSpecies hidden on LGPE & LA
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.ItemTradeSpecies)], GameMode.LGPE).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.ItemTradeSpecies)], GameMode.LA).Should().BeFalse();
        ProfileHubVisibility.IsPathVisible([nameof(ProfileHubSettings.ItemTradeSpecies)], GameMode.SV).Should().BeTrue();

        // Every GameMode has a defined GameCapabilities entry with consistent flags.
        foreach (var mode in Enum.GetValues<GameMode>())
        {
            var caps = mode.GetCapabilities();
            caps.PKHeXVersion.Should().NotBe(GameVersion.Invalid);
            if (caps.HasHeldItems)
                caps.DefaultItemTradeSpecies.Should().NotBe(Species.None);
        }
        GameMode.SV.HasEggs().Should().BeTrue();
        GameMode.LZA.HasEggs().Should().BeFalse();
        GameMode.LZA.HasHeldItems().Should().BeTrue();
        GameMode.LA.HasHeldItems().Should().BeFalse();
    }

    [Fact]
    public void TestPB7StoredSizeAndResetCP()
    {
        // LGPE's live box working copy only allocates 232 (0xE8) stored bytes; writing all 260 SIZE_STORED bytes corrupts metadata.
        PokeDataOffsetsLGPE.BoxStoredSize.Should().Be(232);
        var pk = new PB7
        {
            EncryptionConstant = 0x12345678,
            Species = (ushort)Species.Pikachu,
            CurrentLevel = 50,
            Stat_CP = 9999,
        };
        pk.SIZE_STORED.Should().Be(260);
        (PokeDataOffsetsLGPE.BoxStoredSize + 0x1C).Should().Be(pk.SIZE_PARTY);

        pk.ResetPartyStats();
        pk.ResetCP();
        pk.RefreshChecksum();
        pk.Stat_CP.Should().Be(pk.CalcCP);
        pk.Stat_CP.Should().NotBe(9999);

        Span<byte> encrypted = stackalloc byte[pk.SIZE_PARTY];
        pk.WriteEncryptedDataParty(encrypted);
        encrypted.Length.Should().Be(PokeDataOffsetsLGPE.BoxFormatSlotSize);

        Span<byte> decrypted = stackalloc byte[pk.SIZE_PARTY];
        pk.WriteDecryptedDataParty(decrypted);
        encrypted.SequenceEqual(decrypted).Should().BeFalse();

        var roundTrip = new PB7(encrypted.ToArray());
        roundTrip.ChecksumValid.Should().BeTrue();
        roundTrip.Species.Should().Be((ushort)Species.Pikachu);
        roundTrip.Stat_CP.Should().Be(pk.CalcCP);
    }

    [Fact]
    public void TestPB7ResetCPMatchesCalcCP()
    {
        var pk = new PB7
        {
            Species = (ushort)Species.Pikachu,
            CurrentLevel = 50,
            Stat_CP = 9999,
        };

        pk.ResetPartyStats();
        pk.ResetCP();

        pk.Stat_CP.Should().Be(pk.CalcCP);
        pk.Stat_CP.Should().NotBe(9999);
    }

    [Fact]
    public void TestSVSurprisePoolAndFactory()
    {
        new BotFactory9SV().SupportsRoutine(PokeRoutineType.SurpriseTrade).Should().BeTrue();

        var cfg = new PokeTradeHubConfig();
        var pool = new SurprisePool<PK9>(cfg);
        pool.TryGetRandomSurprise(out _).Should().BeFalse();

        SurprisePool<PK9>.DisallowRandomRecipientTrade(new PK9 { Species = (ushort)Species.Pikachu, IsEgg = true }).Should().BeTrue();
        SurprisePool<PK9>.DisallowRandomRecipientTrade(new PK9 { Species = (ushort)Species.Koraidon }).Should().BeTrue();
        SurprisePool<PK9>.DisallowRandomRecipientTrade(new PK9 { Species = (ushort)Species.Mew }).Should().BeTrue();
        SurprisePool<PK9>.DisallowRandomRecipientTrade(new PK9 { Species = (ushort)Species.Calyrex, Form = 1 }).Should().BeTrue();

        var allowed = new PK9 { Species = (ushort)Species.Pikachu };
        SurprisePool<PK9>.DisallowRandomRecipientTrade(allowed).Should().BeFalse();

        pool.Add(allowed);
        pool.TryGetRandomSurprise(out var chosen).Should().BeTrue();
        chosen!.Species.Should().Be((ushort)Species.Pikachu);
    }

    [Fact]
    public void TestSVSurpriseTradePointerDetection()
    {
        var offsets = new PokeDataOffsetsSV();
        offsets.SurpriseTradeStatePointer.Should().Equal(0x4739648, 0x34);
        offsets.SurpriseTradeSearchPointer.Should().Equal(0x4739648, 0x40, 0x18);

        PokeRoutineExecutor9SV.ParseSurpriseTradeState(0).Should().Be(PokeRoutineExecutor9SV.SurpriseTradeState.None);
        PokeRoutineExecutor9SV.ParseSurpriseTradeState(0, 0x02).Should().Be(PokeRoutineExecutor9SV.SurpriseTradeState.None);
        PokeRoutineExecutor9SV.ParseSurpriseTradeState(1).Should().Be(PokeRoutineExecutor9SV.SurpriseTradeState.Searching);
        PokeRoutineExecutor9SV.ParseSurpriseTradeState(1, 0x03).Should().Be(PokeRoutineExecutor9SV.SurpriseTradeState.Searching);
        PokeRoutineExecutor9SV.ParseSurpriseTradeState(1, 0x02).Should().Be(PokeRoutineExecutor9SV.SurpriseTradeState.PartnerFound);
        PokeRoutineExecutor9SV.ParseSurpriseTradeState(2).Should().Be(PokeRoutineExecutor9SV.SurpriseTradeState.Completed);
        PokeRoutineExecutor9SV.ParseSurpriseTradeState(2, 0x02).Should().Be(PokeRoutineExecutor9SV.SurpriseTradeState.Completed);
        PokeRoutineExecutor9SV.ParseSurpriseTradeState(2, 0x03).Should().Be(PokeRoutineExecutor9SV.SurpriseTradeState.Completed);
    }

    [Fact]
    public void TestSVSurpriseTradeContinuePromptDetection()
    {
        static void SetPixel(byte[] buf, int w, int x, int y, byte r, byte g, byte b)
        {
            int offset = ((y * w) + x) * 4;
            buf[offset] = r;
            buf[offset + 1] = g;
            buf[offset + 2] = b;
            buf[offset + 3] = 255;
        }

        static byte[] BuildPromptBuffer(int width, int height, bool includeYes = true, bool includeNo = true, bool includeDlg = true)
        {
            var buf = new byte[width * height * 4];
            int pyYes = (425 * height) / 720;
            int pyNo = (480 * height) / 720;
            int pyDlg = (615 * height) / 720;

            int[] optionX = [1060, 1100, 1130];
            foreach (var refX in optionX)
            {
                int px = (refX * width) / 1280;
                if (includeYes)
                    SetPixel(buf, width, px, pyYes, 255, 204, 0);
                if (includeNo)
                    SetPixel(buf, width, px, pyNo, 244, 246, 245);
            }

            if (includeDlg)
            {
                int[] dlgX = [480, 640, 800];
                foreach (var refX in dlgX)
                {
                    int px = (refX * width) / 1280;
                    SetPixel(buf, width, px, pyDlg, 15, 32, 40);
                }
            }

            return buf;
        }

        PokeRoutineExecutor9SV.IsSurpriseTradeContinuePromptPixels(new byte[100 * 100 * 4], 100, 100).Should().BeFalse();
        PokeRoutineExecutor9SV.IsSurpriseTradeContinuePromptPixels(new byte[1280 * 720 * 4], 1280, 720).Should().BeFalse();

        PokeRoutineExecutor9SV.IsSurpriseTradeContinuePromptPixels(BuildPromptBuffer(1280, 720), 1280, 720).Should().BeTrue();
        PokeRoutineExecutor9SV.IsSurpriseTradeContinuePromptPixels(BuildPromptBuffer(1024, 576), 1024, 576).Should().BeTrue();

        PokeRoutineExecutor9SV.IsSurpriseTradeContinuePromptPixels(BuildPromptBuffer(1280, 720, includeYes: false), 1280, 720).Should().BeFalse();
        PokeRoutineExecutor9SV.IsSurpriseTradeContinuePromptPixels(BuildPromptBuffer(1280, 720, includeNo: false), 1280, 720).Should().BeFalse();
        PokeRoutineExecutor9SV.IsSurpriseTradeContinuePromptPixels(BuildPromptBuffer(1280, 720, includeDlg: false), 1280, 720).Should().BeFalse();
    }

    [Fact]
    public void TestSVPokePortalSelectionPixels()
    {
        static void SetPixel(byte[] buf, int w, int x, int y, byte r, byte g, byte b)
        {
            int offset = ((y * w) + x) * 4;
            buf[offset] = r;
            buf[offset + 1] = g;
            buf[offset + 2] = b;
            buf[offset + 3] = 255;
        }

        static byte[] BuildPortalBuffer(int width, int height, PokeRoutineExecutor9SV.PokePortalMenuOption highlighted, PokeRoutineExecutor9SV.PokePortalMenuOption? secondHighlighted = null, bool includeLowerUnselected = true, bool occludeRightSurpriseTrade = false)
        {
            var buf = new byte[width * height * 4];
            var rows = new (PokeRoutineExecutor9SV.PokePortalMenuOption Option, int YTop, int YMid, int YBot)[]
            {
                (PokeRoutineExecutor9SV.PokePortalMenuOption.UnionCircle, 183, 196, 209),
                (PokeRoutineExecutor9SV.PokePortalMenuOption.TeraRaidBattle, 303, 316, 329),
                (PokeRoutineExecutor9SV.PokePortalMenuOption.LinkTrade, 350, 362, 375),
                (PokeRoutineExecutor9SV.PokePortalMenuOption.SurpriseTrade, 396, 410, 423),
                (PokeRoutineExecutor9SV.PokePortalMenuOption.LinkBattle, 444, 456, 469),
                (PokeRoutineExecutor9SV.PokePortalMenuOption.BattleStadium, 490, 502, 515),
                (PokeRoutineExecutor9SV.PokePortalMenuOption.MysteryGift, 536, 550, 563),
            };
            int[] sampleX = [260, 290, 320, 350, 370];

            for (int i = 0; i < rows.Length; i++)
            {
                var r = rows[i];
                bool isSel = r.Option == highlighted || r.Option == secondHighlighted;
                if (isSel)
                {
                    int pyTop = (r.YTop * height) / 720;
                    int pyBot = (r.YBot * height) / 720;
                    foreach (var refX in sampleX)
                    {
                        if (occludeRightSurpriseTrade && r.Option == PokeRoutineExecutor9SV.PokePortalMenuOption.SurpriseTrade && refX >= 345)
                        {
                            int pxOcc = (refX * width) / 1280;
                            SetPixel(buf, width, pxOcc, pyTop, 40, 200, 80);
                            SetPixel(buf, width, pxOcc, pyBot, 40, 200, 80);
                            continue;
                        }
                        int px = (refX * width) / 1280;
                        SetPixel(buf, width, px, pyTop, 255, 204, 0);
                        SetPixel(buf, width, px, pyBot, 255, 204, 0);
                    }
                }
                else if (i >= 2 && includeLowerUnselected)
                {
                    int pyMid = (r.YMid * height) / 720;
                    SetPixel(buf, width, (290 * width) / 1280, pyMid, 27, 57, 87);
                    SetPixel(buf, width, (320 * width) / 1280, pyMid, 27, 57, 87);
                }
            }

            return buf;
        }

        var options = new[]
        {
            PokeRoutineExecutor9SV.PokePortalMenuOption.UnionCircle,
            PokeRoutineExecutor9SV.PokePortalMenuOption.TeraRaidBattle,
            PokeRoutineExecutor9SV.PokePortalMenuOption.LinkTrade,
            PokeRoutineExecutor9SV.PokePortalMenuOption.SurpriseTrade,
            PokeRoutineExecutor9SV.PokePortalMenuOption.LinkBattle,
            PokeRoutineExecutor9SV.PokePortalMenuOption.BattleStadium,
            PokeRoutineExecutor9SV.PokePortalMenuOption.MysteryGift,
        };

        foreach (var (w, h) in new[] { (1280, 720), (1024, 576), (1920, 1080) })
        {
            foreach (var opt in options)
            {
                PokeRoutineExecutor9SV.GetPokePortalSelectionPixels(BuildPortalBuffer(w, h, opt), w, h)
                    .Should().Be(opt);
            }
        }

        PokeRoutineExecutor9SV.GetPokePortalSelectionPixels(
            BuildPortalBuffer(1280, 720, PokeRoutineExecutor9SV.PokePortalMenuOption.SurpriseTrade, occludeRightSurpriseTrade: true),
            1280, 720).Should().Be(PokeRoutineExecutor9SV.PokePortalMenuOption.SurpriseTrade);

        // Negative checks
        PokeRoutineExecutor9SV.GetPokePortalSelectionPixels(new byte[1280 * 720 * 4], 1280, 720)
            .Should().Be(PokeRoutineExecutor9SV.PokePortalMenuOption.None);

        var allWhite = new byte[1280 * 720 * 4];
        Array.Fill(allWhite, (byte)255);
        PokeRoutineExecutor9SV.GetPokePortalSelectionPixels(allWhite, 1280, 720)
            .Should().Be(PokeRoutineExecutor9SV.PokePortalMenuOption.None);

        var allYellow = new byte[1280 * 720 * 4];
        for (int i = 0; i < allYellow.Length; i += 4)
        {
            allYellow[i] = 255;
            allYellow[i + 1] = 204;
            allYellow[i + 2] = 0;
            allYellow[i + 3] = 255;
        }
        PokeRoutineExecutor9SV.GetPokePortalSelectionPixels(allYellow, 1280, 720)
            .Should().Be(PokeRoutineExecutor9SV.PokePortalMenuOption.None);

        PokeRoutineExecutor9SV.GetPokePortalSelectionPixels(
            BuildPortalBuffer(1280, 720, PokeRoutineExecutor9SV.PokePortalMenuOption.None),
            1280, 720).Should().Be(PokeRoutineExecutor9SV.PokePortalMenuOption.None);

        PokeRoutineExecutor9SV.GetPokePortalSelectionPixels(
            BuildPortalBuffer(1280, 720, PokeRoutineExecutor9SV.PokePortalMenuOption.LinkTrade, PokeRoutineExecutor9SV.PokePortalMenuOption.SurpriseTrade),
            1280, 720).Should().Be(PokeRoutineExecutor9SV.PokePortalMenuOption.None);

        PokeRoutineExecutor9SV.GetPokePortalSelectionPixels(
            BuildPortalBuffer(1280, 720, PokeRoutineExecutor9SV.PokePortalMenuOption.UnionCircle, includeLowerUnselected: false),
            1280, 720).Should().Be(PokeRoutineExecutor9SV.PokePortalMenuOption.None);
    }

    [Fact]
    public void TestSVSurpriseTradePartnerParse()
    {
        static byte[] BuildPayload(
            string trainerName,
            byte genderFlag,
            byte language,
            uint id32,
            PK9 pkm,
            byte gameVersion = (byte)GameVersion.SL)
        {
            pkm.RefreshChecksum();
            var buf = new byte[0x16C];
            StringConverter8.SetString(buf.AsSpan(0, 26), trainerName, 12, StringConverterOption.ClearZero);
            buf[0x1A] = genderFlag;
            buf[0x1B] = language;
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0x1C, 4), id32);

            Span<byte> stored = stackalloc byte[pkm.SIZE_STORED];
            pkm.WriteEncryptedDataStored(stored);
            stored[..0x148].CopyTo(buf.AsSpan(0x20));
            buf[0x169] = gameVersion;
            buf[0x16B] = 1;
            return buf;
        }

        // Real captured partner values: Daniel (TID7 467696, SID7 2781, ENG, SL) sending a Vaporeon whose OT is "pkmgg.com".
        var vaporeon = new PK9
        {
            Species = (ushort)Species.Vaporeon,
            OriginalTrainerName = "pkmgg.com",
            HandlingTrainerName = "Daniel",
            EncryptionConstant = 0xB29727C1,
        };
        var danielPayload = BuildPayload("Daniel", 0, (byte)LanguageID.English, 0xA5C9D430, vaporeon, (byte)GameVersion.SL);

        var parsedDaniel = new SurpriseTradePartnerSV(new SurpriseTradeMyStatus9(danielPayload));
        ITradePartner tradePartner = parsedDaniel.MyInfo;
        parsedDaniel.IsValid.Should().BeTrue();
        parsedDaniel.TrainerName.Should().Be("Daniel");
        tradePartner.OT.Should().Be("Daniel");
        tradePartner.TID7.Should().Be(467696u);
        tradePartner.SID7.Should().Be(2781u);
        tradePartner.Game.Should().Be((int)GameVersion.SL);
        tradePartner.Gender.Should().Be(0);
        tradePartner.Language.Should().Be((int)LanguageID.English);
        parsedDaniel.TID7.Should().Be("467696");
        parsedDaniel.SID7.Should().Be("2781");
        parsedDaniel.Pokemon.OriginalTrainerName.Should().Be("pkmgg.com");
        parsedDaniel.FormatLogSummary().Should().Be("Surprise Trade partner: Daniel (TID: 467696, SID: 2781, Language: English) \u2014 sending Vaporeon");

        // Non-ASCII partner names + Gen 9 species (verifies internal-to-National mapping through PK9).
        var cases = new (string Name, LanguageID Lang, uint ID32, string TID7, string SID7, Species Mon)[]
        {
            ("\u30CE\u30D3\u3043", LanguageID.Japanese, 0x163DE328, "154600", "0373", Species.Tinkaton),
            ("\uC640\uD0C0\uB098\uBCA0\uC694\uC6B0", LanguageID.Korean, 0x778637CA, "284810", "2005", Species.Kingdra),
            ("\u5C0F\u848B", LanguageID.ChineseS, 0x75B2A1B4, "641076", "1974", Species.Flamigo),
        };
        foreach (var c in cases)
        {
            var pk = new PK9 { Species = (ushort)c.Mon, OriginalTrainerName = "OtherOT", EncryptionConstant = 0x28CD543F };
            var buf = BuildPayload(c.Name, 1, (byte)c.Lang, c.ID32, pk, (byte)GameVersion.VL);
            var partner = new SurpriseTradePartnerSV(new SurpriseTradeMyStatus9(buf));
            partner.IsValid.Should().BeTrue();
            partner.TrainerName.Should().Be(c.Name);
            partner.TID7.Should().Be(c.TID7);
            partner.SID7.Should().Be(c.SID7);
        }

        // Negative cases: short buffer, bad PK9 checksum, species 0, unknown language byte.
        new SurpriseTradePartnerSV(new SurpriseTradeMyStatus9(danielPayload.AsSpan(0, 0x167))).IsValid.Should().BeFalse();

        var badChecksum = (byte[])danielPayload.Clone();
        badChecksum[0x20 + 0x10] ^= 0xFF;
        new SurpriseTradePartnerSV(new SurpriseTradeMyStatus9(badChecksum)).IsValid.Should().BeFalse();

        var emptyMon = BuildPayload("Empty", 0, (byte)LanguageID.English, 1, new PK9 { Species = 0 });
        new SurpriseTradePartnerSV(new SurpriseTradeMyStatus9(emptyMon)).IsValid.Should().BeFalse();

        var unknownLang = BuildPayload("Mystery", 0, 0x00, 0x00000001, vaporeon);
        var unknownPartner = new SurpriseTradePartnerSV(new SurpriseTradeMyStatus9(unknownLang));
        unknownPartner.IsValid.Should().BeTrue();

        // Trade-evolution detection checks.
        parsedDaniel.WillTradeEvolve.Should().BeFalse();

        var scytherMetalCoat = new PK9 { Species = (ushort)Species.Scyther, HeldItem = 233, OriginalTrainerName = "OT", EncryptionConstant = 0x11111111 };
        new SurpriseTradePartnerSV(new SurpriseTradeMyStatus9(BuildPayload("Trader", 0, (byte)LanguageID.English, 1, scytherMetalCoat))).WillTradeEvolve.Should().BeTrue();

        var scytherPlain = new PK9 { Species = (ushort)Species.Scyther, HeldItem = 0, OriginalTrainerName = "OT", EncryptionConstant = 0x11111111 };
        new SurpriseTradePartnerSV(new SurpriseTradeMyStatus9(BuildPayload("Trader", 0, (byte)LanguageID.English, 1, scytherPlain))).WillTradeEvolve.Should().BeFalse();

        var haunterPlain = new PK9 { Species = (ushort)Species.Haunter, HeldItem = 0, OriginalTrainerName = "OT", EncryptionConstant = 0x11111111 };
        new SurpriseTradePartnerSV(new SurpriseTradeMyStatus9(BuildPayload("Trader", 0, (byte)LanguageID.English, 1, haunterPlain))).WillTradeEvolve.Should().BeTrue();

        var haunterEverstone = new PK9 { Species = (ushort)Species.Haunter, HeldItem = 229, OriginalTrainerName = "OT", EncryptionConstant = 0x11111111 };
        new SurpriseTradePartnerSV(new SurpriseTradeMyStatus9(BuildPayload("Trader", 0, (byte)LanguageID.English, 1, haunterEverstone))).WillTradeEvolve.Should().BeFalse();
    }

    private static void Test<T>() where T : PKM, new()
    {
        var cfg = new PokeTradeHubConfig { Distribution = { DistributeWhileIdle = true } };
        var hub = new PokeTradeHub<T>(cfg);

        var pool = hub.Ledy.Pool;
        var a = new T { Species = 5 };
        pool.Add(a);

        var trade = hub.Queues.TryDequeue(PokeRoutineType.FlexTrade, out _, out _, checkReady: false);
        trade.Should().BeFalse();

        var ledy = hub.Queues.TryDequeueLedy(out var detail);
        ledy.Should().BeTrue();
        detail.TradeData.Should().Be(a);
    }
}
