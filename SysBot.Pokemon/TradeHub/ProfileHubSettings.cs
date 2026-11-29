using System.ComponentModel;
using System.Text.Json.Serialization;
using PKHeX.Core;

namespace SysBot.Pokemon;

/// <summary>
/// Per-profile hub settings (Discord bot identity/channels, queues, timings, item-trade species, distribution toggles, and SWSH-specific modules).
/// All other settings are inherited from the shared <see cref="ProgramConfig.Hub"/>.
/// </summary>
public sealed class ProfileHubSettings
{
    private const string Profile = nameof(Profile);
    private const string Discord = nameof(Discord);
    private const string Channels = nameof(Channels);
    private const string Operation = nameof(Operation);
    private const string BotTrade = nameof(BotTrade);
    private const string BotEncounter = nameof(BotEncounter);

    public override string ToString() => "Profile Hub Settings";

    [Category(Profile), Description("Game mode this profile runs on."), ReadOnly(true)]
    public GameMode? Mode { get; set; }

    [Category(Discord), Description("Discord bot login token for this profile.")]
    public string Token { get; set; } = string.Empty;

    [Category(Discord), Description("Custom Discord status for playing a game.")]
    public string BotGameStatus { get; set; } = "SysBot.NET: Pokémon";

    [Category(Discord), Description("Custom message this bot replies with when a user says hello. Use {0} to mention the user.")]
    public string HelloResponse { get; set; } = "Hi {0}!";

    [Category(Discord), Description("List of Discord modules that will not be loaded for this profile (comma separated).")]
    public string ModuleBlacklist { get; set; } = string.Empty;

    [Category(Discord), Description("Settings for Discord embeds used in trade requests for this profile (displayed fields, game-specific emojis).")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public TradeEmbedSettings TradeEmbedSettings { get; set; } = new();

    [Category(Channels), Description("Channels with these IDs are the only channels where this bot acknowledges commands.")]
    public RemoteControlAccessList ChannelWhitelist { get; set; } = new();

    [Category(Channels), Description("Channel IDs that will echo log data for this bot.")]
    public RemoteControlAccessList LoggingChannels { get; set; } = new();

    [Category(Channels), Description("Logger channels that will log trade start messages for this profile.")]
    public RemoteControlAccessList TradeStartingChannels { get; set; } = new();

    [Category(Channels), Description("Echo channels that will log special messages for this profile.")]
    public RemoteControlAccessList EchoChannels { get; set; } = new();

    [Category(Operation), Description("Queue joining and auto-toggle settings for this profile.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public QueueSettings Queues { get; set; } = new();

    [Category(Operation), Description("Add extra time for slower Switches for this profile.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public TimingSettings Timings { get; set; } = new();

    [Category(BotTrade), Description("Default species for \"ItemTrade\" in this game.")]
    [TypeConverter(typeof(ValidSpeciesConverter))]
    public Species ItemTradeSpecies { get; set; } = Species.None;

    [Category(BotTrade), Description("Distribution trade toggles and settings for this profile.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public DistributionSettings Distribution { get; set; } = new();

    [Category(BotTrade), Description("SWSH Seed Check settings for this profile.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SeedCheckSettings? SeedCheckSWSH { get; set; }

    [Category(BotEncounter), Description("SWSH EncounterBot settings for this profile.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EncounterSettings? EncounterSWSH { get; set; }

    [Category(BotEncounter), Description("SWSH RaidBot settings for this profile.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RaidSettings? RaidSWSH { get; set; }

    [Category(BotEncounter), Description("Stop conditions for SWSH EncounterBot.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StopConditionSettings? StopConditions { get; set; }

    /// <summary>
    /// Ensures SWSH-only settings blocks are instantiated for SWSH profiles (migrating from legacy Hub values if provided).
    /// </summary>
    internal void EnsureModeSpecificDefaults(PokeTradeHubConfig? legacyHub = null)
    {
        if (Mode != GameMode.SWSH)
            return;

        SeedCheckSWSH ??= legacyHub?.SeedCheckSWSH ?? new SeedCheckSettings();
        EncounterSWSH ??= legacyHub?.EncounterSWSH ?? new EncounterSettings();
        RaidSWSH ??= legacyHub?.RaidSWSH ?? new RaidSettings();
        StopConditions ??= legacyHub?.StopConditions ?? new StopConditionSettings();
    }
}

