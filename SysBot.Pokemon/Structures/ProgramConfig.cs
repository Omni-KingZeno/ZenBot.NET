using System.Text.Json.Serialization;
using SysBot.Base;

namespace SysBot.Pokemon;

public class ProgramConfig : BotList<PokeBotState>
{
    public PokeTradeHubConfig Hub { get; set; } = new();

    /// <summary>
    /// Compact per-profile overrides (Discord token/channels, queues, timings, distribution settings).
    /// Keyed by profile name (defaults to game mode name like "LZA", "SV", or custom names like "SV-2").
    /// All other settings are shared from <see cref="Hub"/>.
    /// </summary>
    public Dictionary<string, GameHubSettings> GameHubs { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public int Width { get; set; }
    public int Height { get; set; }
    public static Version Version { get; } = new Version(5, 8, 3);

    /// <summary>
    /// Returns the effective profile name for a bot (defaults to its game mode name if not explicitly set).
    /// </summary>
    public string GetBotProfile(PokeBotState bot)
    {
        if (!string.IsNullOrWhiteSpace(bot.Profile))
            return bot.Profile.Trim();
        return (bot.Mode ?? Hub.Mode).ToString();
    }

    /// <summary>
    /// Resolves the <see cref="ProgramMode"/> for a profile name.
    /// </summary>
    public ProgramMode GetProfileMode(string profile)
    {
        if (TryGetGameHub(profile, out _, out var existing) && existing.Mode.HasValue)
            return existing.Mode.Value;
        if (Enum.TryParse<ProgramMode>(profile, ignoreCase: true, out var parsed))
            return parsed;
        return Hub.Mode;
    }

    private bool TryGetGameHub(string profile, out string actualKey, out GameHubSettings settings)
    {
        if (GameHubs.TryGetValue(profile, out settings!))
        {
            actualKey = profile;
            return true;
        }
        foreach (var (k, v) in GameHubs)
        {
            if (k.Equals(profile, StringComparison.OrdinalIgnoreCase))
            {
                actualKey = k;
                settings = v;
                return true;
            }
        }
        actualKey = profile;
        settings = null!;
        return false;
    }

    /// <summary>
    /// Ensures the primary game mode's <see cref="GameHubSettings"/> entry exists and stays synced with legacy <see cref="Hub"/> fields.
    /// Also backfills <see cref="GameHubSettings.Mode"/> for any legacy entries loaded from JSON.
    /// </summary>
    public void EnsurePrimaryHubSynced()
    {
        foreach (var (key, entry) in GameHubs)
        {
            if (!entry.Mode.HasValue && Enum.TryParse<ProgramMode>(key, ignoreCase: true, out var parsed))
                entry.Mode = parsed;
        }

        var primaryKey = Hub.Mode.ToString();
        if (!TryGetGameHub(primaryKey, out _, out var primary))
        {
            primary = new GameHubSettings
            {
                Mode = Hub.Mode,
                Token = Hub.Discord.Token,
                BotGameStatus = Hub.Discord.BotGameStatus,
                HelloResponse = Hub.Discord.HelloResponse,
                ModuleBlacklist = Hub.Discord.ModuleBlacklist,
                TradeEmbedSettings = Hub.Discord.TradeEmbedSettings,
                ChannelWhitelist = Hub.Discord.ChannelWhitelist,
                LoggingChannels = Hub.Discord.LoggingChannels,
                TradeStartingChannels = Hub.Discord.TradeStartingChannels,
                EchoChannels = Hub.Discord.EchoChannels,
                Queues = Hub.Queues,
                Timings = Hub.Timings,
                ItemTradeSpecies = Hub.Trade.ItemTradeSpecies,
                Distribution = Hub.Distribution,
            };
            GameHubs[primaryKey] = primary;
        }
        else
        {
            primary.Mode ??= Hub.Mode;
            // Keep legacy Hub fields mirrored for backwards compatibility with ConsoleApp/single-game configs.
            Hub.Discord.Token = primary.Token;
            Hub.Discord.BotGameStatus = primary.BotGameStatus;
            Hub.Discord.HelloResponse = primary.HelloResponse;
            Hub.Discord.ModuleBlacklist = primary.ModuleBlacklist;
            Hub.Discord.TradeEmbedSettings = primary.TradeEmbedSettings;
            Hub.Discord.ChannelWhitelist = primary.ChannelWhitelist;
            Hub.Discord.LoggingChannels = primary.LoggingChannels;
            Hub.Discord.TradeStartingChannels = primary.TradeStartingChannels;
            Hub.Discord.EchoChannels = primary.EchoChannels;
            Hub.Queues = primary.Queues;
            Hub.Timings = primary.Timings;
            Hub.Trade.ItemTradeSpecies = primary.ItemTradeSpecies;
            Hub.Distribution = primary.Distribution;
        }
    }

    /// <summary>
    /// Gets or creates the compact per-game <see cref="GameHubSettings"/> for <paramref name="mode"/> (using the default profile name).
    /// </summary>
    public GameHubSettings GetGameHubSettings(ProgramMode mode) => GetGameHubSettings(mode.ToString(), mode);

    /// <summary>
    /// Gets or creates the compact <see cref="GameHubSettings"/> for a named <paramref name="profile"/>.
    /// </summary>
    public GameHubSettings GetGameHubSettings(string profile, ProgramMode? mode = null)
    {
        EnsurePrimaryHubSynced();
        var key = string.IsNullOrWhiteSpace(profile) ? (mode ?? Hub.Mode).ToString() : profile.Trim();
        if (TryGetGameHub(key, out _, out var existing))
        {
            if (!existing.Mode.HasValue)
                existing.Mode = mode ?? GetProfileMode(key);
            return existing;
        }

        var resolvedMode = mode ?? (Enum.TryParse<ProgramMode>(key, ignoreCase: true, out var parsed) ? parsed : Hub.Mode);
        var created = new GameHubSettings { Mode = resolvedMode };
        GameHubs[key] = created;
        return created;
    }

    /// <summary>
    /// Builds a runtime <see cref="PokeTradeHubConfig"/> for <paramref name="mode"/> (default profile).
    /// </summary>
    public PokeTradeHubConfig BuildHubConfig(ProgramMode mode) => BuildHubConfig(mode.ToString(), mode);

    /// <summary>
    /// Builds a runtime <see cref="PokeTradeHubConfig"/> for a named <paramref name="profile"/> that shares all global settings
    /// from <see cref="Hub"/> by reference and applies the profile's <see cref="GameHubSettings"/>.
    /// </summary>
    public PokeTradeHubConfig BuildHubConfig(string profile, ProgramMode mode)
    {
        var game = GetGameHubSettings(profile, mode);
        var cfg = new PokeTradeHubConfig { Mode = game.Mode ?? mode };
        SyncHubConfig(cfg, game);
        return cfg;
    }

    /// <summary>
    /// Refreshes scalar and shared references on an existing runtime <see cref="PokeTradeHubConfig"/>
    /// so PropertyGrid edits made before starting are reflected.
    /// </summary>
    public void SyncHubConfig(PokeTradeHubConfig target) => SyncHubConfig(target, target.Mode.ToString());

    /// <summary>
    /// Refreshes scalar and shared references on an existing runtime <see cref="PokeTradeHubConfig"/> for a named <paramref name="profile"/>.
    /// </summary>
    public void SyncHubConfig(PokeTradeHubConfig target, string profile) => SyncHubConfig(target, GetGameHubSettings(profile, target.Mode));

    private void SyncHubConfig(PokeTradeHubConfig target, GameHubSettings game)
    {
        target.DarkMode = Hub.DarkMode;
        target.AntiIdle = Hub.AntiIdle;
        target.LoggingEnabled = Hub.LoggingEnabled;
        target.MaxArchiveFiles = Hub.MaxArchiveFiles;
        target.SkipConsoleBotCreation = Hub.SkipConsoleBotCreation;

        // Shared by reference so runtime edits/commands apply to all games.
        target.Legality = Hub.Legality;
        target.Folder = Hub.Folder;
        target.TradeAbuse = Hub.TradeAbuse;
        target.SeedCheckSWSH = Hub.SeedCheckSWSH;
        target.EncounterSWSH = Hub.EncounterSWSH;
        target.RaidSWSH = Hub.RaidSWSH;
        target.StopConditions = Hub.StopConditions;
        target.Twitch = Hub.Twitch;
        target.YouTube = Hub.YouTube;
        target.Stream = Hub.Stream;
        target.Favoritism = Hub.Favoritism;

        // Per-game queues, timings, distribution toggles/settings, and game-specific ItemTradeSpecies.
        target.Queues = game.Queues;
        target.Timings = game.Timings;
        target.Distribution = game.Distribution;

        var sharedTrade = Hub.Trade;
        target.Trade = new TradeSettings
        {
            TradeWaitTime = sharedTrade.TradeWaitTime,
            MaxTradeConfirmTime = sharedTrade.MaxTradeConfirmTime,
            MinTradeCode = sharedTrade.MinTradeCode,
            MaxTradeCode = sharedTrade.MaxTradeCode,
            BannedTradeCodes = sharedTrade.BannedTradeCodes,
            MaxDumpsPerTrade = sharedTrade.MaxDumpsPerTrade,
            MaxDumpTradeTime = sharedTrade.MaxDumpTradeTime,
            DumpTradeLegalityCheck = sharedTrade.DumpTradeLegalityCheck,
            ItemTradeSpecies = game.ItemTradeSpecies,
            ScreenOff = sharedTrade.ScreenOff,
            DisallowNonNatives = sharedTrade.DisallowNonNatives,
            DisallowTracked = sharedTrade.DisallowTracked,
            UseTradePartnerDetails = sharedTrade.UseTradePartnerDetails,
            DisallowTradeEvolve = sharedTrade.DisallowTradeEvolve,
            EmitCountsOnStatusCheck = sharedTrade.EmitCountsOnStatusCheck,
        };

        // Discord: per-game identity/channels + shared roles/moderation/links/embeds.
        var sharedDiscord = Hub.Discord;
        target.Discord = new DiscordSettings
        {
            Token = game.Token,
            BotGameStatus = game.BotGameStatus,
            HelloResponse = game.HelloResponse,
            ModuleBlacklist = game.ModuleBlacklist,
            TradeEmbedSettings = game.TradeEmbedSettings,
            ChannelWhitelist = game.ChannelWhitelist,
            LoggingChannels = game.LoggingChannels,
            TradeStartingChannels = game.TradeStartingChannels,
            EchoChannels = game.EchoChannels,

            AsyncCommands = sharedDiscord.AsyncCommands,
            BotColorStatusTradeOnly = sharedDiscord.BotColorStatusTradeOnly,
            StreamLink = sharedDiscord.StreamLink,
            DonationLink = sharedDiscord.DonationLink,
            RoleCanTrade = sharedDiscord.RoleCanTrade,
            RoleCanSeedCheck = sharedDiscord.RoleCanSeedCheck,
            RoleCanClone = sharedDiscord.RoleCanClone,
            RoleCanDump = sharedDiscord.RoleCanDump,
            RoleCanGiveaway = sharedDiscord.RoleCanGiveaway,
            RoleRemoteControl = sharedDiscord.RoleRemoteControl,
            RoleSudo = sharedDiscord.RoleSudo,
            RoleFavored = sharedDiscord.RoleFavored,
            UserBlacklist = sharedDiscord.UserBlacklist,
            GlobalSudoList = sharedDiscord.GlobalSudoList,
            AllowGlobalSudo = sharedDiscord.AllowGlobalSudo,
            ReturnPKMs = sharedDiscord.ReturnPKMs,
            ReplyCannotUseCommandInChannel = sharedDiscord.ReplyCannotUseCommandInChannel,
            ConvertPKMToShowdownSet = sharedDiscord.ConvertPKMToShowdownSet,
            ConvertPKMReplyAnyChannel = sharedDiscord.ConvertPKMReplyAnyChannel,
            UseTradeStartEmbeds = sharedDiscord.UseTradeStartEmbeds,
            UseTradeEmbeds = sharedDiscord.UseTradeEmbeds,
            AnnouncementEmbedSettings = sharedDiscord.AnnouncementEmbedSettings,
        };
    }
}

[JsonSerializable(typeof(ProgramConfig))]
[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
public sealed partial class ProgramConfigContext : JsonSerializerContext;
