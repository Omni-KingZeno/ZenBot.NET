using System.Text.Json;
using PKHeX.Core;
using SysBot.Base;
using SysBot.Pokemon.Z3;

namespace SysBot.Pokemon.ConsoleApp;

public static class Program
{
    private const string ConfigPath = "config.json";

    private static void Main(string[] args)
    {
        Console.WriteLine("Starting up...");
        if (args.Length > 1)
            Console.WriteLine("This program does not support command line arguments.");

        if (!File.Exists(ConfigPath))
        {
            ExitNoConfig();
            return;
        }

        try
        {
            var lines = File.ReadAllText(ConfigPath);
            var cfg = JsonSerializer.Deserialize(lines, ProgramConfigContext.Default.ProgramConfig) ?? new ProgramConfig();
            PokeTradeBotSWSH.SeedChecker = new Z3SeedSearchHandler<PK8>();
            BotContainer.RunBots(cfg);
        }
        catch (Exception)
        {
            Console.WriteLine("Unable to start bots with saved config file. Please copy your config from the WinForms project or delete it and reconfigure.");
            Console.ReadKey();
        }
    }

    private static void ExitNoConfig()
    {
        var bot = new PokeBotState { Connection = new SwitchConnectionConfig { IP = "192.168.0.1", Port = 6000 }, InitialRoutine = PokeRoutineType.FlexTrade };
        var cfg = new ProgramConfig { Bots = [bot] };
        var created = JsonSerializer.Serialize(cfg, ProgramConfigContext.Default.ProgramConfig);
        File.WriteAllText(ConfigPath, created);
        Console.WriteLine("Created new config file since none was found in the program's path. Please configure it and restart the program.");
        Console.WriteLine("It is suggested to configure this config file using the GUI project if possible, as it will help you assign values correctly.");
        Console.WriteLine("Press any key to exit.");
        Console.ReadKey();
    }
}

public static class BotContainer
{
    private static readonly Dictionary<string, IPokeBotRunner> Runners = new(StringComparer.OrdinalIgnoreCase);
    private static bool IsRunning;
    private static bool IsStopping;

    public static void RunBots(ProgramConfig prog)
    {
        prog.EnsurePrimaryHubSynced();
        LogUtil.AddForwarder(ConsoleForwarder.Instance);

        foreach (var bot in prog.Bots)
        {
            var mode = bot.Mode ?? prog.Hub.Mode;
            var profile = prog.GetBotProfile(bot);
            bot.Mode = mode;
            bot.Profile = profile;
            bot.Initialize();

            var runner = GetOrCreateRunner(prog, profile, mode);
            if (!AddBot(runner, bot, mode))
                Console.WriteLine($"Failed to add bot: {bot}");
        }

        if (prog.Bots.Length == 0 || prog.Hub.SkipConsoleBotCreation)
        {
            foreach (var (profile, settings) in prog.GameHubs)
            {
                if (!string.IsNullOrWhiteSpace(settings.Token))
                    _ = GetOrCreateRunner(prog, profile, prog.GetProfileMode(profile));
            }
        }

        if (Runners.Count == 0)
            _ = GetOrCreateRunner(prog, prog.Hub.Mode.ToString(), prog.Hub.Mode);

        var dupTokens = Runners.Values
            .Select(r => (r.ProfileName, Token: prog.GetProfileSettings(r.ProfileName, r.Mode).Token.Trim()))
            .Where(x => !string.IsNullOrEmpty(x.Token))
            .GroupBy(x => x.Token, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => string.Join(", ", g.Select(x => x.ProfileName)))
            .ToList();
        if (dupTokens.Count > 0)
            Console.WriteLine($"Warning: The following active profiles share the same Discord bot token: {string.Join(" | ", dupTokens)}.");

        foreach (var runner in Runners.Values)
            runner.StartAll();

        Console.WriteLine($"Started all bots (Count: {prog.Bots.Length}, Profiles: {string.Join(", ", Runners.Keys)}).");

        IsRunning = true;
        WaitForExit();
    }

    private static void WaitForExit()
    {
        var msg = Console.IsInputRedirected
            ? "Running without console input. Waiting for exit signal."
            : "Press CTRL-C to stop execution. Feel free to minimize this window.";
        Console.WriteLine(msg);

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            if (IsStopping)
                return; // Already stopping, don't double stop.
            // Try as best we can to shut down.
            StopProcess("Process exit detected. Stopping all bots.");
        };
        Console.CancelKeyPress += (_, e) =>
        {
            if (IsStopping)
                return; // Already stopping, don't double stop.
            e.Cancel = true; // Gracefully exit after stopping all bots.
            StopProcess("Cancel key detected. Stopping all bots.");
        };

        while (IsRunning)
            System.Threading.Thread.Sleep(1000);
    }

    private static void StopProcess(string message)
    {
        IsStopping = true;
        Console.WriteLine(message);
        foreach (var runner in Runners.Values)
            runner.StopAll();
        Runners.Clear();
        IsRunning = false;
    }

    private static IPokeBotRunner GetOrCreateRunner(ProgramConfig prog, string profile, GameMode mode)
    {
        var key = string.IsNullOrWhiteSpace(profile) ? mode.ToString() : profile.Trim();
        if (Runners.TryGetValue(key, out var existing))
            return existing;

        var hub = prog.BuildHubConfig(key, mode);
        var runner = CreateRunner(hub);
        runner.ProfileName = key;
        Runners[key] = runner;
        return runner;
    }

    private static IPokeBotRunner CreateRunner(PokeTradeHubConfig hub) => hub.Mode switch
    {
        GameMode.LGPE => new PokeBotRunnerImpl<PB7>(hub, new BotFactory7LGPE()),
        GameMode.SWSH => new PokeBotRunnerImpl<PK8>(hub, new BotFactory8SWSH()),
        GameMode.BDSP => new PokeBotRunnerImpl<PB8>(hub, new BotFactory8BS()),
        GameMode.LA   => new PokeBotRunnerImpl<PA8>(hub, new BotFactory8LA()),
        GameMode.SV   => new PokeBotRunnerImpl<PK9>(hub, new BotFactory9SV()),
        GameMode.LZA  => new PokeBotRunnerImpl<PA9>(hub, new BotFactory9LZA()),
        _ => throw new IndexOutOfRangeException("Unsupported mode."),
    };

    private static bool AddBot(IPokeBotRunner env, PokeBotState cfg, GameMode mode)
    {
        if (!cfg.IsValid())
        {
            Console.WriteLine($"{cfg}'s config is not valid.");
            return false;
        }

        PokeRoutineExecutorBase newBot;
        try
        {
            newBot = env.CreateBotFromConfig(cfg);
        }
        catch
        {
            Console.WriteLine($"Current Mode ({mode}) does not support this type of bot ({cfg.CurrentRoutineType}).");
            return false;
        }
        try
        {
            env.Add(newBot);
        }
        catch (ArgumentException ex)
        {
            Console.WriteLine(ex.Message);
            return false;
        }

        Console.WriteLine($"Added: {cfg}: {cfg.InitialRoutine}");
        return true;
    }
}
