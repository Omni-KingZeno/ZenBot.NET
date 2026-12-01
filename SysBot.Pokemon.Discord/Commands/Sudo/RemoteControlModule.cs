using Discord.Commands;
using PKHeX.Core;
using SysBot.Base;

namespace SysBot.Pokemon.Discord;

[Summary("Remotely controls a bot.")]
public class RemoteControlModule<T> : ModuleBase<SocketCommandContext> where T : PKM, new()
{
    [Command("click")]
    [Summary("Clicks the specified button.")]
    [RequireRoleAccess(nameof(DiscordManager.RolesRemoteControl))]
    public async Task ClickAsync([Summary("Button to press")]SwitchButton b)
    {
        var bot = SysCord<T>.Runner.Bots.Find(z => IsRemoteControlBot(z.Bot));
        bot ??= SysCord<T>.Runner.GetBot(BotIpHelper<T>.Get(SysCord<T>.Runner));
        if (bot == null)
        {
            await ReplyAsync($"No bot is available to execute your command: {b}").ConfigureAwait(false);
            return;
        }

        await ClickAsyncImpl(b, bot).ConfigureAwait(false);
    }

    [Command("click")]
    [Summary("Clicks the specified button.")]
    [RequireSudo]
    public async Task ClickAsync([Summary("Console IP address")]string ip, [Summary("Button to press")]SwitchButton b)
    {
        var bot = SysCord<T>.Runner.GetBot(ip);
        if (bot == null)
        {
            await ReplyAsync($"No bot is available to execute your command: {b}").ConfigureAwait(false);
            return;
        }

        await ClickAsyncImpl(b, bot).ConfigureAwait(false);
    }

    [Command("setStick")]
    [Summary("Sets the stick to the specified position.")]
    [RequireRoleAccess(nameof(DiscordManager.RolesRemoteControl))]
    public async Task SetStickAsync([Summary("Stick to move")]SwitchStick s, [Summary("X position")]short x, [Summary("Y position")]short y, [Summary("Duration in milliseconds")]ushort ms = 1_000)
    {
        var bot = SysCord<T>.Runner.Bots.Find(z => IsRemoteControlBot(z.Bot));
        bot ??= SysCord<T>.Runner.GetBot(BotIpHelper<T>.Get(SysCord<T>.Runner));
        if (bot == null)
        {
            await ReplyAsync($"No bot is available to execute your command: {s}").ConfigureAwait(false);
            return;
        }

        await SetStickAsyncImpl(s, x, y, ms, bot).ConfigureAwait(false);
    }

    [Command("setStick")]
    [Summary("Sets the stick to the specified position.")]
    [RequireSudo]
    public async Task SetStickAsync([Summary("Console IP address")]string ip, [Summary("Stick to move")]SwitchStick s, [Summary("X position")]short x, [Summary("Y position")]short y, [Summary("Duration in milliseconds")]ushort ms = 1_000)
    {
        var bot = SysCord<T>.Runner.GetBot(ip);
        if (bot == null)
        {
            await ReplyAsync($"No bot has that IP address ({ip}).").ConfigureAwait(false);
            return;
        }

        await SetStickAsyncImpl(s, x, y, ms, bot).ConfigureAwait(false);
    }

    [Command("setScreenOn")]
    [Alias("screenOn", "scrOn")]
    [Summary("Turns the screen on")]
    [RequireSudo]
    public Task SetScreenOnAsync([Summary("Console IP address")][Remainder] string ip)
    {
        return SetScreen(true, ip);
    }

    [Command("setScreenOn")]
    [Alias("screenOn", "scrOn")]
    [Summary("Turns the screen on")]
    [RequireSudo]
    public Task SetScreenOnAsync()
    {
        return SetScreen(true, BotIpHelper<T>.Get(SysCord<T>.Runner));
    }

    [Command("setScreenOff")]
    [Alias("screenOff", "scrOff")]
    [Summary("Turns the screen off")]
    [RequireSudo]
    public Task SetScreenOffAsync([Summary("Console IP address")][Remainder] string ip)
    {
        return SetScreen(false, ip);
    }

    [Command("setScreenOff")]
    [Alias("screenOff", "scrOff")]
    [Summary("Turns the screen off")]
    [RequireSudo]
    public Task SetScreenOffAsync()
    {
        return SetScreen(false, BotIpHelper<T>.Get(SysCord<T>.Runner));
    }

