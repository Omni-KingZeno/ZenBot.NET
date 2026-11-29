using Discord;
using Discord.Commands;
using Discord.WebSocket;
using PKHeX.Core;
using SysBot.Base;
using SysBot.Pokemon.Discord.Helpers;

namespace SysBot.Pokemon.Discord;

public class TradeStartModule<T> : ModuleBase<SocketCommandContext> where T : PKM, new()
{
    private class TradeStartAction(ulong ChannelId, Action<PokeRoutineExecutorBase, PokeTradeDetail<T>> messager, string channel)
        : ChannelAction<PokeRoutineExecutorBase, PokeTradeDetail<T>>(ChannelId, messager, channel);

    private static readonly Dictionary<PokeTradeHub<T>, Dictionary<ulong, TradeStartAction>> HubChannels = [];

    private static Dictionary<ulong, TradeStartAction> GetChannels(PokeTradeHub<T> hub)
    {
        if (!HubChannels.TryGetValue(hub, out var map))
        {
            map = [];
            HubChannels[hub] = map;
        }
        return map;
    }

    private static void Remove(PokeTradeHub<T> hub, TradeStartAction entry)
    {
        GetChannels(hub).Remove(entry.ChannelID);
        hub.Queues.Forwarders.Remove(entry.Action);
    }

    public static void RestoreTradeStarting(DiscordSocketClient discord, PokeTradeHub<T>? hub = null, string? profileTag = null)
    {
        var targetHub = hub ?? SysCord<T>.Runner.Hub;
        var cfg = targetHub.Config.Discord;
        var channels = GetChannels(targetHub);
        foreach (var ch in cfg.TradeStartingChannels)
        {
            if (!channels.ContainsKey(ch.ID) && discord.GetChannel(ch.ID) is ISocketMessageChannel c)
                AddLogChannel(c, ch.ID, discord, targetHub);
        }

        if (cfg.TradeStartingChannels.List.Count > 0)
        {
            var tag = string.IsNullOrWhiteSpace(profileTag) ? targetHub.Config.Mode.ToString() : profileTag;
            LogUtil.LogInfo("Added Trade Start Notification to Discord channel(s) on Bot startup.", $"Discord[{tag}]");
        }
    }

    public static bool IsStartChannel(ulong cid)
    {
        return GetChannels(SysCord<T>.Runner.Hub).ContainsKey(cid);
    }

    [Command("startHere")]
    [Summary("Makes the bot log trade starts to the channel.")]
    [RequireSudo]
    public async Task AddLogAsync()
    {
        var hub = SysCord<T>.Runner.Hub;
        var channels = GetChannels(hub);
        var c = Context.Channel;
        var cid = c.Id;
        if (channels.TryGetValue(cid, out _))
        {
            await ReplyAsync("Already logging here.").ConfigureAwait(false);
            return;
        }

        AddLogChannel(c, cid, Context.Client, hub);

        // Add to discord global loggers (saves on program close)
        hub.Config.Discord.TradeStartingChannels.AddIfNew([GetReference(Context.Channel)]);
        await ReplyAsync("Added Start Notification output to this channel!").ConfigureAwait(false);
    }

    private static void AddLogChannel(ISocketMessageChannel c, ulong cid, DiscordSocketClient client, PokeTradeHub<T> hub)
    {
        void Logger(PokeRoutineExecutorBase bot, PokeTradeDetail<T> detail)
        {
            if (detail.Type == PokeTradeType.Random || detail.IsRetry)
                return;
            if (hub.Config.Discord.UseTradeStartEmbeds)
                _ = SendStartEmbedAsync(client, hub, c, detail);
            else
                c.SendMessageAsync(GetMessage(bot, detail));
        }

        Action<PokeRoutineExecutorBase, PokeTradeDetail<T>> l = Logger;
        hub.Queues.Forwarders.Add(l);
        static string GetMessage(PokeRoutineExecutorBase bot, PokeTradeDetail<T> detail) => $"> [{DateTime.Now:hh:mm:ss}] - {bot.Connection.Label} is now trading (ID {detail.Id}) {detail.Trainer.TrainerName}";

        var entry = new TradeStartAction(cid, l, c.Name);
        GetChannels(hub).Add(cid, entry);
    }

