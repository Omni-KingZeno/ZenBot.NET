using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using PKHeX.Core;
using SysBot.Base;
using SysBot.Pokemon.Discord;

namespace SysBot.Pokemon.WinForms;

public sealed partial class Main : Form
{
    private sealed record ProfileOption(string Display, string Profile, GameMode Mode, bool IsNewAction = false)
    {
        public override string ToString() => Display;
    }

    private readonly List<PokeBotState> Bots = [];
    private readonly Dictionary<string, IPokeBotRunner> Runners = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> BotProfileLookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<PokeRoutineExecutorBase, string> ActiveBotProfiles = new();
    private readonly HashSet<string> CreatedProfiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly ProgramConfig Config = Program.Config;
    private readonly SharedHubView SharedHub;
    private readonly string BaseTitle;
    private TextBoxForwarder? LogForwarder;
    private bool ControlsLoaded;
    private bool UpdatingProfileSelector;
    private string LastSelectedProfile = string.Empty;
    private readonly ContextMenuStrip HubTabMenu = new();
    private readonly ContextMenuStrip HubGridMenu = new();
    private string? ContextMenuProfile;
    private bool IsAnyRunning => Runners.Values.Any(r => r.IsRunning);

    public Main()
    {
        InitializeComponent();
        BaseTitle = Text;
        SharedHub = new SharedHubView(Config.Hub);
        LogUtil.ProfileTagResolver = ResolveProfileTag;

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


    private GameMode GetBotMode(PokeBotState cfg) => cfg.Mode ?? Config.Hub.Mode;

    private string? ResolveProfileTag(string identity)
    {
        if (string.IsNullOrWhiteSpace(identity))
            return LogUtil.CurrentProfile;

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
            if (Enum.TryParse<GameMode>(bracketed, ignoreCase: true, out var parsedMode))
                return parsedMode.ToString();
        }

        if (!string.IsNullOrWhiteSpace(LogUtil.CurrentProfile))
            return LogUtil.CurrentProfile;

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

    private IPokeBotRunner GetOrCreateRunner(string profile, GameMode mode)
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
        var profiles = new Dictionary<string, GameMode>(StringComparer.OrdinalIgnoreCase);
        foreach (var bot in Bots)
        {
            var p = Config.GetBotProfile(bot);
            profiles.TryAdd(p, GetBotMode(bot));
        }

        if (Bots.Count == 0 || Config.Hub.SkipConsoleBotCreation)
        {
            foreach (var (profile, gameHub) in Config.GameHubs)
            {
                if (!string.IsNullOrWhiteSpace(gameHub.Token))
                    profiles.TryAdd(profile, Config.GetProfileMode(profile));
            }
        }

        if (profiles.Count == 0)
            profiles[Config.Hub.Mode.ToString()] = Config.Hub.Mode;

        return profiles
            .OrderBy(z => z.Value)
            .ThenBy(z => z.Key, StringComparer.OrdinalIgnoreCase)
            .Select(z => GetOrCreateRunner(z.Key, z.Value));
    }

    private bool TryGetDuplicateActiveTokenWarning(out string warning)
    {
        var duplicates = GetActiveRunners()
            .Select(r => (r.ProfileName, Token: Config.GetProfileSettings(r.ProfileName, r.Mode).Token.Trim()))
            .Where(x => !string.IsNullOrEmpty(x.Token))
            .GroupBy(x => x.Token, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => string.Join(", ", g.Select(x => x.ProfileName)))
            .ToList();

        if (duplicates.Count > 0)
        {
            warning = $"The following active profiles share the same Discord bot token: {string.Join(" | ", duplicates)}. Give each active profile its own token (or remove unused bots) before starting.";
            return true;
        }

        warning = string.Empty;
        return false;
    }

