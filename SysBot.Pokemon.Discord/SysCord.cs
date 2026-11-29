using System.Reflection;
using Discord;
using Discord.Commands;
using Discord.Rest;
using Discord.WebSocket;
using Fergun.Interactive;
using Microsoft.Extensions.DependencyInjection;
using PKHeX.Core;
using SysBot.Base;
using static Discord.GatewayIntents;

namespace SysBot.Pokemon.Discord;

public sealed class SysCordContext(DiscordManager manager, PokeTradeHubConfig hubConfig, DiscordSocketClient client, IPokeBotRunner runner)
{
    public DiscordManager Manager { get; } = manager;
    public DiscordSettings Settings => Manager.Config;
    public PokeTradeHubConfig HubConfig { get; } = hubConfig;
    public DiscordSocketClient Client { get; } = client;
    public IPokeBotRunner Runner { get; } = runner;
    public RestApplication? App { get; internal set; }
    public List<ulong> Admins => Manager.Admins;
    public List<ulong> Developers => Manager.Developers;
}

public static class SysCordSettings
{
    private static readonly AsyncLocal<SysCordContext?> _current = new();
    private static DiscordManager _fallbackManager = null!;
    private static PokeTradeHubConfig _fallbackHubConfig = null!;
    private static readonly List<ulong> _fallbackAdmins = [];
    private static readonly List<ulong> _fallbackDevelopers = [];

    internal static SysCordContext? Current
    {
        get => _current.Value;
        set => _current.Value = value;
    }

    public static DiscordManager Manager
    {
        get => _current.Value?.Manager ?? _fallbackManager;
        internal set => _fallbackManager = value;
    }

    public static DiscordSettings Settings => Manager.Config;

    public static PokeTradeHubConfig HubConfig
    {
        get => _current.Value?.HubConfig ?? _fallbackHubConfig;
        internal set => _fallbackHubConfig = value;
    }

    public static List<ulong> Admins => _current.Value?.Admins ?? _fallbackAdmins;
    public static List<ulong> Developers => _current.Value?.Developers ?? _fallbackDevelopers;
}

public sealed partial class SysCord<T> where T : PKM, new()
{
    private static PokeBotRunner<T> _fallbackRunner = null!;
    private static RestApplication _fallbackApp = null!;
    private static DiscordSocketClient _fallbackClient = new();

    public static PokeBotRunner<T> Runner
    {
        get => (SysCordSettings.Current?.Runner as PokeBotRunner<T>) ?? _fallbackRunner;
        private set => _fallbackRunner = value;
    }

    public static RestApplication App
    {
        get => SysCordSettings.Current?.App ?? _fallbackApp;
        private set => _fallbackApp = value;
    }

    public static DiscordSocketClient _client
    {
        get => SysCordSettings.Current?.Client ?? _fallbackClient;
        set => _fallbackClient = value;
    }

    private readonly PokeBotRunner<T> InstanceRunner;
    private readonly DiscordSocketClient Client;
    private readonly DiscordManager Manager;
    private readonly SysCordContext CordContext;
    public readonly PokeTradeHub<T> Hub;
    private string ProfileTag => InstanceRunner.ProfileName;

    // Keep the CommandService and DI container around for use with commands.
    // These two types require you install the Discord.Net.Commands package.
    private readonly CommandService _commands;
    private readonly IServiceProvider _services;

    // Track loading of Echo/Logging channels, so they aren't loaded multiple times.
    private bool MessageChannelsLoaded { get; set; }

