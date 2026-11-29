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
            Hub = { Mode = ProgramMode.LZA },
            Bots =
            [
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "192.168.0.10", Port = 6000 }, Mode = ProgramMode.LZA, InitialRoutine = PokeRoutineType.FlexTrade },
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "192.168.0.11", Port = 6000 }, Mode = ProgramMode.SV, InitialRoutine = PokeRoutineType.LinkTrade },
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "192.168.0.12", Port = 6000 }, Mode = null, InitialRoutine = PokeRoutineType.FlexTrade },
            ],
        };

        cfg.EnsurePrimaryHubSynced();
        var lzaGame = cfg.GetGameHubSettings(ProgramMode.LZA);
        lzaGame.Token = "lza-token";
        lzaGame.HelloResponse = "Dede {0}!";
        lzaGame.TradeEmbedSettings.UsePlusMoveEmoji = true;
        lzaGame.Distribution.DistributeWhileIdle = true;
        lzaGame.Timings.ExtraTimeLoadGame = 500;
        lzaGame.Queues.CanQueue = true;
        lzaGame.ItemTradeSpecies = Species.Pikachu;

        var svGame = cfg.GetGameHubSettings(ProgramMode.SV);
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
        loaded.Bots[0].Mode.Should().Be(ProgramMode.LZA);
        loaded.Bots[1].Mode.Should().Be(ProgramMode.SV);
        loaded.Bots[2].Mode.Should().BeNull();

        var builtLza = loaded.BuildHubConfig(ProgramMode.LZA);
        var builtSv = loaded.BuildHubConfig(ProgramMode.SV);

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
            Hub = { Mode = ProgramMode.SV },
            Bots =
            [
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "10.0.0.1", Port = 6000 }, Mode = ProgramMode.SV, Profile = "SV-Main", InitialRoutine = PokeRoutineType.FlexTrade },
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "10.0.0.2", Port = 6000 }, Mode = ProgramMode.SV, Profile = "SV-Main", InitialRoutine = PokeRoutineType.FlexTrade },
                new PokeBotState { Connection = new SwitchConnectionConfig { IP = "10.0.0.3", Port = 6000 }, Mode = ProgramMode.SV, Profile = "SV-Alt", InitialRoutine = PokeRoutineType.FlexTrade },
            ],
        };

        var mainHub = cfg.GetGameHubSettings("SV-Main", ProgramMode.SV);
        mainHub.Token = "token-sv-main";
        mainHub.HelloResponse = "Main {0}!";

        var altHub = cfg.GetGameHubSettings("SV-Alt", ProgramMode.SV);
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
        loaded.GetProfileMode("SV-Main").Should().Be(ProgramMode.SV);
        loaded.GetProfileMode("SV-Alt").Should().Be(ProgramMode.SV);

        var builtMain = loaded.BuildHubConfig("SV-Main", ProgramMode.SV);
        var builtAlt = loaded.BuildHubConfig("SV-Alt", ProgramMode.SV);

        builtMain.Mode.Should().Be(ProgramMode.SV);
        builtAlt.Mode.Should().Be(ProgramMode.SV);
        builtMain.Discord.Token.Should().Be("token-sv-main");
        builtAlt.Discord.Token.Should().Be("token-sv-alt");
        builtMain.Discord.HelloResponse.Should().Be("Main {0}!");
        builtAlt.Discord.HelloResponse.Should().Be("Alt {0}!");
        builtMain.Discord.UserBlacklist.Should().BeSameAs(builtAlt.Discord.UserBlacklist);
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