    private static bool SupportsRoutine(GameMode mode, PokeRoutineType routine) => mode switch
    {
        GameMode.LGPE => new BotFactory7LGPE().SupportsRoutine(routine),
        GameMode.SWSH => new BotFactory8SWSH().SupportsRoutine(routine),
        GameMode.BDSP => new BotFactory8BS().SupportsRoutine(routine),
        GameMode.LA   => new BotFactory8LA().SupportsRoutine(routine),
        GameMode.SV   => new BotFactory9SV().SupportsRoutine(routine),
        GameMode.LZA  => new BotFactory9LZA().SupportsRoutine(routine),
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
        GameMode.LGPE => new PokeBotRunnerImpl<PB7>(hub, new BotFactory7LGPE()),
        GameMode.SWSH => new PokeBotRunnerImpl<PK8>(hub, new BotFactory8SWSH()),
        GameMode.BDSP => new PokeBotRunnerImpl<PB8>(hub, new BotFactory8BS()),
        GameMode.LA   => new PokeBotRunnerImpl<PA8>(hub, new BotFactory8LA()),
        GameMode.SV   => new PokeBotRunnerImpl<PK9>(hub, new BotFactory9SV()),
        GameMode.LZA  => new PokeBotRunnerImpl<PA9>(hub, new BotFactory9LZA()),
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
        LogForwarder = new TextBoxForwarder(RTB_Logs, ResolveProfileTag);
        LogUtil.AddForwarder(LogForwarder);

        ControlsLoaded = true;
        InitializeHubTabContextMenu();
        InitializeHubGridContextMenu();
        PG_Hub.PropertyValueChanged += (_, _) =>
        {
            Config.Hub.Legality.SyncAllowedOTNicknames();
            foreach (var runner in Runners.Values)
                Config.SyncHubConfig(runner.Config, runner.ProfileName);
        };
        LastSelectedProfile = Config.Hub.Mode.ToString();
        PopulateProfileSelector(LastSelectedProfile);
        RefreshProfileTabs();
        RefreshRoutineOptions(Config.Hub.Mode);

        var protocols = Enum.GetValues<SwitchProtocol>();
        var listP = protocols.Select(z => new ComboItem(z.ToString(), (int)z)).ToArray();
        CB_Protocol.DisplayMember = nameof(ComboItem.Text);
        CB_Protocol.ValueMember = nameof(ComboItem.Value);
        CB_Protocol.DataSource = listP;
        CB_Protocol.SelectedIndex = (int)SwitchProtocol.WiFi; // default option
    }

