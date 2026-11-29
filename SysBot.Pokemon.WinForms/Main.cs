using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using PKHeX.Core;
using SysBot.Base;
using SysBot.Pokemon.Discord;

namespace SysBot.Pokemon.WinForms;

public sealed partial class Main : Form
{
    private readonly List<PokeBotState> Bots = [];
    private readonly Dictionary<string, IPokeBotRunner> Runners = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> BotProfileLookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<PokeRoutineExecutorBase, string> ActiveBotProfiles = new();
    private readonly ProgramConfig Config = Program.Config;
    private readonly SharedHubView SharedHub;
    private readonly string BaseTitle;
    private TextBoxForwarder? LogForwarder;
    private bool ControlsLoaded;
    private bool IsAnyRunning => Runners.Values.Any(r => r.IsRunning);

    public Main()
    {
        InitializeComponent();
        BaseTitle = Text;
        SharedHub = new SharedHubView(Config.Hub);
        LogUtil.GameTagResolver = ResolveProfileTag;

        Config.EnsurePrimaryHubSynced();
        _ = GetOrCreateRunner(Config.Hub.Mode.ToString(), Config.Hub.Mode);
        {
            foreach (var bot in Config.Bots)
            {
                bot.Mode ??= Config.Hub.Mode;
                bot.Profile = Config.GetBotProfile(bot);
                bot.Initialize();
                AddBot(bot);
            }
        }
        if (Program.IsDarkTheme)
        {

            foreach (var tab in new[] { Tab_Bots, Tab_Logs, Tab_Hub })
                tab.BackColor = Color.FromArgb(32, 32, 32);

            foreach (var text in new[] { TB_IP, NUD_Port })
                text.BorderStyle = BorderStyle.FixedSingle;
        }

        RTB_Logs.MaxLength = 32_767; // character length
        LoadControls();
        UpdateTitle();
        Task.Run(BotMonitor);

        InitUtil.InitializeStubs(Config.Hub.Mode);

        if (Config.Hub.DarkMode)
        {
            foreach (TabPage tab in TC_Main.TabPages)
                tab.UseVisualStyleBackColor = false;
        }

        if (Config is not { Width: 0, Height: 0 })
        {
            Width = Config.Width;
            Height = Config.Height;
        }

        B_New.Height = CB_Protocol.Height;
        FLP_BotCreator.Height = B_New.Height + B_New.Margin.Vertical;

        RegisterUpdateBridge();

        var pendingUpdate = UpdateBridge.PeekPending();
        var justUpdated = Environment.GetCommandLineArgs().Contains("--updated", StringComparer.OrdinalIgnoreCase);

        if (pendingUpdate is not null)
        {
            Shown += (s, e) =>
            {
                LogUtil.LogInfo("Relaunched after a Discord-triggered update; starting services.", "Update");
                StartAll(sendStartCommand: pendingUpdate.BotsWereRunning);
            };
        }
        else if (justUpdated)
        {
            Shown += (s, e) =>
            {
                ForceToForeground();
                MessageBox.Show(this,
                    "Update Successful!",
                    "Update Complete",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            };
        }
        else
        {
            Shown += async (s, e) => await CheckForUpdateOnStartup();
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private const int SW_RESTORE = 9;

    /// <summary>
    /// Forces this window to the foreground even when Windows' foreground-lock would normally
    /// block it (e.g. when relaunched by a helper script rather than direct user interaction).
    /// Works by briefly attaching this thread's input state to the current foreground thread's,
    /// which is one of the few conditions under which SetForegroundWindow is honored.
    /// </summary>
    private void ForceToForeground()
    {
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;

        IntPtr foregroundWindow = GetForegroundWindow();
        uint foregroundThreadId = GetWindowThreadProcessId(foregroundWindow, out _);
        uint thisThreadId = GetCurrentThreadId();

        bool attached = foregroundThreadId != thisThreadId && AttachThreadInput(foregroundThreadId, thisThreadId, true);

        try
        {
            ShowWindow(Handle, SW_RESTORE);
            SetForegroundWindow(Handle);
            Activate();
        }
        finally
        {
            if (attached)
                AttachThreadInput(foregroundThreadId, thisThreadId, false);
        }
    }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        TC_Main.ItemSize = new((int)(TC_Main.ItemSize.Width * factor.Width), (int)(TC_Main.ItemSize.Height * factor.Height));
        TC_Hub.ItemSize = new((int)(TC_Hub.ItemSize.Width * factor.Height), (int)(TC_Hub.ItemSize.Height * factor.Width));
        TC_Logs.ItemSize = new((int)(TC_Logs.ItemSize.Width * factor.Height), (int)(TC_Logs.ItemSize.Height * factor.Width));
    }


    private ProgramMode GetBotMode(PokeBotState cfg) => cfg.Mode ?? Config.Hub.Mode;

    private string? ResolveProfileTag(string identity)
    {
        if (string.IsNullOrWhiteSpace(identity))
            return LogUtil.CurrentGame;

        if (BotProfileLookup.TryGetValue(identity, out var profile))
            return profile;

        // Connection.Label changes at runtime once the Switch identifies trainer data.
        foreach (var (bot, botProfile) in ActiveBotProfiles)
        {
            if (identity.Equals(bot.Connection.Label, StringComparison.OrdinalIgnoreCase)
                || identity.Equals(bot.Connection.Name, StringComparison.OrdinalIgnoreCase))
            {
                BotProfileLookup[identity] = botProfile;
                return botProfile;
            }
        }

        if (Runners.TryGetValue(identity, out var directRunner))
            return directRunner.ProfileName;

        var open = identity.IndexOf('[');
        var close = open >= 0 ? identity.IndexOf(']', open + 1) : -1;
        if (close > open + 1)
        {
            var bracketed = identity.Substring(open + 1, close - open - 1);
            if (Runners.TryGetValue(bracketed, out var bracketRunner))
                return bracketRunner.ProfileName;
            if (Config.GameHubs.Keys.FirstOrDefault(k => k.Equals(bracketed, StringComparison.OrdinalIgnoreCase)) is { } cfgKey)
                return cfgKey;
            if (Enum.TryParse<ProgramMode>(bracketed, ignoreCase: true, out var parsedMode))
                return parsedMode.ToString();
        }

        if (!string.IsNullOrWhiteSpace(LogUtil.CurrentGame))
            return LogUtil.CurrentGame;

        return null;
    }

    private void RegisterBotLogIdentity(PokeRoutineExecutorBase bot, string profile)
    {
        ActiveBotProfiles[bot] = profile;
        if (!string.IsNullOrWhiteSpace(bot.Connection.Name))
            BotProfileLookup[bot.Connection.Name] = profile;
        if (!string.IsNullOrWhiteSpace(bot.Connection.Label))
            BotProfileLookup[bot.Connection.Label] = profile;
    }

    private void UnregisterBotLogIdentity(PokeRoutineExecutorBase? bot)
    {
        if (bot is null)
            return;
        ActiveBotProfiles.TryRemove(bot, out _);
        if (!string.IsNullOrWhiteSpace(bot.Connection.Name))
            BotProfileLookup.TryRemove(bot.Connection.Name, out _);
        if (!string.IsNullOrWhiteSpace(bot.Connection.Label))
            BotProfileLookup.TryRemove(bot.Connection.Label, out _);
    }

    private IPokeBotRunner GetOrCreateRunner(string profile, ProgramMode mode)
    {
        var key = string.IsNullOrWhiteSpace(profile) ? mode.ToString() : profile.Trim();
        if (Runners.TryGetValue(key, out var existing))
            return existing;

        var hubCfg = Config.BuildHubConfig(key, mode);
        var runner = CreateRunner(hubCfg);
        runner.ProfileName = key;
        Runners[key] = runner;
        return runner;
    }

    private IEnumerable<IPokeBotRunner> GetActiveRunners()
    {
        var profiles = new Dictionary<string, ProgramMode>(StringComparer.OrdinalIgnoreCase);
        foreach (var bot in Bots)
        {
            var p = Config.GetBotProfile(bot);
            profiles.TryAdd(p, GetBotMode(bot));
        }
        foreach (var (profile, gameHub) in Config.GameHubs)
        {
            if (!string.IsNullOrWhiteSpace(gameHub.Token))
                profiles.TryAdd(profile, Config.GetProfileMode(profile));
        }

        if (profiles.Count == 0)
            profiles[Config.Hub.Mode.ToString()] = Config.Hub.Mode;

        return profiles
            .OrderBy(z => z.Value)
            .ThenBy(z => z.Key, StringComparer.OrdinalIgnoreCase)
            .Select(z => GetOrCreateRunner(z.Key, z.Value));
    }

    private static bool SupportsRoutine(ProgramMode mode, PokeRoutineType routine) => mode switch
    {
        ProgramMode.LGPE => new BotFactory7LGPE().SupportsRoutine(routine),
        ProgramMode.SWSH => new BotFactory8SWSH().SupportsRoutine(routine),
        ProgramMode.BDSP => new BotFactory8BS().SupportsRoutine(routine),
        ProgramMode.LA   => new BotFactory8LA().SupportsRoutine(routine),
        ProgramMode.SV   => new BotFactory9SV().SupportsRoutine(routine),
        ProgramMode.LZA  => new BotFactory9LZA().SupportsRoutine(routine),
        _ => false,
    };

    private void UpdateTitle()
    {
        var profiles = Bots.Select(Config.GetBotProfile).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(z => z, StringComparer.OrdinalIgnoreCase).ToList();
        var suffix = profiles.Count == 0 ? Config.Hub.Mode.ToString() : string.Join(", ", profiles);
        Text = $"{BaseTitle} ({suffix})";
    }

    private static IPokeBotRunner CreateRunner(PokeTradeHubConfig hub) => hub.Mode switch
    {
        ProgramMode.LGPE => new PokeBotRunnerImpl<PB7>(hub, new BotFactory7LGPE()),
        ProgramMode.SWSH => new PokeBotRunnerImpl<PK8>(hub, new BotFactory8SWSH()),
        ProgramMode.BDSP => new PokeBotRunnerImpl<PB8>(hub, new BotFactory8BS()),
        ProgramMode.LA   => new PokeBotRunnerImpl<PA8>(hub, new BotFactory8LA()),
        ProgramMode.SV   => new PokeBotRunnerImpl<PK9>(hub, new BotFactory9SV()),
        ProgramMode.LZA  => new PokeBotRunnerImpl<PA9>(hub, new BotFactory9LZA()),
        _ => throw new IndexOutOfRangeException("Unsupported mode."),
    };

    private async Task BotMonitor()
    {
        while (!Disposing)
        {
            try
            {
                foreach (var c in FLP_Bots.Controls.OfType<BotController>())
                    c.ReadState();
            }
            catch
            {
                // Updating the collection by adding/removing bots will change the iterator
                // Can try a for-loop or ToArray, but those still don't prevent concurrent mutations of the array.
                // Just try, and if failed, ignore. Next loop will be fine. Locks on the collection are kinda overkill, since this task is not critical.
            }
            await Task.Delay(2_000).ConfigureAwait(false);
        }
    }

    private void LoadControls()
    {
        var modes = Enum.GetValues<ProgramMode>();
        var gameList = modes.Select(z => new ComboItem(z.ToString(), (int)z)).ToArray();
        CB_Game.DisplayMember = nameof(ComboItem.Text);
        CB_Game.ValueMember = nameof(ComboItem.Value);
        CB_Game.DataSource = gameList;
        CB_Game.SelectedValue = (int)Config.Hub.Mode;

        LogForwarder = new TextBoxForwarder(RTB_Logs, ResolveProfileTag);
        LogUtil.Forwarders.Add(LogForwarder);

        ControlsLoaded = true;
        RefreshGameTabs();
        RefreshProfileOptions(Config.Hub.Mode);
        RefreshRoutineOptions(Config.Hub.Mode);

        var protocols = Enum.GetValues<SwitchProtocol>();
        var listP = protocols.Select(z => new ComboItem(z.ToString(), (int)z)).ToArray();
        CB_Protocol.DisplayMember = nameof(ComboItem.Text);
        CB_Protocol.ValueMember = nameof(ComboItem.Value);
        CB_Protocol.DataSource = listP;
        CB_Protocol.SelectedIndex = (int)SwitchProtocol.WiFi; // default option
    }

    private void RefreshProfileOptions(ProgramMode mode, string? preferredProfile = null)
    {
        var defaultName = mode.ToString();
        var profiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { defaultName };
        foreach (var bot in Bots)
        {
            if (GetBotMode(bot) == mode)
                profiles.Add(Config.GetBotProfile(bot));
        }
        foreach (var (name, runner) in Runners)
        {
            if (runner.Mode == mode)
                profiles.Add(name);
        }
        foreach (var (name, _) in Config.GameHubs)
        {
            if (Config.GetProfileMode(name) == mode)
                profiles.Add(name);
        }

        var ordered = profiles
            .OrderByDescending(p => p.Equals(defaultName, StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        CB_Profile.Items.Clear();
        CB_Profile.Items.AddRange(ordered);
        CB_Profile.Text = !string.IsNullOrWhiteSpace(preferredProfile) ? preferredProfile : defaultName;
    }

    private string[] GetDisplayedProfiles()
    {
        var profiles = new Dictionary<string, ProgramMode>(StringComparer.OrdinalIgnoreCase);
        foreach (var bot in Bots)
            profiles.TryAdd(Config.GetBotProfile(bot), GetBotMode(bot));
        foreach (var (profile, runner) in Runners)
        {
            if (runner.IsRunning || runner.RunOnce)
                profiles.TryAdd(profile, runner.Mode);
        }

        if (profiles.Count == 0)
            profiles[Config.Hub.Mode.ToString()] = Config.Hub.Mode;

        return
        [
            .. profiles
                .OrderBy(z => z.Value)
                .ThenBy(z => z.Key, StringComparer.OrdinalIgnoreCase)
                .Select(z => z.Key),
        ];
    }

    private void RefreshGameTabs()
    {
        if (!ControlsLoaded)
            return;

        var profiles = GetDisplayedProfiles();
        RefreshVerticalTabs(TC_Hub, PG_Hub, "Shared", profiles, TC_Hub_SelectedIndexChanged);
        RefreshVerticalTabs(TC_Logs, RTB_Logs, "All", profiles, TC_Logs_SelectedIndexChanged);
    }

    private static void RefreshVerticalTabs(
        VerticalTabControl tc,
        Control content,
        string firstLabel,
        string[] profiles,
        EventHandler selectionChanged)
    {
        var prevTag = tc.SelectedTab?.Tag as string;

        tc.SelectedIndexChanged -= selectionChanged;
        try
        {
            content.Parent?.Controls.Remove(content);
            tc.TabPages.Clear();

            static TabPage CreatePage(string text, string? tag)
            {
                var page = new TabPage(text) { Tag = tag, Padding = new Padding(0) };
                if (Program.IsDarkTheme)
                {
                    page.BackColor = Color.FromArgb(32, 32, 32);
                    page.UseVisualStyleBackColor = false;
                }
                return page;
            }

            tc.TabPages.Add(CreatePage(firstLabel, null));
            foreach (var profile in profiles)
                tc.TabPages.Add(CreatePage(profile, profile));

            var targetIndex = 0;
            if (prevTag is not null)
            {
                for (int i = 1; i < tc.TabPages.Count; i++)
                {
                    if (tc.TabPages[i].Tag is string tag && tag.Equals(prevTag, StringComparison.OrdinalIgnoreCase))
                    {
                        targetIndex = i;
                        break;
                    }
                }
            }

            tc.SelectedIndex = targetIndex;
        }
        finally
        {
            tc.SelectedIndexChanged += selectionChanged;
        }

        selectionChanged(tc, EventArgs.Empty);
    }

    private void RefreshRoutineOptions(ProgramMode mode)
    {
        var previous = CB_Routine.SelectedValue is int v ? (PokeRoutineType)v : PokeRoutineType.FlexTrade;
        var routines = Enum.GetValues<PokeRoutineType>().Where(z => SupportsRoutine(mode, z)).ToArray();
        var list = routines.Select(z => new ComboItem(z.ToString(), (int)z)).ToArray();
        CB_Routine.DisplayMember = nameof(ComboItem.Text);
        CB_Routine.ValueMember = nameof(ComboItem.Value);
        CB_Routine.DataSource = list;

        if (routines.Contains(previous))
            CB_Routine.SelectedValue = (int)previous;
        else if (routines.Contains(PokeRoutineType.FlexTrade))
            CB_Routine.SelectedValue = (int)PokeRoutineType.FlexTrade;
        else if (routines.Length > 0)
            CB_Routine.SelectedIndex = 0;
    }

    private void CB_Game_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (CB_Game.SelectedValue is int val)
        {
            var mode = (ProgramMode)val;
            RefreshProfileOptions(mode);
            RefreshRoutineOptions(mode);
        }
    }

    private void TC_Hub_SelectedIndexChanged(object? sender, EventArgs e)
    {
        var page = TC_Hub.SelectedTab;
        if (page is null)
            return;

        if (PG_Hub.Parent != page)
            page.Controls.Add(PG_Hub);

        if (page.Tag is not string profile)
        {
            PG_Hub.SelectedObject = SharedHub;
            InitUtil.UpdateSpeciesVersion(Config.Hub.Mode);
            return;
        }

        var mode = Config.GetProfileMode(profile);
        PG_Hub.SelectedObject = Config.GetGameHubSettings(profile, mode);
        InitUtil.UpdateSpeciesVersion(mode);
    }

    private void TC_Logs_SelectedIndexChanged(object? sender, EventArgs e)
    {
        var page = TC_Logs.SelectedTab;
        if (page is null)
            return;

        if (RTB_Logs.Parent != page)
            page.Controls.Add(RTB_Logs);

        LogForwarder?.SetFilter(page.Tag as string);
    }

    private ProgramConfig GetCurrentConfiguration()
    {
        Config.Bots = [.. Bots];
        return Config;
    }

    private void Main_FormClosing(object sender, FormClosingEventArgs e)
    {
        SaveCurrentConfig();
        if (!IsAnyRunning)
            return;

        async Task WaitUntilNotRunning()
        {
            while (IsAnyRunning)
                await Task.Delay(10).ConfigureAwait(false);
        }

        // Try to let all bots hard-stop before ending execution of the entire program.
        WindowState = FormWindowState.Minimized;
        ShowInTaskbar = false;
        foreach (var runner in Runners.Values)
        {
            if (runner.IsRunning)
                runner.StopAll();
        }
        Task.WhenAny(WaitUntilNotRunning(), Task.Delay(5_000)).ConfigureAwait(true).GetAwaiter().GetResult();
    }

    private void SaveCurrentConfig()
    {
        var cfg = GetCurrentConfiguration();
        cfg.Width = Width;
        cfg.Height = Height;
        ConfigLoader.Save(cfg);
    }

    private async void B_Start_Click(object sender, EventArgs e)
    {
        SaveCurrentConfig();
        await CheckForUpdate();

        StartAll();

        if (Bots.Count == 0)
            WinFormsUtil.Alert("No bots configured, but all supporting services have been started.");
    }

    /// <summary>
    /// Starts supporting services (including the Discord bot) and optionally tells every bot to start.
    /// Shows no dialogs, so it is safe for unattended launches.
    /// </summary>
    private void StartAll(bool sendStartCommand = true)
    {
        LogUtil.LogInfo("Starting all bots...", "Form");
        foreach (var runner in GetActiveRunners())
        {
            Config.SyncHubConfig(runner.Config, runner.ProfileName);
            runner.InitializeStart();
        }
        RefreshGameTabs();
        if (sendStartCommand)
            SendAll(BotControlCommand.Start);
        Tab_Logs.Select();
    }

    private void SendAll(BotControlCommand cmd)
    {
        foreach (var c in FLP_Bots.Controls.OfType<BotController>())
            c.SendCommand(cmd, false);

        EchoUtil.Echo($"All bots have been issued a command to {cmd}.");
    }

    private void B_Stop_Click(object sender, EventArgs e)
    {
        var running = IsAnyRunning;
        if (!running && (ModifierKeys & Keys.Alt) == 0)
        {
            WinFormsUtil.Alert("Nothing is currently running.");
            return;
        }

        var cmd = BotControlCommand.Stop;

        if ((ModifierKeys & Keys.Control) != 0 || (ModifierKeys & Keys.Shift) != 0) // either, because remembering which can be hard
        {
            if (running)
            {
                WinFormsUtil.Alert("Commanding all bots to Idle.", "Press Stop (without a modifier key) to hard-stop and unlock control, or press Stop with the modifier key again to resume.");
                cmd = BotControlCommand.Idle;
            }
            else
            {
                WinFormsUtil.Alert("Commanding all bots to resume their original task.", "Press Stop (without a modifier key) to hard-stop and unlock control.");
                cmd = BotControlCommand.Resume;
            }
        }
        SendAll(cmd);
    }

    private void B_RebootStop_Click(object sender, EventArgs e)
    {
        if (IsAnyRunning)
        {
            B_Stop_Click(sender, e);
            Task.Run(async () => { await Task.Delay(3_000).ConfigureAwait(false); });
        }

        SaveCurrentConfig();
        LogUtil.LogInfo("Restarting all the consoles...", "Form");
        foreach (var runner in GetActiveRunners())
        {
            Config.SyncHubConfig(runner.Config, runner.ProfileName);
            runner.InitializeStart();
        }
        SendAll(BotControlCommand.RebootAndStop);
        Tab_Logs.Select();

        if (Bots.Count == 0)
            WinFormsUtil.Alert("No bots configured, but all supporting services have been issued the reboot command.");
    }

    private async void B_Update_Click(object sender, EventArgs e)
    {
        await CheckForUpdate().ConfigureAwait(true);
        WinFormsUtil.Alert("Your're using the latest version!");
    }

    private void B_New_Click(object sender, EventArgs e)
    {
        var cfg = CreateNewBotConfig();
        if (!AddBot(cfg))
        {
            WinFormsUtil.Alert("Unable to add bot; ensure details are valid and not duplicate with an already existing bot.");
            return;
        }
        System.Media.SystemSounds.Asterisk.Play();
    }

    private bool AddBot(PokeBotState cfg)
    {
        if (!cfg.IsValid())
            return false;

        if (Bots.Any(z => z.Connection.Equals(cfg.Connection)))
            return false;

        var mode = GetBotMode(cfg);
        var profile = Config.GetBotProfile(cfg);
        if (Runners.TryGetValue(profile, out var existingRunner) && existingRunner.Mode != mode)
        {
            WinFormsUtil.Alert($"Profile '{profile}' is already configured for {existingRunner.Mode}. Choose a different profile name for {mode}.");
            return false;
        }
        if (Config.GameHubs.Keys.Any(k => k.Equals(profile, StringComparison.OrdinalIgnoreCase)) && Config.GetProfileMode(profile) != mode)
        {
            WinFormsUtil.Alert($"Profile '{profile}' is already configured for {Config.GetProfileMode(profile)}. Choose a different profile name for {mode}.");
            return false;
        }

        cfg.Mode = mode;
        cfg.Profile = profile;
        var runner = GetOrCreateRunner(profile, mode);

        PokeRoutineExecutorBase newBot;
        try
        {
            newBot = runner.CreateBotFromConfig(cfg);
        }
        catch
        {
            Console.WriteLine($"Mode ({mode}) does not support this type of bot ({cfg.CurrentRoutineType}).");
            return false;
        }

        try
        {
            runner.Add(newBot);
        }
        catch (ArgumentException ex)
        {
            WinFormsUtil.Error(ex.Message);
            return false;
        }

        RegisterBotLogIdentity(newBot, profile);
        AddBotControl(runner, cfg);
        Bots.Add(cfg);
        UpdateTitle();
        RefreshGameTabs();
        if (ControlsLoaded && CB_Game.SelectedValue is int selectedVal && (ProgramMode)selectedVal == mode)
            RefreshProfileOptions(mode, profile);
        return true;
    }

    private void AddBotControl(IPokeBotRunner runner, PokeBotState cfg)
    {
        var row = new BotController { Width = FLP_Bots.Width, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        row.Initialize(runner, cfg, r => Config.SyncHubConfig(r.Config, r.ProfileName));
        FLP_Bots.Controls.Add(row);
        FLP_Bots.SetFlowBreak(row, true);
        row.AddClickHandler(() =>
        {
            var details = cfg.Connection;
            TB_IP.Text = details.IP;
            NUD_Port.Text = details.Port.ToString();
            CB_Protocol.SelectedIndex = (int)details.Protocol;
            CB_Game.SelectedValue = (int)GetBotMode(cfg);
            CB_Profile.Text = Config.GetBotProfile(cfg);
            CB_Routine.SelectedValue = (int)cfg.InitialRoutine;
        });

        row.Remove += (s, e) =>
        {
            UnregisterBotLogIdentity(runner.GetBot(row.State)?.Bot as PokeRoutineExecutorBase);
            Bots.Remove(row.State);
            runner.Remove(row.State, !runner.Config.SkipConsoleBotCreation);
            FLP_Bots.Controls.Remove(row);
            UpdateTitle();
            RefreshGameTabs();
        };
    }

    private PokeBotState CreateNewBotConfig()
    {
        var ip = TB_IP.Text;
        var port = int.TryParse(NUD_Port.Text, out var p) ? p : 6000;
        var cfg = BotConfigUtil.GetConfig<SwitchConnectionConfig>(ip, port);
        cfg.Protocol = (SwitchProtocol)WinFormsUtil.GetIndex(CB_Protocol);

        var mode = (ProgramMode)WinFormsUtil.GetIndex(CB_Game);
        var profile = string.IsNullOrWhiteSpace(CB_Profile.Text) ? mode.ToString() : CB_Profile.Text.Trim();
        var pk = new PokeBotState
        {
            Connection = cfg,
            Mode = mode,
            Profile = profile,
        };
        var type = (PokeRoutineType)WinFormsUtil.GetIndex(CB_Routine);
        pk.Initialize(type);
        return pk;
    }

    private void FLP_Bots_Resize(object sender, EventArgs e)
    {
        foreach (var c in FLP_Bots.Controls.OfType<BotController>())
            c.Width = FLP_Bots.Width;
    }

    private void CB_Protocol_SelectedIndexChanged(object sender, EventArgs e)
    {
        var isWifi = CB_Protocol.SelectedIndex == 0;
        TB_IP.Visible = isWifi;
        NUD_Port.ReadOnly = isWifi;
        NUD_Port.Visible = !isWifi;

        if (isWifi)
            NUD_Port.Text = "6000";
    }

    private async Task CheckForUpdateOnStartup()
    {
        try
        {
            await CheckForUpdate().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // Offline, GitHub rate-limited, etc. Don't bother the user at launch.
            LogUtil.LogInfo($"Startup update check failed: {ex.Message}", "Update Check");
        }
    }

    #region Discord-triggered (unattended) update

    private void RegisterUpdateBridge()
    {
        UpdateBridge.CheckAsync = async () =>
        {
            var u = await UpdateManager.CheckAsync().ConfigureAwait(false);
            return new UpdateBridge.UpdateInfo(u.IsUpToDate, u.LatestVersion?.ToString(), u.AssetDownloadUrl is not null);
        };

        UpdateBridge.ApplyAsync = notice => (Task<string>)Invoke(new Func<Task<string>>(() => ApplyRemoteUpdateAsync(notice)));
    }

    /// <summary>
    /// Returns only on failure (with the reason); on success ApplyUpdateAsync exits the process.
    /// </summary>
    private async Task<string> ApplyRemoteUpdateAsync(UpdateBridge.PendingUpdateNotice notice)
    {
        var wasRunning = IsAnyRunning;
        var failure = "unknown error";
        try
        {
            var update = await UpdateManager.CheckAsync().ConfigureAwait(true);
            if (update.IsUpToDate)
                return "Already on the latest version.";
            if (update.AssetDownloadUrl is null)
                return "No downloadable asset found for the latest release; update manually.";

            notice.TargetVersion = update.LatestVersion?.ToString();
            notice.BotsWereRunning = wasRunning;
            UpdateBridge.SavePending(notice);

            SaveCurrentConfig();

            if (wasRunning)
            {
                foreach (var runner in Runners.Values)
                {
                    if (runner.IsRunning)
                        runner.StopAll();
                }
                var sw = Stopwatch.StartNew();
                while (IsAnyRunning && sw.Elapsed < TimeSpan.FromSeconds(15))
                    await Task.Delay(100).ConfigureAwait(true);
            }

            await UpdateManager.ApplyUpdateAsync(update.AssetDownloadUrl, new Progress<int?>()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            failure = ex.Message;
            LogUtil.LogInfo($"Remote auto-update failed: {ex.Message}", "Update");
        }

        UpdateBridge.ClearPending();
        if (wasRunning)
            SendAll(BotControlCommand.Start);

        return failure;
    }

    #endregion

    public async Task CheckForUpdate()
    {
        var update = await UpdateManager.CheckAsync().ConfigureAwait(true);
        if (!update.IsUpToDate)
        {
            var canAutoUpdate = update.AssetDownloadUrl is not null;
            var prompt = canAutoUpdate
                ? $"A newer version of ZenBot is available (v{update.LatestVersion}). Update and restart now?"
                : $"A newer version of ZenBot is available (v{update.LatestVersion}), but no downloadable asset was found. Open the release page?";

            var result = MessageBox.Show(this,
                prompt,
                "Update Available!",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (result == DialogResult.Yes)
            {
                if (canAutoUpdate)
                {
                    using var progressForm = new UpdateProgressForm();
                    Enabled = false;
                    progressForm.Show(this);

                    var progress = new Progress<int?>(percent =>
                    {
                        switch (percent)
                        {
                            case 101:
                                progressForm.ReportProgress(100, "Applying update...");
                                break;
                            case int p:
                                progressForm.ReportProgress(p, $"Downloading update... {p}%");
                                break;
                            default:
                                progressForm.ReportProgress(null, "Downloading update...");
                                break;
                        }
                    });

                    try
                    {
                        await UpdateManager.ApplyUpdateAsync(update.AssetDownloadUrl!, progress).ConfigureAwait(true);
                    }

                    catch (Exception ex)
                    {
                        LogUtil.LogInfo($"Auto-update failed: {ex.Message}", "Update Check");
                        WinFormsUtil.Alert("Automatic update failed. Please update manually from the releases page.");
                    }
                    finally
                    {
                        progressForm.Close();
                        Enabled = true;
                    }
                }
                else
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = update.ReleaseUrl,
                        UseShellExecute = true
                    });
                    Application.Exit();
                    return;
                }
            }
        }
    }
}
