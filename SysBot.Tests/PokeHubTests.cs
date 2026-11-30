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
