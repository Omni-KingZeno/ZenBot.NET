using System.ComponentModel;

namespace SysBot.Pokemon.WinForms;

/// <summary>
/// PropertyGrid projection of <see cref="PokeTradeHubConfig"/> that displays only settings shared across all profiles.
/// Per-profile settings (Discord token/channels, Queues, Timings, Distribution, ItemTradeSpecies) are edited under each profile tab.
/// </summary>
internal sealed class SharedHubView(PokeTradeHubConfig hub)
{
    private const string BotConfig = nameof(BotConfig);
    private const string FeatureToggle = nameof(FeatureToggle);
    private const string Operation = nameof(Operation);
    private const string Debug = nameof(Debug);
    private const string BotTrade = nameof(BotTrade);
    private const string BotEncounter = nameof(BotEncounter);
    private const string Integration = nameof(Integration);

    private readonly SharedTradeView _trade = new(hub.Trade);
    private readonly SharedDiscordView _discord = new(hub.Discord);

    [Category(BotConfig), Description("Default game mode used when adding new bots or migrating legacy configs.")]
    public GameMode DefaultMode
    {
        get => hub.Mode;
        set => hub.Mode = value;
    }

    [Category(BotConfig), Description("Program Dark Mode theme. Restart to apply changes.")]
    public bool DarkMode
    {
        get => hub.DarkMode;
        set => hub.DarkMode = value;
    }

    [Category(FeatureToggle), Description("When enabled, the bot will press the B button occasionally when it is not processing anything (to avoid sleep).")]
    public bool AntiIdle
    {
        get => hub.AntiIdle;
        set => hub.AntiIdle = value;
    }

    [Category(FeatureToggle), Description("Enables text logs. Restart to apply changes.")]
    public bool LoggingEnabled
    {
        get => hub.LoggingEnabled;
        set => hub.LoggingEnabled = value;
    }

    [Category(FeatureToggle), Description("Maximum number of old text log files to retain. Set this to <= 0 to disable log cleanup. Restart to apply changes.")]
    public int MaxArchiveFiles
    {
        get => hub.MaxArchiveFiles;
        set => hub.MaxArchiveFiles = value;
    }

    [Category(Debug), Description("Skips creating bots when the program is started; helpful for testing integrations.")]
    public bool SkipConsoleBotCreation
    {
        get => hub.SkipConsoleBotCreation;
        set => hub.SkipConsoleBotCreation = value;
    }

    [Category(Operation)]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public LegalitySettings Legality => hub.Legality;

    [Category(Operation)]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public FolderSettings Folder => hub.Folder;

