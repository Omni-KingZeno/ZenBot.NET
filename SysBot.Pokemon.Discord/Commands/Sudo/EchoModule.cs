using Discord;
using Discord.Commands;
using Discord.WebSocket;
using SysBot.Base;

namespace SysBot.Pokemon.Discord;

public class EchoModule(SysCordContext cord) : ModuleBase<SocketCommandContext>
{
    private class EchoChannel(ulong ChannelId, string ChannelName, Action<string> Action)
    {
        public readonly ulong ChannelID = ChannelId;
        public readonly string ChannelName = ChannelName;
        public readonly Action<string> Action = Action;
    }

    private static readonly Lock ChannelsLock = new();
    private static readonly Dictionary<string, Dictionary<ulong, EchoChannel>> ProfileChannels = new(StringComparer.OrdinalIgnoreCase);

    private static string NormalizeKey(string? profileTag) => string.IsNullOrWhiteSpace(profileTag) ? string.Empty : profileTag;

    private static Dictionary<ulong, EchoChannel> GetChannelsUnlocked(string? profileTag)
    {
        var key = NormalizeKey(profileTag);
        if (!ProfileChannels.TryGetValue(key, out var map))
        {
            map = [];
            ProfileChannels[key] = map;
        }
        return map;
    }

    public static void RestoreChannels(DiscordSocketClient discord, DiscordSettings cfg, string? profileTag = null)
    {
        foreach (var ch in cfg.EchoChannels)
        {
            if (discord.GetChannel(ch.ID) is ISocketMessageChannel c)
                TryAddEchoChannel(c, ch.ID, profileTag);
        }

        if (cfg.EchoChannels.List.Count > 0)
        {
            var identity = string.IsNullOrWhiteSpace(profileTag) ? "Echo" : $"Echo[{profileTag}]";
            LogUtil.LogInfo("Added echo notification to Discord channel(s) on Bot startup.", identity);
        }
    }

    [Command("echoHere")]
    [Summary("Makes the echo special messages to the channel.")]
    [RequireSudo]
    public async Task AddEchoAsync()
    {
        var c = Context.Channel;
        var cid = c.Id;
        if (!TryAddEchoChannel(c, cid, cord.Runner.ProfileName))
        {
            await ReplyAsync("Already notifying here.").ConfigureAwait(false);
            return;
        }

        // Add to discord global loggers (saves on program close)
        cord.Settings.EchoChannels.AddIfNew([GetReference(Context.Channel)]);
        await ReplyAsync("Added Echo output to this channel!").ConfigureAwait(false);
    }

    private static bool TryAddEchoChannel(ISocketMessageChannel c, ulong cid, string? profileTag = null)
    {
        Action<string> action = msg => c.SendMessageAsync(msg);
        lock (ChannelsLock)
        {
            var channels = GetChannelsUnlocked(profileTag);
            if (channels.ContainsKey(cid))
                return false;

            var entry = new EchoChannel(cid, c.Name, action);
            channels.Add(cid, entry);
        }

        EchoUtil.AddForwarder(action);
        return true;
    }

    public static bool IsEchoChannel(ISocketMessageChannel c)
    {
        var cid = c.Id;
        lock (ChannelsLock)
            return ProfileChannels.Values.Any(map => map.ContainsKey(cid));
    }

    [Command("echoInfo")]
    [Summary("Dumps the special message (Echo) settings.")]
    [RequireSudo]
    public async Task DumpEchoInfoAsync()
    {
        KeyValuePair<ulong, EchoChannel>[] entries;
        lock (ChannelsLock)
            entries = [.. GetChannelsUnlocked(cord.Runner.ProfileName)];

        foreach (var c in entries)
            await ReplyAsync($"{c.Key} - {c.Value}").ConfigureAwait(false);
    }

    [Command("echoClear")]
    [Summary("Clears the special message echo settings in that specific channel.")]
    [RequireSudo]
    public async Task ClearEchosAsync()
    {
        var id = Context.Channel.Id;
        EchoChannel? echo;
        lock (ChannelsLock)
            GetChannelsUnlocked(cord.Runner.ProfileName).Remove(id, out echo);

        if (echo is null)
        {
            await ReplyAsync("Not echoing in this channel.").ConfigureAwait(false);
            return;
        }

        EchoUtil.RemoveForwarder(echo.Action);
        cord.Settings.EchoChannels.RemoveAll(z => z.ID == id);
        await ReplyAsync($"Echoes cleared from channel: {Context.Channel.Name}").ConfigureAwait(false);
    }

    [Command("echoClearAll")]
    [Summary("Clears all the special message Echo channel settings.")]
    [RequireSudo]
    public async Task ClearEchosAllAsync()
    {
        EchoChannel[] removed;
        lock (ChannelsLock)
        {
            var channels = GetChannelsUnlocked(cord.Runner.ProfileName);
            removed = [.. channels.Values];
            channels.Clear();
        }

        foreach (var entry in removed)
        {
            await ReplyAsync($"Echoing cleared from {entry.ChannelName} ({entry.ChannelID})!").ConfigureAwait(false);
            EchoUtil.RemoveForwarder(entry.Action);
        }

        cord.Settings.EchoChannels.Clear();
        await ReplyAsync("Echoes cleared from all channels!").ConfigureAwait(false);
    }

    private RemoteControlAccess GetReference(IChannel channel) => new()
    {
        ID = channel.Id,
        Name = channel.Name,
        Comment = $"Added by {Context.User.Username} on {DateTime.Now:yyyy.MM.dd-hh:mm:ss}",
    };
}
