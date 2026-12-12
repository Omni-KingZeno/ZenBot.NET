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
    public Dictionary<string, ProfileHubSettings> GameHubs { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public int Width { get; set; }
    public int Height { get; set; }
    public static Version Version { get; } = new Version(5, 9, 2);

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
    /// Resolves the <see cref="GameMode"/> for a profile name.
    /// </summary>
    public GameMode GetProfileMode(string profile)
    {
        if (TryGetProfileHub(profile, out _, out var existing) && existing.Mode.HasValue)
            return existing.Mode.Value;
        if (Enum.TryParse<GameMode>(profile, ignoreCase: true, out var parsed))
            return parsed;
        return Hub.Mode;
    }

    private bool TryGetProfileHub(string profile, out string actualKey, out ProfileHubSettings settings)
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
    /// Ensures the primary game mode's <see cref="ProfileHubSettings"/> entry exists and stays synced with legacy <see cref="Hub"/> fields.
    /// Also backfills <see cref="ProfileHubSettings.Mode"/> for any legacy entries loaded from JSON.
    /// </summary>
    public void EnsurePrimaryHubSynced()
    {
        foreach (var (key, entry) in GameHubs)
        {
            if (!entry.Mode.HasValue && Enum.TryParse<GameMode>(key, ignoreCase: true, out var parsed))
                entry.Mode = parsed;

            if (entry.Mode == GameMode.SWSH)
                entry.EnsureModeSpecificDefaults(key.Equals(nameof(GameMode.SWSH), StringComparison.OrdinalIgnoreCase) ? Hub : null);
        }

        var primaryKey = Hub.Mode.ToString();
        if (!TryGetProfileHub(primaryKey, out _, out var primary))
        {
            primary = new ProfileHubSettings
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
            primary.EnsureModeSpecificDefaults(Hub);
            GameHubs[primaryKey] = primary;
        }
        else
        {
            primary.Mode ??= Hub.Mode;
            primary.EnsureModeSpecificDefaults(Hub);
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
            if (primary.Mode == GameMode.SWSH)
            {
                Hub.SeedCheckSWSH = primary.SeedCheckSWSH!;
                Hub.EncounterSWSH = primary.EncounterSWSH!;
                Hub.RaidSWSH = primary.RaidSWSH!;
                Hub.StopConditions = primary.StopConditions!;
            }
        }
    }

    /// <summary>
    /// Gets or creates the compact per-profile <see cref="ProfileHubSettings"/> for <paramref name="mode"/> (using the default profile name).
    /// </summary>
    public ProfileHubSettings GetProfileSettings(GameMode mode) => GetProfileSettings(mode.ToString(), mode);

    /// <summary>
    /// Gets or creates the compact <see cref="ProfileHubSettings"/> for a named <paramref name="profile"/>.
    /// </summary>
    public ProfileHubSettings GetProfileSettings(string profile, GameMode? mode = null)
    {
        EnsurePrimaryHubSynced();
        var key = string.IsNullOrWhiteSpace(profile) ? (mode ?? Hub.Mode).ToString() : profile.Trim();
        if (TryGetProfileHub(key, out _, out var existing))
        {
            if (!existing.Mode.HasValue)
                existing.Mode = mode ?? GetProfileMode(key);
            existing.EnsureModeSpecificDefaults(key.Equals(nameof(GameMode.SWSH), StringComparison.OrdinalIgnoreCase) ? Hub : null);
            return existing;
        }

        var resolvedMode = mode ?? (Enum.TryParse<GameMode>(key, ignoreCase: true, out var parsed) ? parsed : Hub.Mode);
        var created = new ProfileHubSettings { Mode = resolvedMode };
        created.EnsureModeSpecificDefaults(key.Equals(nameof(GameMode.SWSH), StringComparison.OrdinalIgnoreCase) ? Hub : null);
        GameHubs[key] = created;
        return created;
    }

    /// <summary>
    /// Builds a runtime <see cref="PokeTradeHubConfig"/> for <paramref name="mode"/> (default profile).
    /// </summary>
    public PokeTradeHubConfig BuildHubConfig(GameMode mode) => BuildHubConfig(mode.ToString(), mode);

    /// <summary>
    /// Builds a runtime <see cref="PokeTradeHubConfig"/> for a named <paramref name="profile"/> that shares all global settings
    /// from <see cref="Hub"/> by reference and applies the profile's <see cref="ProfileHubSettings"/>.
    /// </summary>
    public PokeTradeHubConfig BuildHubConfig(string profile, GameMode mode)
    {
        var settings = GetProfileSettings(profile, mode);
        var cfg = new PokeTradeHubConfig { Mode = settings.Mode ?? mode };
        SyncHubConfig(cfg, settings);
        return cfg;
    }

    /// <summary>
    /// Refreshes scalar and shared references on an existing runtime <see cref="PokeTradeHubConfig"/> for a named <paramref name="profile"/>.
    /// </summary>
    public void SyncHubConfig(PokeTradeHubConfig target, string profile) => SyncHubConfig(target, GetProfileSettings(profile, target.Mode));

    private void SyncHubConfig(PokeTradeHubConfig target, ProfileHubSettings game)
    {
        target.DarkMode = Hub.DarkMode;
        target.AntiIdle = Hub.AntiIdle;
        target.LoggingEnabled = Hub.LoggingEnabled;
        target.MaxArchiveFiles = Hub.MaxArchiveFiles;
        target.SkipConsoleBotCreation = Hub.SkipConsoleBotCreation;

        // Shared by reference so runtime edits/commands apply to all profiles.
        target.Legality = Hub.Legality;
        Hub.Legality.SyncAllowedOTNicknames();
        target.Folder = Hub.Folder;
        target.TradeAbuse = Hub.TradeAbuse;
        target.Twitch = Hub.Twitch;
        target.YouTube = Hub.YouTube;
        target.Stream = Hub.Stream;
        target.Favoritism = Hub.Favoritism;

        // Per-profile SWSH modules (when applicable), queues, timings, distribution toggles/settings, and ItemTradeSpecies.
        target.SeedCheckSWSH = game.SeedCheckSWSH ?? Hub.SeedCheckSWSH;
        target.EncounterSWSH = game.EncounterSWSH ?? Hub.EncounterSWSH;
        target.RaidSWSH = game.RaidSWSH ?? Hub.RaidSWSH;
        target.StopConditions = game.StopConditions ?? Hub.StopConditions;
        target.Queues = game.Queues;
        target.Timings = game.Timings;
        target.Distribution = game.Distribution;

        var sharedTrade = Hub.Trade;
        var targetTrade = target.Trade;
        targetTrade.TradeWaitTime = sharedTrade.TradeWaitTime;
        targetTrade.MaxTradeConfirmTime = sharedTrade.MaxTradeConfirmTime;
        targetTrade.MinTradeCode = sharedTrade.MinTradeCode;
        targetTrade.MaxTradeCode = sharedTrade.MaxTradeCode;
        targetTrade.BannedTradeCodes = sharedTrade.BannedTradeCodes;
        targetTrade.MaxDumpsPerTrade = sharedTrade.MaxDumpsPerTrade;
        targetTrade.MaxDumpTradeTime = sharedTrade.MaxDumpTradeTime;
        targetTrade.DumpTradeLegalityCheck = sharedTrade.DumpTradeLegalityCheck;
        targetTrade.ItemTradeSpecies = game.ItemTradeSpecies;
        targetTrade.ScreenOff = sharedTrade.ScreenOff;
        targetTrade.DisallowNonNatives = sharedTrade.DisallowNonNatives;
        targetTrade.DisallowTracked = sharedTrade.DisallowTracked;
        targetTrade.UseTradePartnerDetails = sharedTrade.UseTradePartnerDetails;
        targetTrade.DisallowTradeEvolve = sharedTrade.DisallowTradeEvolve;
        targetTrade.EmitCountsOnStatusCheck = sharedTrade.EmitCountsOnStatusCheck;

        // Discord: per-profile identity/channels + shared roles/moderation/links/embeds.
        // Update in place so live DiscordManager instances always see runtime config changes.
        var sharedDiscord = Hub.Discord;
        var targetDiscord = target.Discord;
        targetDiscord.Token = game.Token;
        targetDiscord.BotGameStatus = game.BotGameStatus;
        targetDiscord.HelloResponse = game.HelloResponse;
        targetDiscord.ModuleBlacklist = game.ModuleBlacklist;
        targetDiscord.TradeEmbedSettings = game.TradeEmbedSettings;
        targetDiscord.ChannelWhitelist = game.ChannelWhitelist;
        targetDiscord.LoggingChannels = game.LoggingChannels;
        targetDiscord.TradeStartingChannels = game.TradeStartingChannels;
        targetDiscord.EchoChannels = game.EchoChannels;

        targetDiscord.AsyncCommands = sharedDiscord.AsyncCommands;
        targetDiscord.BotColorStatusTradeOnly = sharedDiscord.BotColorStatusTradeOnly;
        targetDiscord.StreamLink = sharedDiscord.StreamLink;
        targetDiscord.DonationLink = sharedDiscord.DonationLink;
        targetDiscord.RoleCanTrade = sharedDiscord.RoleCanTrade;
        targetDiscord.RoleCanSeedCheck = sharedDiscord.RoleCanSeedCheck;
        targetDiscord.RoleCanClone = sharedDiscord.RoleCanClone;
        targetDiscord.RoleCanDump = sharedDiscord.RoleCanDump;
        targetDiscord.RoleCanGiveaway = sharedDiscord.RoleCanGiveaway;
        targetDiscord.RoleRemoteControl = sharedDiscord.RoleRemoteControl;
        targetDiscord.RoleSudo = sharedDiscord.RoleSudo;
        targetDiscord.RoleFavored = sharedDiscord.RoleFavored;
        targetDiscord.UserBlacklist = sharedDiscord.UserBlacklist;
        targetDiscord.GlobalSudoList = sharedDiscord.GlobalSudoList;
        targetDiscord.AllowGlobalSudo = sharedDiscord.AllowGlobalSudo;
        targetDiscord.ReturnPKMs = sharedDiscord.ReturnPKMs;
        targetDiscord.ReplyCannotUseCommandInChannel = sharedDiscord.ReplyCannotUseCommandInChannel;
        targetDiscord.ConvertPKMToShowdownSet = sharedDiscord.ConvertPKMToShowdownSet;
        targetDiscord.ConvertPKMReplyAnyChannel = sharedDiscord.ConvertPKMReplyAnyChannel;
        targetDiscord.UseTradeStartEmbeds = sharedDiscord.UseTradeStartEmbeds;
        targetDiscord.UseTradeEmbeds = sharedDiscord.UseTradeEmbeds;
        targetDiscord.AnnouncementEmbedSettings = sharedDiscord.AnnouncementEmbedSettings;
    }
}

[JsonSerializable(typeof(ProgramConfig))]
[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
public sealed partial class ProgramConfigContext : JsonSerializerContext;