    public SysCord(PokeBotRunner<T> runner)
    {
        InstanceRunner = runner;
        Runner = runner;
        Hub = runner.Hub;
        Manager = new DiscordManager(Hub.Config.Discord);

        Client = new DiscordSocketClient(new DiscordSocketConfig
        {
            // How much logging do you want to see?
            LogLevel = LogSeverity.Info,
            GatewayIntents = Guilds | GuildMessages | DirectMessages,
            // If you or another service needs to do anything with messages
            // (ex. checking Reactions, checking the content of edited/deleted messages),
            // you must set the MessageCacheSize. You may adjust the number as needed.
            //MessageCacheSize = 50,
        });
        _client = Client;

        CordContext = new SysCordContext(Manager, Hub.Config, Client, runner);
        SysCordSettings.Manager = Manager;
        SysCordSettings.HubConfig = Hub.Config;

        _commands = new CommandService(new CommandServiceConfig
        {
            // Again, log level:
            LogLevel = LogSeverity.Info,

            // This makes commands get run on the task thread pool instead on the websocket read thread.
            // This ensures long-running logic can't block the websocket connection.
            DefaultRunMode = Hub.Config.Discord.AsyncCommands ? RunMode.Async : RunMode.Sync,

            // There's a few more properties you can set,
            // for example, case-insensitive commands.
            CaseSensitiveCommands = false,
        });

        // Subscribe the logging handler to both the client and the CommandService.
        Client.Log += Log;
        _commands.Log += Log;

        // Setup your DI container.
        _services = ConfigureServices();

        // Distribution embeds: resolve channels lazily (cache first, REST fallback) and wrap idle-distribution notifiers.
        DistributionEmbeds.ChannelLookup = id => Client.GetChannel(id) as ISocketMessageChannel;
        async Task<IMessageChannel?> ResolveChannelAsync(ulong id) =>
            Client.GetChannel(id) as IMessageChannel ?? await Client.GetChannelAsync(id).ConfigureAwait(false) as IMessageChannel;
        Hub.Queues.DistributionNotifierFactory = inner => new DistributionEmbedNotifier<T>(inner, Hub, ResolveChannelAsync);
    }

    // If any services require the client, or the CommandService, or something else you keep on hand,
    // pass them as parameters into this method as needed.
    // If this method is getting pretty long, you can separate it out into another file using partials.
    private ServiceProvider ConfigureServices()
    {
        var interactiveConfig = new InteractiveConfig
        {
            DefaultTimeout = TimeSpan.FromSeconds(30),
            ReturnAfterSendingPaginator = true,
            LogLevel = LogSeverity.Info,
        };

        var interactive = new InteractiveService(Client, interactiveConfig);
        interactive.Log += Log;

        var map = new ServiceCollection()
            .AddSingleton(Client)
            .AddSingleton(CordContext)
            .AddSingleton(Manager)
            .AddSingleton(Hub.Config)
            .AddSingleton(interactiveConfig)
            .AddSingleton(interactive);

        // When all your required services are in the collection, build the container.
        // Tip: There's an overload taking in a 'validateScopes' bool to make sure
        // you haven't made any mistakes in your dependency graph.
        return map.BuildServiceProvider();
    }

    // Example of a logging handler. This can be reused by add-ons
    // that ask for a Func<LogMessage, Task>.

    private Task Log(LogMessage msg)
    {
        var text = $"[{msg.Severity,8}] {msg.Source}: {msg.Message} {msg.Exception}";
        Console.ForegroundColor = GetTextColor(msg.Severity);
        Console.WriteLine($"{DateTime.Now,-19} {text}");
        Console.ResetColor();

        LogUtil.LogText($"SysCord[{ProfileTag}]: {text}", ProfileTag);

        return Task.CompletedTask;
    }

    private static ConsoleColor GetTextColor(LogSeverity sv) => sv switch
    {
        LogSeverity.Critical => ConsoleColor.Red,
        LogSeverity.Error => ConsoleColor.Red,

        LogSeverity.Warning => ConsoleColor.Yellow,
        LogSeverity.Info => ConsoleColor.White,

        LogSeverity.Verbose => ConsoleColor.DarkGray,
        LogSeverity.Debug => ConsoleColor.DarkGray,
        _ => Console.ForegroundColor,
    };

    public async Task MainAsync(string apiToken, CancellationToken token)
    {
        SysCordSettings.Current = CordContext;
        LogUtil.CurrentGame = ProfileTag;

        // Centralize the logic for commands into a separate method.
        await InitCommands().ConfigureAwait(false);

        // Login and connect.
        await Client.LoginAsync(TokenType.Bot, apiToken).ConfigureAwait(false);
        await Client.StartAsync().ConfigureAwait(false);

        var app = await Client.GetApplicationInfoAsync().ConfigureAwait(false);
        CordContext.App = app;
        App = app;
        Manager.Owner = app.Owner.Id;
        Manager.Admins.Add(app.Owner.Id);

        if (app.Team != null)
        {
            foreach (var Member in app.Team.TeamMembers)
            {
                if (Member.Role is TeamRole.Owner or TeamRole.Admin)
                    Manager.Admins.Add(Member.User.Id);

                if (Member.Role is TeamRole.Developer)
                    Manager.Developers.Add(Member.User.Id);
            }
        }

        // Wait infinitely so your bot actually stays connected.
        await MonitorStatusAsync(token).ConfigureAwait(false);
    }

