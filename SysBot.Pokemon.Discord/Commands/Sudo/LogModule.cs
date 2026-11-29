using Discord;
using Discord.Commands;
using Discord.WebSocket;
using SysBot.Base;

namespace SysBot.Pokemon.Discord;

public class LogModule(SysCordContext cord) : ModuleBase<SocketCommandContext>
{
    private static readonly Dictionary<ulong, ChannelLogger> Channels = [];

    public static void RestoreLogging(DiscordSocketClient discord, DiscordSettings settings, string? profileTag = null)
    {
        foreach (var ch in settings.LoggingChannels)
        {
            if (!Channels.ContainsKey(ch.ID) && discord.GetChannel(ch.ID) is ISocketMessageChannel c)
                AddLogChannel(c, ch.ID, profileTag);
        }

        var identity = string.IsNullOrWhiteSpace(profileTag) ? "Discord" : $"Discord[{profileTag}]";
        LogUtil.LogInfo("Added logging to Discord channel(s) on Bot startup.", identity);
    }

    [Command("logHere")]
    [Summary("Makes the bot log to the channel.")]
    [RequireSudo]
    public async Task AddLogAsync()
    {
        var c = Context.Channel;
        var cid = c.Id;
        if (Channels.TryGetValue(cid, out _))
        {
            await ReplyAsync("Already logging here.").ConfigureAwait(false);
            return;
        }

        AddLogChannel(c, cid, cord.Runner.ProfileName);

        // Add to discord global loggers (saves on program close)
        cord.Settings.LoggingChannels.AddIfNew([GetReference(Context.Channel)]);
        await ReplyAsync("Added logging output to this channel!").ConfigureAwait(false);
    }

    private static void AddLogChannel(ISocketMessageChannel c, ulong cid, string? profileTag = null)
    {
        var logger = new ChannelLogger(cid, c, profileTag);
        LogUtil.Forwarders.Add(logger);
        Channels.Add(cid, logger);
    }

    [Command("logInfo")]
    [Summary("Dumps the logging settings.")]
    [RequireSudo]
    public async Task DumpLogInfoAsync()
    {
        foreach (var c in Channels)
            await ReplyAsync($"{c.Key} - {c.Value}").ConfigureAwait(false);
    }

    [Command("logClear")]
    [Summary("Clears the logging settings in that specific channel.")]
    [RequireSudo]
    public async Task ClearLogsAsync()
    {
        var id = Context.Channel.Id;
        if (!Channels.TryGetValue(id, out var log))
        {
            await ReplyAsync("Not echoing in this channel.").ConfigureAwait(false);
            return;
        }
        LogUtil.Forwarders.Remove(log);
        Channels.Remove(Context.Channel.Id);
        cord.Settings.LoggingChannels.RemoveAll(z => z.ID == id);
        await ReplyAsync($"Logging cleared from channel: {Context.Channel.Name}").ConfigureAwait(false);
    }

    [Command("logClearAll")]
    [Summary("Clears all the logging settings.")]
    [RequireSudo]
    public async Task ClearLogsAllAsync()
    {
        var ownedIds = cord.Settings.LoggingChannels.List.Select(z => z.ID).ToHashSet();
        foreach (var id in ownedIds)
        {
            if (!Channels.Remove(id, out var entry))
                continue;
            await ReplyAsync($"Logging cleared from {entry.ChannelName} ({entry.ChannelID}!").ConfigureAwait(false);
            LogUtil.Forwarders.Remove(entry);
        }

        cord.Settings.LoggingChannels.Clear();
        await ReplyAsync("Logging cleared from all channels!").ConfigureAwait(false);
    }

    private RemoteControlAccess GetReference(IChannel channel) => new()
    {
        ID = channel.Id,
        Name = channel.Name,
        Comment = $"Added by {Context.User.Username} on {DateTime.Now:yyyy.MM.dd-hh:mm:ss}",
    };
}
