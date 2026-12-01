using System.Text;
using Discord;
using Discord.Commands;
using SysBot.Base;

namespace SysBot.Pokemon.Discord;

[Summary("Controls bots across all game modes and profiles.")]
// ReSharper disable once UnusedType.Global
public class GlobalBotModule : ModuleBase<SocketCommandContext>
{
    private static List<IPokeBotRunner> GetRunnersWithBots() =>
        PokeBotRunnerRegistry.GetAll().Where(r => r.Bots.Count > 0).ToList();

    [Command("globalStatus")]
    [Alias("gStatus", "allStatus")]
    [Summary("Gets the status of bots across all profiles.")]
    [RequireSudo]
    public async Task GetGlobalStatusAsync()
    {
        var runners = GetRunnersWithBots();
        if (runners.Count == 0)
        {
            await ReplyAsync("No bots configured across any profile.").ConfigureAwait(false);
            return;
        }

        const int maxBlockLength = 1900;
        var sb = new StringBuilder();
        foreach (var runner in runners)
        {
            var header = $"[{runner.ProfileName} ({runner.Mode})]";
            if (sb.Length > 0 && sb.Length + header.Length + 1 > maxBlockLength)
            {
                await ReplyAsync(Format.Code(sb.ToString())).ConfigureAwait(false);
                sb.Clear();
            }
            sb.AppendLine(header);

            foreach (var bot in runner.Bots)
            {
                if (bot.Bot is not PokeRoutineExecutorBase b)
                    continue;

                var line = $"- {b.Connection.Name} | {b.Connection.Label} - {b.Config.CurrentRoutineType} ~ {b.LastTime:hh:mm:ss} | {b.LastLogged}";
                if (sb.Length > 0 && sb.Length + line.Length + 1 > maxBlockLength)
                {
                    await ReplyAsync(Format.Code(sb.ToString())).ConfigureAwait(false);
                    sb.Clear();
                    sb.AppendLine(header);
                }
                sb.AppendLine(line);
            }
        }

        if (sb.Length > 0)
            await ReplyAsync(Format.Code(sb.ToString())).ConfigureAwait(false);
    }

    [Command("globalStartAll")]
    [Alias("gStartAll", "startAllProfiles")]
    [Summary("Starts all bots across every configured profile.")]
    [RequireSudo]
    public Task GlobalStartAllAsync() =>
        RunAcrossAllProfilesAsync(r => r.StartAll(), "Start");

    [Command("globalStopAll")]
    [Alias("gStopAll", "stopAllProfiles")]
    [Summary("Stops all bots across every configured profile.")]
    [RequireSudo]
    public Task GlobalStopAllAsync() =>
        RunAcrossAllProfilesAsync(r => r.StopAll(), "Stop");

    [Command("globalIdleAll")]
    [Alias("gIdleAll", "globalPauseAll", "gPauseAll")]
    [Summary("Commands all bots across every configured profile to Idle.")]
    [RequireSudo]
    public Task GlobalIdleAllAsync() =>
        RunAcrossAllProfilesAsync(r => r.PauseAll(), "Idle");

    [Command("globalRestartAll")]
    [Alias("gRestartAll", "restartAllProfiles")]
    [Summary("Restarts all bots across every configured profile.")]
    [RequireSudo]
    public Task GlobalRestartAllAsync() => RunAcrossAllProfilesAsync(runner =>
    {
        runner.InitializeStart();
        foreach (var bot in runner.Bots)
        {
            bot.Bot.Connection.Reset();
            bot.Start();
        }
    }, "Restart");

    [Command("globalPeekAll")]
    [Alias("gPeekAll")]
    [Summary("Takes and sends a screenshot from every bot across all profiles.")]
    [RequireSudo]
    public async Task GlobalPeekAllAsync()
    {
        var runners = GetRunnersWithBots();
        if (runners.Count == 0)
        {
            await ReplyAsync("No bots available to take a screenshot.").ConfigureAwait(false);
            return;
        }

        const string img = "cap.jpg";
        foreach (var runner in runners)
        {
            foreach (var bot in runner.Bots)
            {
                var ip = bot.Bot.Config.Connection.IP;
                var label = bot.Bot.Connection.Label;
                byte[] bytes;
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    bytes = await bot.Bot.Connection.PixelPeek(cts.Token).ConfigureAwait(false);
                }
                catch
                {
                    bytes = [];
                }

                if (bytes.Length <= 1)
                {
                    await ReplyAsync($"[{runner.ProfileName}] Failed to take a screenshot for bot at {ip} ({label}). Is the bot connected?").ConfigureAwait(false);
                    continue;
                }

                using var ms = new MemoryStream(bytes);
                var embed = new EmbedBuilder { ImageUrl = $"attachment://{img}", Color = Color.Purple }
                    .WithFooter(new EmbedFooterBuilder { Text = $"[{runner.ProfileName}] Captured image from bot at address {ip} ({label})." });
                await Context.Channel.SendFileAsync(ms, img, "", embed: embed.Build()).ConfigureAwait(false);
            }
        }
    }

    [Command("globalScrOn")]
    [Alias("gScrOn", "globalScreenOn")]
    [Summary("Turns the screen on for all bots across all profiles.")]
    [RequireSudo]
    public Task GlobalScreenOnAsync() => SetScreenGlobalAsync(true);

    [Command("globalScrOff")]
    [Alias("gScrOff", "globalScreenOff")]
    [Summary("Turns the screen off for all bots across all profiles.")]
    [RequireSudo]
    public Task GlobalScreenOffAsync() => SetScreenGlobalAsync(false);

    private async Task RunAcrossAllProfilesAsync(Action<IPokeBotRunner> action, string verb)
    {
        var runners = GetRunnersWithBots();
        if (runners.Count == 0)
        {
            await ReplyAsync("No bots configured across any profile.").ConfigureAwait(false);
            return;
        }

        int totalBots = 0;
        foreach (var runner in runners)
        {
            totalBots += runner.Bots.Count;
            action(runner);
        }

        await Context.Channel.EchoAndReply($"All bots across {runners.Count} profile(s) ({totalBots} bot(s)) have been commanded to {verb}.").ConfigureAwait(false);
    }

    private async Task SetScreenGlobalAsync(bool on)
    {
        var runners = GetRunnersWithBots();
        if (runners.Count == 0)
        {
            await ReplyAsync("No bots configured across any profile.").ConfigureAwait(false);
            return;
        }

        int totalBots = 0;
        int succeeded = 0;
        List<string> failed = [];
        foreach (var runner in runners)
        {
            foreach (var bot in runner.Bots)
            {
                totalBots++;
                var b = bot.Bot;
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    var crlf = b is SwitchRoutineExecutor<PokeBotState> { UseCRLF: true };
                    await b.Connection.SendAsync(SwitchCommand.SetScreen(on ? ScreenState.On : ScreenState.Off, crlf), cts.Token).ConfigureAwait(false);
                    succeeded++;
                }
                catch
                {
                    failed.Add($"[{runner.ProfileName}] {b.Config.Connection.IP} ({b.Connection.Label})");
                }
            }
        }

        var state = on ? "On" : "Off";
        var msg = $"Screen state set to {state} across {runners.Count} profile(s) ({succeeded}/{totalBots}).";
        if (failed.Count > 0)
            msg += $" Failed: {string.Join(", ", failed)}";

        await ReplyAsync(msg).ConfigureAwait(false);
    }
}