    [Category(BotTrade), Description("Shared trade bot settings (ItemTradeSpecies is configured per profile).")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public SharedTradeView Trade => _trade;

    [Category(BotTrade)]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public SeedCheckSettings SeedCheckSWSH => hub.SeedCheckSWSH;

    [Category(BotTrade)]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public TradeAbuseSettings TradeAbuse => hub.TradeAbuse;

    [Category(BotEncounter)]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public EncounterSettings EncounterSWSH => hub.EncounterSWSH;

    [Category(BotEncounter)]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public RaidSettings RaidSWSH => hub.RaidSWSH;

    [Category(BotEncounter), Description("Stop conditions for EncounterBot.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public StopConditionSettings StopConditions => hub.StopConditions;

    [Category(Integration), Description("Shared Discord settings (Token, Status, HelloResponse, ModuleBlacklist, TradeEmbedSettings, and channels are configured per profile).")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public SharedDiscordView Discord => _discord;

    [Category(Integration)]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public TwitchSettings Twitch => hub.Twitch;

    [Category(Integration)]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public YouTubeSettings YouTube => hub.YouTube;

    [Category(Integration), Description("Configure generation of assets for streaming.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public StreamSettings Stream => hub.Stream;

    [Category(Integration), Description("Allows favored users to join the queue with a more favorable position than unfavored users.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public FavoredPrioritySettings Favoritism => hub.Favoritism;
}

internal sealed class SharedTradeView(TradeSettings trade)
{
    private const string TradeCode = nameof(TradeCode);
    private const string TradeConfig = nameof(TradeConfig);
    private const string Dumping = nameof(Dumping);
    private const string Counts = nameof(Counts);

    public override string ToString() => "Shared Trade Settings";

    [Category(TradeConfig), Description("Time to wait for a trade partner in seconds.")]
    public int TradeWaitTime { get => trade.TradeWaitTime; set => trade.TradeWaitTime = value; }

    [Category(TradeConfig), Description("Max amount of time in seconds pressing A to wait for a trade to process.")]
    public int MaxTradeConfirmTime { get => trade.MaxTradeConfirmTime; set => trade.MaxTradeConfirmTime = value; }

    [Category(TradeCode), Description("Minimum Link Code.")]
    public int MinTradeCode { get => trade.MinTradeCode; set => trade.MinTradeCode = value; }

    [Category(TradeCode), Description("Maximum Link Code.")]
    public int MaxTradeCode { get => trade.MaxTradeCode; set => trade.MaxTradeCode = value; }

    [Category(TradeCode), Description("Banned Trade Codes.")]
    public List<uint> BannedTradeCodes { get => trade.BannedTradeCodes; set => trade.BannedTradeCodes = value; }

    [Category(Dumping), Description("Dump Trade: Dumping routine will stop after a maximum number of dumps from a single user.")]
    public int MaxDumpsPerTrade { get => trade.MaxDumpsPerTrade; set => trade.MaxDumpsPerTrade = value; }

    [Category(Dumping), Description("Dump Trade: Dumping routine will stop after spending x seconds in trade.")]
    public int MaxDumpTradeTime { get => trade.MaxDumpTradeTime; set => trade.MaxDumpTradeTime = value; }

    [Category(Dumping), Description("Dump Trade: If enabled, Dumping routine will output legality check information to the user.")]
    public bool DumpTradeLegalityCheck { get => trade.DumpTradeLegalityCheck; set => trade.DumpTradeLegalityCheck = value; }

    [Category(TradeConfig), Description("When enabled, the screen will be turned off during normal bot loop operation to save power.")]
    public bool ScreenOff { get => trade.ScreenOff; set => trade.ScreenOff = value; }

    [Category(TradeConfig), Description("When enabled, disallows requesting Pokémon from outside of their original context.")]
    public bool DisallowNonNatives { get => trade.DisallowNonNatives; set => trade.DisallowNonNatives = value; }

    [Category(TradeConfig), Description("When enabled, disallows requesting Pokémon if they have a HOME Tracker.")]
    public bool DisallowTracked { get => trade.DisallowTracked; set => trade.DisallowTracked = value; }

    [Category(TradeConfig), Description("Use Trade Partner details (OT, TID, SID, Gender), when legally possible.")]
    public bool UseTradePartnerDetails { get => trade.UseTradePartnerDetails; set => trade.UseTradePartnerDetails = value; }

    [Category(TradeConfig), Description("When enabled, the bot will automatically cancel a trade if offered a Pokémon that will evolve.")]
    public bool DisallowTradeEvolve { get => trade.DisallowTradeEvolve; set => trade.DisallowTradeEvolve = value; }

    [Category(Counts), Description("When enabled, the counts will be emitted when a status check is requested.")]
    public bool EmitCountsOnStatusCheck { get => trade.EmitCountsOnStatusCheck; set => trade.EmitCountsOnStatusCheck = value; }
}

internal sealed class SharedDiscordView(DiscordSettings discord)
{
    private const string Startup = nameof(Startup);
    private const string Operation = nameof(Operation);
    private const string Roles = nameof(Roles);
    private const string Users = nameof(Users);
    private const string Embeds = nameof(Embeds);

    public override string ToString() => "Shared Discord Settings";

    [Category(Startup), Description("Toggle to handle commands asynchronously or synchronously.")]
    public bool AsyncCommands { get => discord.AsyncCommands; set => discord.AsyncCommands = value; }

    [Category(Startup), Description("Indicates the Discord presence status color only considering bots that are Trade-type.")]
    public bool BotColorStatusTradeOnly { get => discord.BotColorStatusTradeOnly; set => discord.BotColorStatusTradeOnly = value; }

    [Category(Operation), Description("Link to the Twitch channel associated with the bot host.")]
    public string StreamLink { get => discord.StreamLink; set => discord.StreamLink = value; }

    [Category(Operation), Description("Link to support the bot host with donations.")]
    public string DonationLink { get => discord.DonationLink; set => discord.DonationLink = value; }

    [Category(Roles), Description("Users with this role are allowed to enter the Trade queue.")]
    public RemoteControlAccessList RoleCanTrade { get => discord.RoleCanTrade; set => discord.RoleCanTrade = value; }

    [Category(Roles), Description("Users with this role are allowed to enter the Seed Check queue.")]
    public RemoteControlAccessList RoleCanSeedCheck { get => discord.RoleCanSeedCheck; set => discord.RoleCanSeedCheck = value; }

    [Category(Roles), Description("Users with this role are allowed to enter the Clone queue.")]
    public RemoteControlAccessList RoleCanClone { get => discord.RoleCanClone; set => discord.RoleCanClone = value; }

    [Category(Roles), Description("Users with this role are allowed to enter the Dump queue.")]
    public RemoteControlAccessList RoleCanDump { get => discord.RoleCanDump; set => discord.RoleCanDump = value; }

    [Category(Roles), Description("Users with this role are allowed to use Giveaway.")]
    public RemoteControlAccessList RoleCanGiveaway { get => discord.RoleCanGiveaway; set => discord.RoleCanGiveaway = value; }

    [Category(Roles), Description("Users with this role are allowed to remotely control the console (if running as Remote Control Bot).")]
    public RemoteControlAccessList RoleRemoteControl { get => discord.RoleRemoteControl; set => discord.RoleRemoteControl = value; }

    [Category(Roles), Description("Users with this role are allowed to bypass command restrictions.")]
    public RemoteControlAccessList RoleSudo { get => discord.RoleSudo; set => discord.RoleSudo = value; }

    [Category(Roles), Description("Users with this role are allowed to join the queue with a better position.")]
    public RemoteControlAccessList RoleFavored { get => discord.RoleFavored; set => discord.RoleFavored = value; }

    [Category(Users), Description("Users with these user IDs cannot use the bot.")]
    public RemoteControlAccessList UserBlacklist { get => discord.UserBlacklist; set => discord.UserBlacklist = value; }

    [Category(Users), Description("Comma separated Discord user IDs that will have sudo access to the Bot Hub.")]
    public RemoteControlAccessList GlobalSudoList { get => discord.GlobalSudoList; set => discord.GlobalSudoList = value; }

    [Category(Users), Description("Disabling this will remove global sudo support.")]
    public bool AllowGlobalSudo { get => discord.AllowGlobalSudo; set => discord.AllowGlobalSudo = value; }

    [Category(Operation), Description("Returns PKMs of Pokémon shown in the trade to the user.")]
    public bool ReturnPKMs { get => discord.ReturnPKMs; set => discord.ReturnPKMs = value; }

    [Category(Operation), Description("Replies to users if they are not allowed to use a given command in the channel. When false, the bot will silently ignore them instead.")]
    public bool ReplyCannotUseCommandInChannel { get => discord.ReplyCannotUseCommandInChannel; set => discord.ReplyCannotUseCommandInChannel = value; }

    [Category(Operation), Description("Bot listens to channel messages to reply with a ShowdownSet whenever a PKM file is attached (not with a command).")]
    public bool ConvertPKMToShowdownSet { get => discord.ConvertPKMToShowdownSet; set => discord.ConvertPKMToShowdownSet = value; }

    [Category(Operation), Description("Bot can reply with a ShowdownSet in Any channel the bot can see, instead of only channels the bot has been whitelisted to run in.")]
    public bool ConvertPKMReplyAnyChannel { get => discord.ConvertPKMReplyAnyChannel; set => discord.ConvertPKMReplyAnyChannel = value; }

    [Category(Embeds), Description("Use embeds for trade start messages.")]
    public bool UseTradeStartEmbeds { get => discord.UseTradeStartEmbeds; set => discord.UseTradeStartEmbeds = value; }

    [Category(Embeds), Description("Select the display method for trade embeds. Leave as 'None' to disable embed display.")]
    public TradeEmbedDisplay UseTradeEmbeds { get => discord.UseTradeEmbeds; set => discord.UseTradeEmbeds = value; }

    [Category(Embeds), Description("Settings for Discord embeds used with the Announcement command.")]
    public AnnouncementEmbedSettings AnnouncementEmbedSettings { get => discord.AnnouncementEmbedSettings; set => discord.AnnouncementEmbedSettings = value; }
}