    [Command("allScrOn")]
    [Alias("allScreenOn", "setAllScreenOn")]
    [Summary("Turns the screen on for all configured bots.")]
    [RequireSudo]
    public Task SetAllScreenOnAsync()
    {
        return SetScreenAll(true);
    }

    [Command("allScrOff")]
    [Alias("allScreenOff", "setAllScreenOff")]
    [Summary("Turns the screen off for all configured bots.")]
    [RequireSudo]
    public Task SetAllScreenOffAsync()
    {
        return SetScreenAll(false);
    }

    private async Task SetScreen(bool on, string ip)
    {
        var bot = GetBot(ip);
        if (bot == null)
        {
            await ReplyAsync($"No bot has that IP address ({ip}).").ConfigureAwait(false);
            return;
        }

        await SendScreenStateAsync(bot, on, CancellationToken.None).ConfigureAwait(false);
        await ReplyAsync("Screen state set to: " + (on ? "On" : "Off")).ConfigureAwait(false);
    }

    private async Task SetScreenAll(bool on)
    {
        var bots = SysCord<T>.Runner.Bots;
        if (bots.Count == 0)
        {
            await ReplyAsync("No bots configured.").ConfigureAwait(false);
            return;
        }

        int succeeded = 0;
        List<string> failed = [];
        foreach (var bot in bots)
        {
            var b = bot.Bot;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await SendScreenStateAsync(bot, on, cts.Token).ConfigureAwait(false);
                succeeded++;
            }
            catch
            {
                failed.Add($"{b.Config.Connection.IP} ({b.Connection.Label})");
            }
        }

        var state = on ? "On" : "Off";
        var msg = $"Screen state set to {state} for all bots ({succeeded}/{bots.Count}).";
        if (failed.Count > 0)
            msg += $" Failed: {string.Join(", ", failed)}";

        await ReplyAsync(msg).ConfigureAwait(false);
    }

    private static ValueTask<int> SendScreenStateAsync(BotSource<PokeBotState> bot, bool on, CancellationToken token)
    {
        var b = bot.Bot;
        var crlf = b is SwitchRoutineExecutor<PokeBotState> { UseCRLF: true };
        return b.Connection.SendAsync(SwitchCommand.SetScreen(on ? ScreenState.On : ScreenState.Off, crlf), token);
    }

    private static BotSource<PokeBotState>? GetBot(string ip)
    {
        var r = SysCord<T>.Runner;
        return r.GetBot(ip) ?? r.Bots.Find(x => x.IsRunning); // safe fallback for users who mistype IP address for single bot instances
    }

    private async Task ClickAsyncImpl(SwitchButton button, BotSource<PokeBotState> bot)
    {
        if (!Enum.IsDefined(button))
        {
            await ReplyAsync($"Unknown button value: {button}").ConfigureAwait(false);
            return;
        }

        var b = bot.Bot;
        var crlf = b is SwitchRoutineExecutor<PokeBotState> { UseCRLF: true };
        await b.Connection.SendAsync(SwitchCommand.Click(button, crlf), CancellationToken.None).ConfigureAwait(false);
        await ReplyAsync($"{b.Connection.Name} has performed: {button}").ConfigureAwait(false);
    }

    private async Task SetStickAsyncImpl(SwitchStick s, short x, short y, ushort ms, BotSource<PokeBotState> bot)
    {
        if (!Enum.IsDefined(s))
        {
            await ReplyAsync($"Unknown stick: {s}").ConfigureAwait(false);
            return;
        }

        var b = bot.Bot;
        var crlf = b is SwitchRoutineExecutor<PokeBotState> { UseCRLF: true };
        await b.Connection.SendAsync(SwitchCommand.SetStick(s, x, y, crlf), CancellationToken.None).ConfigureAwait(false);
        await ReplyAsync($"{b.Connection.Name} has performed: {s}").ConfigureAwait(false);
        await Task.Delay(ms).ConfigureAwait(false);
        await b.Connection.SendAsync(SwitchCommand.ResetStick(s, crlf), CancellationToken.None).ConfigureAwait(false);
        await ReplyAsync($"{b.Connection.Name} has reset the stick position.").ConfigureAwait(false);
    }

    private static bool IsRemoteControlBot(RoutineExecutor<PokeBotState> botstate)
        => botstate is RemoteControlBotLGPE or RemoteControlBotSWSH or RemoteControlBotBS or RemoteControlBotLA or RemoteControlBotSV;
}
