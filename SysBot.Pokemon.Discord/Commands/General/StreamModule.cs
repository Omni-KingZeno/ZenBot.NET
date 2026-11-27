using Discord.Commands;

namespace SysBot.Pokemon.Discord;

public class StreamModule(SysCordContext cord) : ModuleBase<SocketCommandContext>
{
    [Command("stream")]
    [Alias("streamlink", "twitch", "twitchlink")]
    [Summary("Returns the Host's Stream link.")]
    public async Task StreamMessageAsync()
    {
        if (!string.IsNullOrWhiteSpace(cord.Settings.StreamLink))
            await ReplyAsync($"Here's the Stream link, enjoy :3 {cord.Settings.StreamLink}").ConfigureAwait(false);
        else
            await ReplyAsync("Sorry, there is currently no stream link available.").ConfigureAwait(false);
    }
}
