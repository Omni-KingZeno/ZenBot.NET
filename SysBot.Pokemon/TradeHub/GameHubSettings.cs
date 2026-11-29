using System.ComponentModel;
using PKHeX.Core;

namespace SysBot.Pokemon;

/// <summary>
/// Per-game hub settings (Discord bot identity/channels and distribution toggles).
/// All other settings are inherited from the shared <see cref="ProgramConfig.Hub"/>.
/// </summary>
public sealed class GameHubSettings
{
    private const string Profile = nameof(Profile);
    private const string Discord = nameof(Discord);
    private const string Channels = nameof(Channels);
    private const string Operation = nameof(Operation);
    private const string BotTrade = nameof(BotTrade);

    public override string ToString() => "Per-Game Hub Settings";

    [Category(Profile), Description("Game mode this profile runs on."), ReadOnly(true)]
    public ProgramMode? Mode { get; set; }

    [Category(Discord), Description("Discord bot login token for this game.")]
    public string Token { get; set; } = string.Empty;

    [Category(Discord), Description("Custom Discord status for playing a game.")]
    public string BotGameStatus { get; set; } = "SysBot.NET: Pokémon";

    [Category(Discord), Description("Custom message this game's bot replies with when a user says hello. Use {0} to mention the user.")]
    public string HelloResponse { get; set; } = "Hi {0}!";

    [Category(Discord), Description("List of Discord modules that will not be loaded for this game (comma separated).")]
    public string ModuleBlacklist { get; set; } = string.Empty;

    [Category(Discord), Description("Settings for Discord embeds used in trade requests for this game (displayed fields, game-specific emojis).")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public TradeEmbedSettings TradeEmbedSettings { get; set; } = new();

    [Category(Channels), Description("Channels with these IDs are the only channels where this game's bot acknowledges commands.")]
    public RemoteControlAccessList ChannelWhitelist { get; set; } = new();

    [Category(Channels), Description("Channel IDs that will echo log data for this game's bot.")]
    public RemoteControlAccessList LoggingChannels { get; set; } = new();

    [Category(Channels), Description("Logger channels that will log trade start messages for this game.")]
    public RemoteControlAccessList TradeStartingChannels { get; set; } = new();

    [Category(Channels), Description("Echo channels that will log special messages for this game.")]
    public RemoteControlAccessList EchoChannels { get; set; } = new();

    [Category(Operation), Description("Queue joining and auto-toggle settings for this game.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public QueueSettings Queues { get; set; } = new();

    [Category(Operation), Description("Add extra time for slower Switches for this game.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public TimingSettings Timings { get; set; } = new();

    [Category(BotTrade), Description("Default species for \"ItemTrade\" in this game.")]
    [TypeConverter(typeof(ValidSpeciesConverter))]
    public Species ItemTradeSpecies { get; set; } = Species.None;

    [Category(BotTrade), Description("Distribution trade toggles and settings for this game.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public DistributionSettings Distribution { get; set; } = new();
}

