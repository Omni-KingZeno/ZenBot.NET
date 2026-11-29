using Discord;
using Discord.Commands;
using Discord.WebSocket;
using SysBot.Base;

namespace SysBot.Pokemon.Discord;

public class LogModule(SysCordContext cord) : ModuleBase<SocketCommandContext>
{
    private static readonly Lock ChannelsLock = new();
    private static readonly Dictionary<string, Dictionary<ulong, ChannelLogger>> ProfileChannels = new(StringComparer.OrdinalIgnoreCase);

    private static string NormalizeKey(string? profileTag) => string.IsNullOrWhiteSpace(profileTag) ? string.Empty : profileTag;

    private static Dictionary<ulong, ChannelLogger> GetChannelsUnlocked(string? profileTag)
    {
        var key = NormalizeKey(profileTag);
        if (!ProfileChannels.TryGetValue(key, out var map))
        {
            map = [];
            ProfileChannels[key] = map;
        }
        return map;
    }

    public static void RestoreLogging(DiscordSocketClient discord, DiscordSettings settings, string? profileTag = null)
    {
        foreach (var ch in settings.LoggingChannels)
        {
            if (discord.GetChannel(ch.ID) is ISocketMessageChannel c)
                TryAddLogChannel(c, ch.ID, profileTag);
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
        if (!TryAddLogChannel(c, cid, cord.Runner.ProfileName))
        {
            await ReplyAsync("Already logging here.").ConfigureAwait(false);
            return;
        }

        // Add to discord global loggers (saves on program close)
        cord.Settings.LoggingChannels.AddIfNew([GetReference(Context.Channel)]);
        await ReplyAsync("Added logging output to this channel!").ConfigureAwait(false);
    }

    private static bool TryAddLogChannel(ISocketMessageChannel c, ulong cid, string? profileTag = null)
    {
        ChannelLogger logger;
        lock (ChannelsLock)
        {
            var channels = GetChannelsUnlocked(profileTag);
            if (channels.ContainsKey(cid))
                return false;

            logger = new ChannelLogger(cid, c, profileTag);
            channels.Add(cid, logger);
        }

        LogUtil.AddForwarder(logger);
        return true;
    }

    [Command("logInfo")]
    [Summary("Dumps the logging settings.")]
    [RequireSudo]
    public async Task DumpLogInfoAsync()
    {
        KeyValuePair<ulong, ChannelLogger>[] entries;
        lock (ChannelsLock)
            entries = [.. GetChannelsUnlocked(cord.Runner.ProfileName)];

        foreach (var c in entries)
            await ReplyAsync($"{c.Key} - {c.Value}").ConfigureAwait(false);
    }

    [Command("logClear")]
    [Summary("Clears the logging settings in that specific channel.")]
    [RequireSudo]
    public async Task ClearLogsAsync()
    {
        var id = Context.Channel.Id;
        ChannelLogger? log;
        lock (ChannelsLock)
            GetChannelsUnlocked(cord.Runner.ProfileName).Remove(id, out log);

        if (log is null)
        {
            await ReplyAsync("Not logging in this channel.").ConfigureAwait(false);
            return;
        }

        LogUtil.RemoveForwarder(log);
        cord.Settings.LoggingChannels.RemoveAll(z => z.ID == id);
        await ReplyAsync($"Logging cleared from channel: {Context.Channel.Name}").ConfigureAwait(false);
    }

    [Command("logClearAll")]
    [Summary("Clears all the logging settings.")]
    [RequireSudo]
    public async Task ClearLogsAllAsync()
    {
        ChannelLogger[] removed;
        lock (ChannelsLock)
        {
            var channels = GetChannelsUnlocked(cord.Runner.ProfileName);
            removed = [.. channels.Values];
            channels.Clear();
        }

        foreach (var entry in removed)
        {
            await ReplyAsync($"Logging cleared from {entry.ChannelName} ({entry.ChannelID})!").ConfigureAwait(false);
            LogUtil.RemoveForwarder(entry);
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
