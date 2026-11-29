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