    public async Task InitCommands()
    {
        var assembly = Assembly.GetExecutingAssembly();

        await _commands.AddModulesAsync(assembly, _services).ConfigureAwait(false);
        var genericTypes = assembly.DefinedTypes.Where(z => z.IsSubclassOf(typeof(ModuleBase<SocketCommandContext>)) && z.IsGenericType);
        foreach (var t in genericTypes)
        {
            var genModule = t.MakeGenericType(typeof(T));
            await _commands.AddModuleAsync(genModule, _services).ConfigureAwait(false);
        }
        var modules = _commands.Modules.ToList();

        var blacklist = Hub.Config.Discord.ModuleBlacklist
            .Replace("Module", "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(z => z.Trim()).ToList();

        foreach (var module in modules)
        {
            var name = module.Name;
            name = name.Replace("Module", "");
            var gen = name.IndexOf('`');
            if (gen != -1)
                name = name[..gen];
            if (blacklist.Any(z => z.Equals(name, StringComparison.OrdinalIgnoreCase)))
                await _commands.RemoveModuleAsync(module).ConfigureAwait(false);
        }

        // Subscribe a handler to see if a message invokes a command.
        Client.Ready += LoadLoggingAndEcho;
        Client.MessageReceived += HandleMessageAsync;
    }

    private async Task HandleMessageAsync(SocketMessage arg)
    {
        SysCordSettings.Current = CordContext;
        LogUtil.CurrentGame = ProfileTag;

        // Bail out if it's a System Message.
        if (arg is not SocketUserMessage msg)
            return;

        // We don't want the bot to respond to itself or other bots.
        if (msg.Author.Id == Client.CurrentUser.Id || msg.Author.IsBot)
            return;

        // Log if the message is a user DM
        if (msg.Channel is SocketDMChannel)
        {
            if (!Manager.Admins.Contains(msg.Author.Id) && !Manager.Developers.Contains(msg.Author.Id) && !Hub.Config.Discord.GlobalSudoList.Contains(msg.Author.Id))
            {
                LogUtil.LogInfo($"{msg.Author.Username} ({msg.Author.Id}), {(msg.Content == "" ? "Attachment:" : $"Message: {msg.Content}")}", $"DirectMessage[{ProfileTag}]");
                if (msg.Attachments.Count > 0)
                {
                    foreach (var channel in Hub.Config.Discord.LoggingChannels)
                    {
                        foreach (var att in msg.Attachments)
                        {
                            if (Client.GetChannel(channel.ID) is ISocketMessageChannel c)
                                await c.SendMessageAsync(att.Url).ConfigureAwait(false);
                        }
                    }
                }
                return;
            }
        }

        // Create a number to track where the prefix ends and the command begins
        int pos = 0;
        if (msg.HasMentionPrefix(Client.CurrentUser, ref pos) &&
            await TryHandleCommandAsync(msg, pos).ConfigureAwait(false))
        {
            return;
        }

        await TryHandleMessageAsync(msg).ConfigureAwait(false);
    }

    private async Task TryHandleMessageAsync(SocketMessage msg)
    {
        // should this be a service?
        if (msg.Attachments.Count > 0)
        {
            var mgr = Manager;
            var cfg = mgr.Config;
            if (cfg.ConvertPKMToShowdownSet && (cfg.ConvertPKMReplyAnyChannel || mgr.CanUseCommandChannel(msg.Channel.Id)))
            {
                foreach (var att in msg.Attachments)
                    await msg.Channel.RepostPKMAsShowdownAsync(att).ConfigureAwait(false);
            }
        }
    }

    private async Task<bool> TryHandleCommandAsync(SocketUserMessage msg, int pos)
    {
        // Create a Command Context.
        var context = new SocketCommandContext(Client, msg);

        // Check Permission
        var mgr = Manager;
        if (!mgr.CanUseCommandUser(msg.Author.Id))
        {
            await msg.Channel.SendMessageAsync("You are not permitted to use this command.").ConfigureAwait(false);
            return true;
        }
        if (App.Team != null ? !mgr.CanUseCommandChannel(msg.Channel.Id) && !Manager.Admins.Contains(msg.Author.Id) & !Manager.Developers.Contains(msg.Author.Id) : !mgr.CanUseCommandChannel(msg.Channel.Id) && msg.Author.Id != mgr.Owner && !mgr.CanUseSudo(context.User.Id))
        {
            if (Hub.Config.Discord.ReplyCannotUseCommandInChannel)
                await msg.Channel.SendMessageAsync("You can't use that command here.").ConfigureAwait(false);
            return true;
        }

        // Execute the command. (result does not indicate a return value, 
        // rather an object stating if the command executed successfully).
        var guild = msg.Channel is SocketGuildChannel g ? g.Guild.Name : "Unknown Guild";
        await Log(new LogMessage(LogSeverity.Info, "Command", $"Executing command from {guild}#{msg.Channel.Name}:@{msg.Author.Username}. Content: {msg}")).ConfigureAwait(false);
        var result = await _commands.ExecuteAsync(context, pos, _services).ConfigureAwait(false);

        if (result.Error == CommandError.UnknownCommand)
            return false;

        // Uncomment the following lines if you want the bot
        // to send a message if it failed.
        // This does not catch errors from commands with 'RunMode.Async',
        // subscribe a handler for '_commands.CommandExecuted' to see those.
        if (!result.IsSuccess)
            await msg.Channel.SendMessageAsync(result.ErrorReason).ConfigureAwait(false);
        return true;
    }

    private async Task MonitorStatusAsync(CancellationToken token)
    {
        const int Interval = 20; // seconds
        // Check datetime for update
        UserStatus state = UserStatus.Idle;
        while (!token.IsCancellationRequested)
        {
            var time = DateTime.Now;
            var lastLogged = LogUtil.LastLogged;
            if (Hub.Config.Discord.BotColorStatusTradeOnly)
            {
                var recent = Hub.Bots.ToArray()
                    .Where(z => z.Config.InitialRoutine.IsTradeBot())
                    .MaxBy(z => z.LastTime);
                lastLogged = recent?.LastTime ?? time;
            }
            var delta = time - lastLogged;
            var gap = TimeSpan.FromSeconds(Interval) - delta;

            bool noQueue = !Hub.Queues.Info.GetCanQueue();
            if (gap <= TimeSpan.Zero)
            {
                var idle = noQueue ? UserStatus.DoNotDisturb : UserStatus.Idle;
                if (idle != state)
                {
                    state = idle;
                    await Client.SetStatusAsync(state).ConfigureAwait(false);
                }
                await Task.Delay(2_000, token).ConfigureAwait(false);
                continue;
            }

            var active = noQueue ? UserStatus.DoNotDisturb : UserStatus.Online;
            if (active != state)
            {
                state = active;
                await Client.SetStatusAsync(state).ConfigureAwait(false);
            }
            await Task.Delay(gap, token).ConfigureAwait(false);
        }
    }

    private async Task LoadLoggingAndEcho()
    {
        SysCordSettings.Current = CordContext;
        LogUtil.CurrentGame = ProfileTag;

        if (MessageChannelsLoaded)
            return;

        // Restore Echoes
        EchoModule.RestoreChannels(Client, Hub.Config.Discord, ProfileTag);

        // Restore Logging
        LogModule.RestoreLogging(Client, Hub.Config.Discord, ProfileTag);
        TradeStartModule<T>.RestoreTradeStarting(Client, Hub, ProfileTag);

        // Don't let it load more than once in case of Discord hiccups.
        await Log(new LogMessage(LogSeverity.Info, "LoadLoggingAndEcho()", "Logging and Echo channels loaded!")).ConfigureAwait(false);
        MessageChannelsLoaded = true;

        var game = Hub.Config.Discord.BotGameStatus;
        if (!string.IsNullOrWhiteSpace(game))
            await Client.SetGameAsync(game).ConfigureAwait(false);

        // If this launch follows a Discord-triggered update, report the result.
        await UpdateBridge.AnnounceIfPendingAsync(Client).ConfigureAwait(false);
    }
}
