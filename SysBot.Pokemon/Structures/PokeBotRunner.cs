using System.Collections.Concurrent;
using PKHeX.Core;
using SysBot.Base;

namespace SysBot.Pokemon;

public static class PokeBotRunnerRegistry
{
    private static readonly ConcurrentDictionary<IPokeBotRunner, byte> Runners = new(ReferenceEqualityComparer.Instance);

    public static void Register(IPokeBotRunner runner) => Runners.TryAdd(runner, 0);

    public static void Unregister(IPokeBotRunner runner) => Runners.TryRemove(runner, out _);

    public static IReadOnlyList<IPokeBotRunner> GetAll() =>
        Runners.Keys.OrderBy(r => r.ProfileName, StringComparer.OrdinalIgnoreCase).ToList();
}

public interface IPokeBotRunner
{
    PokeTradeHubConfig Config { get; }
    GameMode Mode { get; }
    string ProfileName { get; set; }
    bool RunOnce { get; }
    bool IsRunning { get; }
    IReadOnlyList<BotSource<PokeBotState>> Bots { get; }

    void StartAll();
    void StopAll();
    void PauseAll();
    void ResumeAll();
    void InitializeStart();

    void Add(PokeRoutineExecutorBase newbot);
    void Remove(IConsoleBotConfig state, bool callStop);

    BotSource<PokeBotState>? GetBot(PokeBotState state);
    PokeRoutineExecutorBase CreateBotFromConfig(PokeBotState cfg);
    bool SupportsRoutine(PokeRoutineType pokeRoutineType);
}

public abstract class PokeBotRunner<T>(PokeTradeHub<T> hub, BotFactory<T> Factory)
    : BotRunner<PokeBotState>, IPokeBotRunner
    where T : PKM, new()
{
    public PokeTradeHub<T> Hub => hub;

    public PokeTradeHubConfig Config => Hub.Config;
    public GameMode Mode => Hub.Config.Mode;

    private string? _profileName;
    public string ProfileName
    {
        get => string.IsNullOrWhiteSpace(_profileName) ? Hub.Config.Mode.ToString() : _profileName;
        set => _profileName = value;
    }

    protected PokeBotRunner(PokeTradeHubConfig config, BotFactory<T> factory) : this(new PokeTradeHub<T>(config), factory)
    {
    }

    protected virtual void AddIntegrations() { }

    public override void Add(RoutineExecutor<PokeBotState> bot)
    {
        PokeBotRunnerRegistry.Register(this);
        bot.LogProfileTag = ProfileName;
        base.Add(bot);
        if (bot is PokeRoutineExecutorBase b && b.Config.InitialRoutine.IsTradeBot())
            Hub.Bots.Add(b);
    }

    public override bool Remove(IConsoleBotConfig cfg, bool callStop)
    {
        var bot = GetBot(cfg)?.Bot;
        if (bot is PokeRoutineExecutorBase b && b.Config.InitialRoutine.IsTradeBot())
            Hub.Bots.Remove(b);
        return base.Remove(cfg, callStop);
    }

    public override void StartAll()
    {
        InitializeStart();

        if (!Hub.Config.SkipConsoleBotCreation)
            base.StartAll();
    }

    public override void InitializeStart()
    {
        PokeBotRunnerRegistry.Register(this);
        if (RunOnce)
            return;

        var previousProfile = LogUtil.CurrentProfile;
        LogUtil.CurrentProfile = ProfileName;
        try
        {
            AutoLegalityWrapper.EnsureInitialized(Hub.Config.Legality);

            AddIntegrations();
            AddTradeBotMonitors();

            base.InitializeStart();
        }
        finally
        {
            LogUtil.CurrentProfile = previousProfile;
        }
    }

    public override void StopAll()
    {
        base.StopAll();

        // bots currently don't de-register
        Thread.Sleep(100);
        int count = Hub.BotSync.Barrier.ParticipantCount;
        if (count != 0)
            Hub.BotSync.Barrier.RemoveParticipants(count);
    }

    public override void PauseAll()
    {
        if (!Hub.Config.SkipConsoleBotCreation)
            base.PauseAll();
    }

    public override void ResumeAll()
    {
        if (!Hub.Config.SkipConsoleBotCreation)
            base.ResumeAll();
    }

    private void AddTradeBotMonitors()
    {
        var profileTag = ProfileName;
        Task.Run(async () =>
        {
            LogUtil.CurrentProfile = profileTag;
            await new QueueMonitor<T>(Hub).MonitorOpenQueue(CancellationToken.None).ConfigureAwait(false);
        });

        var path = Hub.Config.Folder.DistributeFolder;
        if (!Directory.Exists(path))
            LogUtil.LogError("The distribution folder was not found. Please verify that it exists!");

        var gaPath = Hub.Config.Folder.GiveawayFolder;
        if (!Directory.Exists(gaPath))
            LogUtil.LogError("The Giveaway folder was not found. Please verify that it exists!");

        var stPath = Hub.Config.Folder.SurpriseTradeFolder;
        if (!string.IsNullOrWhiteSpace(stPath) && !Directory.Exists(stPath))
            LogUtil.LogError("The Surprise Trade folder was not found. Please verify that it exists!");

        path = Hub.Config.Folder.DumpFolder;
        if (Hub.Config.Folder.Dump && !Directory.Exists(path))
            LogUtil.LogError("The program is configured to dump files, but the dump folder was not found. Please verify that it exists!");

        var pool = Hub.Ledy.Pool;
        if (!pool.Reload(Hub.Config.Folder.DistributeFolder))
            LogUtil.LogError("Nothing to distribute for Empty Trade Queues!");
        var GApool = Hub.Giveaway.Pool;
        if (!GApool.Reload(Hub.Config.Folder.GiveawayFolder))
            LogUtil.LogError("Nothing found in Giveaway pool.");
        var surprisePool = Hub.Surprise.Pool;
        if (!string.IsNullOrWhiteSpace(stPath) && !surprisePool.Reload(stPath))
            LogUtil.LogInfo("Nothing found in Surprise Trade pool.", nameof(SurprisePool<T>));
    }

    IReadOnlyList<BotSource<PokeBotState>> IPokeBotRunner.Bots => Bots;
    public PokeRoutineExecutorBase CreateBotFromConfig(PokeBotState cfg) => Factory.CreateBot(Hub, cfg);
    public BotSource<PokeBotState>? GetBot(PokeBotState state) => base.GetBot(state);
    void IPokeBotRunner.Remove(IConsoleBotConfig state, bool callStop) => Remove(state, callStop);
    public void Add(PokeRoutineExecutorBase newbot) => Add((RoutineExecutor<PokeBotState>)newbot);
    public bool SupportsRoutine(PokeRoutineType t) => Factory.SupportsRoutine(t);
}
