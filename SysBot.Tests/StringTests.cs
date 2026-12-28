using System.Text.Json;
using FluentAssertions;
using PKHeX.Core;
using SysBot.Pokemon;
using Xunit;

// Several test classes mutate shared static state (StringsUtil allow-list, AutoLegalityWrapper); run sequentially.
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace SysBot.Tests;

public class StringTests
{
    [Theory]
    [InlineData("Anubis", "anubis")]
    [InlineData("Anu_bis", "anubis")]
    [InlineData("Anu_bis_12", "anubis12")]
    [InlineData("a-zA-Z0-9ａ-ｚＡ-Ｚ０-９", "azaz09azaz09")]
    public void TestSanitize(string input, string output)
    {
        var result = StringsUtil.Sanitize(input);
        result.Should().Be(output);
    }

    [Theory]
    [InlineData("Anubis", false)]
    [InlineData("Kurt", false)]
    [InlineData("NzHateTV", true)]
    [InlineData("tvOakSlab", true)]
    public void TestSpammy(string input, bool state)
    {
        var result = StringsUtil.IsSpammyString(input);
        result.Should().Be(state);
    }

    [Fact]
    public void TestSpammyAllowList()
    {
        try
        {
            StringsUtil.SetAllowedStrings(["  ZenBot.gg ", "NzHateTV", "Pkm,Club", "zenbot.gg", "   "]);

            StringsUtil.IsSpammyString("ZenBot.gg").Should().BeFalse();
            StringsUtil.IsSpammyString("zenbot.gg").Should().BeFalse();
            StringsUtil.IsSpammyString("  nzhateTV  ").Should().BeFalse();
            StringsUtil.IsSpammyString("PKM,CLUB").Should().BeFalse();

            // Non-matching strings and superstrings remain blocked.
            StringsUtil.IsSpammyString("tvOakSlab").Should().BeTrue();
            StringsUtil.IsSpammyString("OtherZenBot.gg").Should().BeTrue();
            StringsUtil.IsSpammyString("pkmgg.com").Should().BeTrue();
        }
        finally
        {
            StringsUtil.SetAllowedStrings([]);
        }
    }

    [Fact]
    public void TestLegalitySettingsAllowedOTNicknames()
    {
        try
        {
            const string json = """
                {
                    "GenerateOT": "ZenBot.gg",
                    "AllowedOTNicknames": [{ "Name": "ZenBot.gg", "Comment": "Bot OT" }]
                }
                """;

            var settings = JsonSerializer.Deserialize<Pokemon.LegalitySettings>(json);
            settings.Should().NotBeNull();
            settings!.AllowedOTNicknames.Should().ContainSingle();
            settings.AllowedOTNicknames[0].Name.Should().Be("ZenBot.gg");
            settings.AllowedOTNicknames[0].ToString().Should().Be("ZenBot.gg // Bot OT");
            settings.GenerateOT.Should().Be("ZenBot.gg");

            var allowedMon = new PK9
            {
                Species = (ushort)Species.Pikachu,
                OriginalTrainerName = "zenbot.gg",
                Nickname = "ZenBot.gg",
                IsNicknamed = true,
            };
            var allowedEnc = new LegalityAnalysis(allowedMon).EncounterMatch;
            allowedMon.CanBeTraded(allowedEnc).Should().Be((true, string.Empty));
            SurprisePool<PK9>.DisallowRandomRecipientTrade(allowedMon, allowedEnc).Should().BeFalse();

            var blockedMon = new PK9
            {
                Species = (ushort)Species.Pikachu,
                OriginalTrainerName = "pkmgg.com",
                Nickname = "pkmgg.com",
                IsNicknamed = true,
            };
            var blockedEnc = new LegalityAnalysis(blockedMon).EncounterMatch;
            blockedMon.CanBeTraded(blockedEnc).Item1.Should().BeFalse();
            SurprisePool<PK9>.DisallowRandomRecipientTrade(blockedMon, blockedEnc).Should().BeTrue();

            // Verify CollectionEditor-style in-place list mutation syncs cleanly.
            StringsUtil.IsSpammyString("MyBotTV").Should().BeTrue();
            settings.AllowedOTNicknames.Add(new AllowedOTNickname { Name = "MyBotTV" });
            settings.SyncAllowedOTNicknames();
            StringsUtil.IsSpammyString("MyBotTV").Should().BeFalse();
        }
        finally
        {
            StringsUtil.SetAllowedStrings([]);
        }
    }
}