    private static async Task SendStartEmbedAsync(DiscordSocketClient client, PokeTradeHub<T> hub, ISocketMessageChannel c, PokeTradeDetail<T> detail)
    {
        try
        {
            string? avatar = null;
            if (!detail.IsTwitchTrade && detail.Trainer.ID != 0)
            {
                // GetUser reads the cache, fall back to REST.
                IUser? user = client.GetUser(detail.Trainer.ID) ?? await client.GetUserAsync(detail.Trainer.ID).ConfigureAwait(false);
                avatar = user?.GetAvatarUrl() ?? user?.GetDefaultAvatarUrl();
            }
            await c.SendMessageAsync(embed: BuildTradeStartEmbed(hub, detail, avatar)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogUtil.LogSafe(ex, nameof(TradeStartModule<T>));
        }
    }

    private static Embed BuildTradeStartEmbed(PokeTradeHub<T> hub, PokeTradeDetail<T> detail, string? resolvedAvatarUrl)
    {
        PKMStringWrapper<T> Strings = new(detail.TradeData, hub.Config.Discord.TradeEmbedSettings, detail.Type);

        var pokemonName = detail.Type switch
        {
            PokeTradeType.ItemTrade  => $"**Sending:** {Strings.HeldItem}",
            PokeTradeType.MysteryEgg => "**Sending:** Mystery Egg",
            PokeTradeType.Clone      => "**Activating:** Cloning Pod",
            PokeTradeType.Dump       => "**Activating:** Pokémon Scanner",
            PokeTradeType.Seed       => "**Activating:** Seed Checker",
            _                        => $"**Sending:** {Strings.Species}{(Strings.HasForm ? $"-{Strings.Form}" : "")}"
        };

        var color = detail.TradeData.Species == 0 ? Color.Purple
            : EmbedColorHelper.GetDiscordColor(detail.TradeData.IsShiny
            ? EmbedColorHelper.ShinyMap[((Species)detail.TradeData.Species, detail.TradeData.Form)]
            : (PersonalColor)detail.TradeData.PersonalInfo.Color);

        var twitchIcon = "https://raw.githubusercontent.com/Omni-KingZeno/Pokemon-Sprites/refs/heads/main/Bot/Twitch.png";
        var discordIcon = "https://raw.githubusercontent.com/Omni-KingZeno/Pokemon-Sprites/refs/heads/main/Bot/Discord.png";
        var avatarUrl = detail.IsTwitchTrade
            ? twitchIcon
            : detail.Trainer.ID == 0 ? discordIcon
            : resolvedAvatarUrl ?? discordIcon;

        var thumbnailUrl = detail.Type == PokeTradeType.ItemTrade ? Strings.GetItemImgURL(Strings.HeldItem) : Strings.GetImageURL();
        var footerURL = detail.Type == PokeTradeType.ItemTrade ? Strings.GetImageURL() : detail.TradeData.Species == 0 ? null : Strings.GetBallImageURL();

        return new EmbedBuilder()
            .WithAuthor("Trade Started", iconUrl: avatarUrl)
            .WithDescription($"{pokemonName}\n**Trader:** {detail.Trainer.TrainerName}")
            .WithColor(color)
            .WithFooter($"Trade ID: {detail.Id}", footerURL)
            .WithThumbnailUrl(thumbnailUrl)
            .Build();
    }

    [Command("startInfo")]
    [Summary("Dumps the Start Notification settings.")]
    [RequireSudo]
    public async Task DumpLogInfoAsync()
    {
        foreach (var c in GetChannels(SysCord<T>.Runner.Hub))
            await ReplyAsync($"{c.Key} - {c.Value}").ConfigureAwait(false);
    }

    [Command("startClear")]
    [Summary("Clears the Start Notification settings in that specific channel.")]
    [RequireSudo]
    public async Task ClearLogsAsync()
    {
        var hub = SysCord<T>.Runner.Hub;
        var cfg = hub.Config.Discord;
        if (GetChannels(hub).TryGetValue(Context.Channel.Id, out var entry))
            Remove(hub, entry);
        cfg.TradeStartingChannels.RemoveAll(z => z.ID == Context.Channel.Id);
        await ReplyAsync($"Start Notifications cleared from channel: {Context.Channel.Name}").ConfigureAwait(false);
    }

    [Command("startClearAll")]
    [Summary("Clears all the Start Notification settings.")]
    [RequireSudo]
    public async Task ClearLogsAllAsync()
    {
        var hub = SysCord<T>.Runner.Hub;
        var channels = GetChannels(hub);
        foreach (var l in channels)
        {
            var entry = l.Value;
            await ReplyAsync($"Logging cleared from {entry.ChannelName} ({entry.ChannelID}!").ConfigureAwait(false);
            hub.Queues.Forwarders.Remove(entry.Action);
        }
        channels.Clear();
        hub.Config.Discord.TradeStartingChannels.Clear();
        await ReplyAsync("Start Notifications cleared from all channels!").ConfigureAwait(false);
    }

    private RemoteControlAccess GetReference(IChannel channel) => new()
    {
        ID = channel.Id,
        Name = channel.Name,
        Comment = $"Added by {Context.User.Username} on {DateTime.Now:yyyy.MM.dd-hh:mm:ss}",
    };
}