    private IEnumerable<string> GetAllKnownProfiles()
    {
        var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in Enum.GetValues<GameMode>())
            all.Add(m.ToString());
        foreach (var b in Bots)
            all.Add(Config.GetBotProfile(b));
        foreach (var k in Runners.Keys)
            all.Add(k);
        foreach (var k in Config.GameHubs.Keys)
            all.Add(k);
        foreach (var k in CreatedProfiles)
            all.Add(k);
        return all;
    }

    private string[] GetProfilesForMode(GameMode mode)
    {
        var defaultName = mode.ToString();
        var profiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { defaultName };
        foreach (var name in GetAllKnownProfiles())
        {
            if (ResolveKnownProfileMode(name) == mode)
                profiles.Add(name);
        }

        return
        [
            .. profiles
                .OrderByDescending(p => p.Equals(defaultName, StringComparison.OrdinalIgnoreCase))
                .ThenBy(p => p, StringComparer.OrdinalIgnoreCase),
        ];
    }

    private GameMode? ResolveKnownProfileMode(string profile)
    {
        if (Runners.TryGetValue(profile, out var runner))
            return runner.Mode;
        if (Config.GameHubs.Keys.Any(k => k.Equals(profile, StringComparison.OrdinalIgnoreCase)))
            return Config.GetProfileMode(profile);
        if (Enum.TryParse<GameMode>(profile, ignoreCase: true, out var parsed))
            return parsed;
        return null;
    }

    private void PopulateProfileSelector(string? selectProfile = null)
    {
        var target = !string.IsNullOrWhiteSpace(selectProfile) ? selectProfile : LastSelectedProfile;
        if (string.IsNullOrWhiteSpace(target))
            target = Config.Hub.Mode.ToString();

        var standardNames = new HashSet<string>(Enum.GetNames<GameMode>(), StringComparer.OrdinalIgnoreCase);
        var items = new List<ProfileOption>();
        foreach (var m in Enum.GetValues<GameMode>())
            items.Add(new ProfileOption(m.ToString(), m.ToString(), m));

        var custom = GetAllKnownProfiles()
            .Where(name => !standardNames.Contains(name))
            .Select(name => (Name: name, Mode: ResolveKnownProfileMode(name) ?? Config.Hub.Mode))
            .OrderBy(z => z.Mode)
            .ThenBy(z => z.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var (name, mode) in custom)
            items.Add(new ProfileOption($"{name} ({mode})", name, mode));

        items.Add(new ProfileOption("+ New Profile...", string.Empty, Config.Hub.Mode, IsNewAction: true));

        UpdatingProfileSelector = true;
        try
        {
            CB_Game.Items.Clear();
            foreach (var item in items)
                CB_Game.Items.Add(item);

            var idx = items.FindIndex(z => !z.IsNewAction && z.Profile.Equals(target, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
                idx = items.FindIndex(z => !z.IsNewAction && z.Mode == Config.Hub.Mode);
            if (idx < 0)
                idx = 0;

            CB_Game.SelectedIndex = idx;
            if (items[idx] is { IsNewAction: false } chosen)
                LastSelectedProfile = chosen.Profile;
        }
        finally
        {
            UpdatingProfileSelector = false;
        }
    }

    private string[] GetDisplayedProfiles()
    {
        var profiles = new Dictionary<string, GameMode>(StringComparer.OrdinalIgnoreCase);
        foreach (var bot in Bots)
            profiles.TryAdd(Config.GetBotProfile(bot), GetBotMode(bot));
        foreach (var (profile, runner) in Runners)
        {
            if (runner.IsRunning || runner.RunOnce)
                profiles.TryAdd(profile, runner.Mode);
        }
        var includeTokenOnly = Bots.Count == 0 || Config.Hub.SkipConsoleBotCreation;
        foreach (var (profile, settings) in Config.GameHubs)
        {
            var isCustom = !Enum.TryParse<GameMode>(profile, ignoreCase: true, out GameMode _);
            if (isCustom || (includeTokenOnly && !string.IsNullOrWhiteSpace(settings.Token)))
                profiles.TryAdd(profile, Config.GetProfileMode(profile));
        }
        foreach (var profile in CreatedProfiles)
            profiles.TryAdd(profile, Config.GetProfileMode(profile));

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

    private void RefreshProfileTabs()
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

    private void RefreshRoutineOptions(GameMode mode)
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
        if (UpdatingProfileSelector || CB_Game.SelectedItem is not ProfileOption opt)
            return;

        if (opt.IsNewAction)
        {
            var defaultMode = ResolveKnownProfileMode(LastSelectedProfile) ?? Config.Hub.Mode;
            var created = ProfileDialog.ShowCreateProfile(this, defaultMode, GetAllKnownProfiles());
            if (created is { } newProfile)
            {
                _ = Config.GetProfileSettings(newProfile.Profile, newProfile.Mode);
                CreatedProfiles.Add(newProfile.Profile);
                PopulateProfileSelector(newProfile.Profile);
                RefreshRoutineOptions(newProfile.Mode);
                RefreshProfileTabs();
            }
            else
            {
                PopulateProfileSelector(LastSelectedProfile);
            }
            return;
        }

        LastSelectedProfile = opt.Profile;
        RefreshRoutineOptions(opt.Mode);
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
        PG_Hub.SelectedObject = new ProfileHubView(Config.GetProfileSettings(profile, mode), mode);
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

    private void InitializeHubTabContextMenu()
    {
        var renameItem = new ToolStripMenuItem("Rename Profile...");
        renameItem.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(ContextMenuProfile))
                TryRenameProfile(ContextMenuProfile);
        };
        HubTabMenu.Items.Add(renameItem);

        var removeItem = new ToolStripMenuItem("Remove Profile");
        removeItem.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(ContextMenuProfile))
                TryRemoveProfile(ContextMenuProfile);
        };
        HubTabMenu.Items.Add(removeItem);

        TC_Hub.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Right)
                return;

            var idx = TC_Hub.HitTestTab(e.Location);
            if (idx <= 0 || TC_Hub.TabPages[idx].Tag is not string profile)
                return;

            // Built-in GameMode profiles cannot be renamed/deleted; only custom profiles can.
            if (Enum.TryParse<GameMode>(profile, ignoreCase: true, out GameMode _))
                return;

            ContextMenuProfile = profile;
            var hasRunner = Runners.TryGetValue(profile, out var runner);
            var isRunning = hasRunner && runner!.IsRunning;
            var servicesStarted = hasRunner && runner!.RunOnce;
            var canEdit = !isRunning && !servicesStarted;
            var blockedReason = isRunning ? "Stop bots first" : "Restart app to edit";

            renameItem.Enabled = canEdit;
            renameItem.Text = canEdit ? $"Rename '{profile}'..." : $"Rename '{profile}' ({blockedReason})";
            removeItem.Enabled = canEdit;
            removeItem.Text = canEdit ? $"Remove '{profile}'" : $"Remove '{profile}' ({blockedReason})";
            HubTabMenu.Show(TC_Hub, e.Location);
        };
    }

    private void TryRenameProfile(string oldProfile)
    {
        if (Enum.TryParse<GameMode>(oldProfile, ignoreCase: true, out GameMode _))
            return;

        if (Runners.TryGetValue(oldProfile, out var existingRunner) && (existingRunner.IsRunning || existingRunner.RunOnce))
        {
            var reason = existingRunner.IsRunning
                ? $"Stop all bots on profile '{oldProfile}' before renaming it."
                : $"Services for profile '{oldProfile}' have already started in this session. Restart the app before renaming it.";
            WinFormsUtil.Alert(reason);
            return;
        }

        var newProfile = ProfileDialog.ShowRenameProfile(this, oldProfile, GetAllKnownProfiles());
        if (string.IsNullOrWhiteSpace(newProfile) || newProfile.Equals(oldProfile, StringComparison.Ordinal))
            return;

        var oldConfigKey = Config.GameHubs.Keys.FirstOrDefault(k => k.Equals(oldProfile, StringComparison.OrdinalIgnoreCase));
        if (oldConfigKey is not null && Config.GameHubs.Remove(oldConfigKey, out var settings))
            Config.GameHubs[newProfile] = settings;

        if (Runners.Remove(oldProfile, out var runner))
        {
            runner.ProfileName = newProfile;
            Runners[newProfile] = runner;
        }

        if (CreatedProfiles.Remove(oldProfile))
            CreatedProfiles.Add(newProfile);

        foreach (var row in FLP_Bots.Controls.OfType<BotController>())
        {
            if (!Config.GetBotProfile(row.State).Equals(oldProfile, StringComparison.OrdinalIgnoreCase))
                continue;

            row.State.Profile = newProfile;
            if (row.Runner?.GetBot(row.State)?.Bot is PokeRoutineExecutorBase bot)
            {
                bot.LogProfileTag = newProfile;
                RegisterBotLogIdentity(bot, newProfile);
            }
            row.ReloadStatus();
        }

        LogForwarder?.RenameTag(oldProfile, newProfile);

        if (LastSelectedProfile.Equals(oldProfile, StringComparison.OrdinalIgnoreCase))
            LastSelectedProfile = newProfile;

        PopulateProfileSelector(LastSelectedProfile);
        UpdateTitle();
        RefreshProfileTabs();

        // Keep the renamed tab selected in TC_Hub if user had it open.
        for (int i = 1; i < TC_Hub.TabPages.Count; i++)
        {
            if (TC_Hub.TabPages[i].Tag is string tag && tag.Equals(newProfile, StringComparison.OrdinalIgnoreCase))
            {
                TC_Hub.SelectedIndex = i;
                break;
            }
        }
    }

    private void TryRemoveProfile(string profile)
    {
        if (Enum.TryParse<GameMode>(profile, ignoreCase: true, out GameMode _))
            return;

        if (Runners.TryGetValue(profile, out var existingRunner) && (existingRunner.IsRunning || existingRunner.RunOnce))
        {
            var reason = existingRunner.IsRunning
                ? $"Stop all bots on profile '{profile}' before removing it."
                : $"Services for profile '{profile}' have already started in this session. Restart the app before removing it.";
            WinFormsUtil.Alert(reason);
            return;
        }

        var mode = Config.GetProfileMode(profile);
        var defaultProfile = mode.ToString();
        var affectedRows = FLP_Bots.Controls
            .OfType<BotController>()
            .Where(c => Config.GetBotProfile(c.State).Equals(profile, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var promptText = affectedRows.Count > 0
            ? $"Remove profile '{profile}' and its settings? {affectedRows.Count} bot(s) will be reassigned to '{defaultProfile}'."
            : $"Remove profile '{profile}' and its settings?";

        if (WinFormsUtil.Prompt(MessageBoxButtons.YesNo, promptText) != DialogResult.Yes)
            return;

        // Reassign any bots on this profile back to the default profile for that GameMode.
        foreach (var row in affectedRows)
        {
            var cfg = row.State;
            var oldRunner = row.Runner;
            var targetRunner = GetOrCreateRunner(defaultProfile, mode);
            var newBot = targetRunner.CreateBotFromConfig(cfg);

            if (oldRunner is not null)
            {
                UnregisterBotLogIdentity(oldRunner.GetBot(cfg)?.Bot as PokeRoutineExecutorBase);
                oldRunner.Remove(cfg, callStop: false);
            }

            cfg.Profile = defaultProfile;
            targetRunner.Add(newBot);
            RegisterBotLogIdentity(newBot, defaultProfile);
            row.Initialize(targetRunner, cfg, r => Config.SyncHubConfig(r.Config, r.ProfileName));
        }

        Runners.Remove(profile);
        CreatedProfiles.Remove(profile);

        var configKey = Config.GameHubs.Keys.FirstOrDefault(k => k.Equals(profile, StringComparison.OrdinalIgnoreCase));
        if (configKey is not null)
            Config.GameHubs.Remove(configKey);

        if (LastSelectedProfile.Equals(profile, StringComparison.OrdinalIgnoreCase))
            LastSelectedProfile = defaultProfile;

        PopulateProfileSelector(LastSelectedProfile);
        UpdateTitle();
        RefreshProfileTabs();
    }

    private void InitializeHubGridContextMenu()
    {
        PG_Hub.ContextMenuStrip = HubGridMenu;
        HubGridMenu.Opening += (_, e) =>
        {
            HubGridMenu.Items.Clear();

            if (TC_Hub.SelectedTab?.Tag is not string sourceProfile
                || PG_Hub.SelectedObject is not ProfileHubView profileView
                || PG_Hub.SelectedGridItem is not { } item)
            {
                e.Cancel = true;
                return;
            }

            var sourceSettings = profileView.Settings;

            if (!TryResolveCopySelection(item, out var label, out var paths, out var skippedProtected))
            {
                e.Cancel = true;
                return;
            }

            var targets = GetDisplayedProfiles()
                .Where(p => !p.Equals(sourceProfile, StringComparison.OrdinalIgnoreCase))
                .Where(p =>
                {
                    var targetMode = Config.GetProfileMode(p);
                    return paths.Any(path => ProfileHubVisibility.IsPathVisible(path, targetMode));
                })
                .ToArray();

            var menuText = item.GridItemType == GridItemType.Category
                ? (skippedProtected ? $"Copy '{label}' settings (excludes Token/Mode) to" : $"Copy '{label}' settings to")
                : $"Copy '{label}' to";

            if (targets.Length == 0)
            {
                var emptyItem = new ToolStripMenuItem($"{menuText} (No compatible profiles)") { Enabled = false };
                HubGridMenu.Items.Add(emptyItem);
                return;
            }

            var copyMenu = new ToolStripMenuItem(menuText);
            foreach (var targetProfile in targets)
            {
                var target = targetProfile;
                var targetItem = new ToolStripMenuItem(target);
                targetItem.Click += (_, _) => CopyHubSettingsToProfiles(sourceProfile, sourceSettings, label, paths, [target]);
                copyMenu.DropDownItems.Add(targetItem);
            }

            if (targets.Length > 1)
            {
                copyMenu.DropDownItems.Add(new ToolStripSeparator());
                var allItem = new ToolStripMenuItem($"All Other Profiles ({targets.Length})");
                allItem.Click += (_, _) => CopyHubSettingsToProfiles(sourceProfile, sourceSettings, label, paths, targets);
                copyMenu.DropDownItems.Add(allItem);
            }

            HubGridMenu.Items.Add(copyMenu);
        };
    }

    private static bool TryResolveCopySelection(
        GridItem item,
        out string label,
        out List<string[]> paths,
        out bool skippedProtected)
    {
        paths = [];
        skippedProtected = false;
        label = item.Label ?? string.Empty;

        if (item.GridItemType == GridItemType.Category)
        {
            foreach (GridItem child in item.GridItems)
            {
                if (child.GridItemType != GridItemType.Property)
                    continue;
                if (!TryBuildPropertyPath(child, out var path))
                    continue;

                if (ProfileSettingsCopier.IsCopyablePropertyPath(path))
                    paths.Add(path);
                else
                    skippedProtected = true;
            }
            return paths.Count > 0;
        }

        if (item.GridItemType == GridItemType.Property && TryBuildPropertyPath(item, out var singlePath))
        {
            if (!ProfileSettingsCopier.IsCopyablePropertyPath(singlePath))
                return false;

            label = singlePath[^1];
            paths.Add(singlePath);
            return true;
        }

        return false;
    }

    private static bool TryBuildPropertyPath(GridItem item, out string[] path)
    {
        var segments = new List<string>();
        for (var cur = item; cur is not null && cur.GridItemType != GridItemType.Root; cur = cur.Parent)
        {
            if (cur.GridItemType != GridItemType.Property)
                continue;

            var name = cur.PropertyDescriptor?.Name;
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith('['))
                continue;

            segments.Add(name);
        }

        segments.Reverse();
        path = [.. segments];
        return path.Length > 0;
    }

    private void CopyHubSettingsToProfiles(
        string sourceProfile,
        ProfileHubSettings sourceSettings,
        string label,
        IReadOnlyList<string[]> paths,
        IReadOnlyList<string> targetProfiles)
    {
        var updatedTargets = new List<string>();
        foreach (var targetProfile in targetProfiles)
        {
            var targetMode = Config.GetProfileMode(targetProfile);
            var compatiblePaths = paths.Where(p => ProfileHubVisibility.IsPathVisible(p, targetMode)).ToList();
            if (compatiblePaths.Count == 0)
                continue;

            var targetSettings = Config.GetProfileSettings(targetProfile, targetMode);
            if (ProfileSettingsCopier.CopyPropertyPaths(sourceSettings, targetSettings, compatiblePaths) == 0)
                continue;

            if (Runners.TryGetValue(targetProfile, out var targetRunner))
                Config.SyncHubConfig(targetRunner.Config, targetProfile);

            updatedTargets.Add(targetProfile);
        }

        if (updatedTargets.Count == 0)
        {
            WinFormsUtil.Alert($"No settings were copied for '{label}'.");
            return;
        }

        var summary = updatedTargets.Count == 1
            ? $"Copied '{label}' from {sourceProfile} to {updatedTargets[0]}."
            : $"Copied '{label}' from {sourceProfile} to {updatedTargets.Count} profiles ({string.Join(", ", updatedTargets)}).";
        WinFormsUtil.Alert(summary);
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
        if (TryGetDuplicateActiveTokenWarning(out var dupWarning))
        {
            WinFormsUtil.Alert(dupWarning);
            return;
        }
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
        if (TryGetDuplicateActiveTokenWarning(out var dupWarning))
            LogUtil.LogError(dupWarning, "Form");

        LogUtil.LogInfo("Starting all bots...", "Form");
        foreach (var runner in GetActiveRunners())
        {
            Config.SyncHubConfig(runner.Config, runner.ProfileName);
            runner.InitializeStart();
        }
        RefreshProfileTabs();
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
        RefreshProfileTabs();
        if (ControlsLoaded)
            PopulateProfileSelector(LastSelectedProfile);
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
            var botProfile = Config.GetBotProfile(cfg);
            PopulateProfileSelector(botProfile);
            RefreshRoutineOptions(GetBotMode(cfg));
            CB_Routine.SelectedValue = (int)cfg.InitialRoutine;
        });

        row.ChangeProfile += (s, e) => ChangeBotProfile(row);

        row.Remove += (s, e) =>
        {
            var currentRunner = row.Runner ?? runner;
            UnregisterBotLogIdentity(currentRunner.GetBot(row.State)?.Bot as PokeRoutineExecutorBase);
            Bots.Remove(row.State);
            currentRunner.Remove(row.State, !currentRunner.Config.SkipConsoleBotCreation);
            FLP_Bots.Controls.Remove(row);
            UpdateTitle();
            RefreshProfileTabs();
        };
    }

    private void ChangeBotProfile(BotController row)
    {
        var cfg = row.State;
        var currentRunner = row.Runner;
        if (currentRunner is null)
            return;

        var mode = GetBotMode(cfg);
        var currentProfile = Config.GetBotProfile(cfg);
        var chosen = ProfileDialog.ShowChangeProfile(this, mode, currentProfile, GetProfilesForMode(mode), ResolveKnownProfileMode);
        if (string.IsNullOrWhiteSpace(chosen) || chosen.Equals(currentProfile, StringComparison.OrdinalIgnoreCase))
            return;

        var newRunner = GetOrCreateRunner(chosen, mode);
        PokeRoutineExecutorBase newBot;
        try
        {
            newBot = newRunner.CreateBotFromConfig(cfg);
        }
        catch (Exception ex)
        {
            WinFormsUtil.Error(ex.Message);
            return;
        }

        UnregisterBotLogIdentity(currentRunner.GetBot(cfg)?.Bot as PokeRoutineExecutorBase);
        currentRunner.Remove(cfg, callStop: false);

        cfg.Profile = chosen;
        newRunner.Add(newBot);
        RegisterBotLogIdentity(newBot, chosen);
        row.Initialize(newRunner, cfg, r => Config.SyncHubConfig(r.Config, r.ProfileName));

        PopulateProfileSelector(LastSelectedProfile);
        UpdateTitle();
        RefreshProfileTabs();
    }

    private PokeBotState CreateNewBotConfig()
    {
        var ip = TB_IP.Text;
        var port = int.TryParse(NUD_Port.Text, out var p) ? p : 6000;
        var cfg = BotConfigUtil.GetConfig<SwitchConnectionConfig>(ip, port);
        cfg.Protocol = (SwitchProtocol)WinFormsUtil.GetIndex(CB_Protocol);

        var selected = CB_Game.SelectedItem as ProfileOption;
        var mode = selected is { IsNewAction: false } ? selected.Mode : Config.Hub.Mode;
        var profile = selected is { IsNewAction: false } ? selected.Profile : mode.ToString();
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
