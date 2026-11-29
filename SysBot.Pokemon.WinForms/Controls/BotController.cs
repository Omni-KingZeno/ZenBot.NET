using System.ComponentModel;
using SysBot.Base;

namespace SysBot.Pokemon.WinForms;

public partial class BotController : UserControl
{
    public PokeBotState State { get; private set; } = new();
    public IPokeBotRunner? Runner { get; private set; }
    private Action<IPokeBotRunner>? BeforeInitializeStart;
    public EventHandler? ChangeProfile;
    public EventHandler? Remove;

    public BotController()
    {
        InitializeComponent();
        var opt = Enum.GetValues<BotControlCommand>();

        for (int i = 1; i < opt.Length; i++)
        {
            var cmd = opt[i];
            var item = new ToolStripMenuItem(cmd.ToString());
            item.Click += (_, __) => SendCommand(cmd);

            RCMenu.Items.Add(item);
        }

        var changeProfile = new ToolStripMenuItem("Change Profile...");
        changeProfile.Click += (_, __) => ChangeProfile?.Invoke(this, EventArgs.Empty);
        RCMenu.Items.Add(changeProfile);

        var remove = new ToolStripMenuItem("Remove");
        remove.Click += (_, __) => TryRemove();
        RCMenu.Items.Add(remove);
        RCMenu.Opening += RcMenuOnOpening;

        var controls = Controls;
        foreach (var c in controls.OfType<Control>())
        {
            c.MouseEnter += BotController_MouseEnter;
            c.MouseLeave += BotController_MouseLeave;
        }
    }

    private void RcMenuOnOpening(object? sender, CancelEventArgs? e)
    {
        var bot = Runner?.GetBot(State);
        if (bot is null)
            return;

        foreach (var tsi in RCMenu.Items.OfType<ToolStripMenuItem>())
        {
            var text = tsi.Text;
            tsi.Enabled = Enum.TryParse(text, out BotControlCommand cmd)
                ? cmd.IsUsable(bot.IsRunning, bot.IsPaused)
                : !bot.IsRunning;
        }
    }

    public void Initialize(IPokeBotRunner runner, PokeBotState cfg, Action<IPokeBotRunner>? beforeInitializeStart = null)
    {
        Runner = runner;
        State = cfg;
        BeforeInitializeStart = beforeInitializeStart;
        ReloadStatus();
        L_Description.Text = string.Empty;
    }

    public void ReloadStatus()
    {
        var bot = GetBot().Bot;
        var profile = !string.IsNullOrWhiteSpace(State.Profile)
            ? State.Profile
            : State.Mode?.ToString() ?? Runner?.ProfileName;
        var prefix = !string.IsNullOrWhiteSpace(profile) ? $"[{profile}] " : string.Empty;
        L_Left.Text = $"{bot.Connection.Name}{Environment.NewLine}{prefix}{State.InitialRoutine}";
        var minDescLeft = Math.Max(150, L_Left.Right + 8);
        if (L_Description.Left != minDescLeft)
            L_Description.Left = minDescLeft;
    }

    private DateTime LastUpdateStatus = DateTime.Now;

    public void ReloadStatus(BotSource<PokeBotState> b)
    {
        ReloadStatus();
        var bot = b.Bot;
        L_Description.Text = $"[{bot.LastTime:hh:mm:ss}] {bot.Connection.Label}: {bot.LastLogged}";

        var lastTime = bot.LastTime;
        if (!b.IsRunning)
        {
            PB_Lamp.BackColor = Color.Transparent;
            return;
        }
        if (!b.Bot.Connection.Connected)
        {
            PB_Lamp.BackColor = Color.Aqua;
            return;
        }

        var cfg = bot.Config;
        if (cfg is { CurrentRoutineType: PokeRoutineType.Idle, NextRoutineType: PokeRoutineType.Idle })
        {
            PB_Lamp.BackColor = Color.Yellow;
            return;
        }
        if (LastUpdateStatus == lastTime)
            return;

        // Color decay from Green based on time
        const int threshold = 100;
        Color good = Color.Green;
        Color bad = Color.Red;

        var delta = DateTime.Now - lastTime;
        var seconds = delta.Seconds;

        LastUpdateStatus = lastTime;
        if (seconds > 2 * threshold)
            return; // already changed by now

        if (seconds > threshold)
        {
            if (PB_Lamp.BackColor == bad)
                return; // should we notify on change instead?
            PB_Lamp.BackColor = bad;
        }
        else
        {
            // blend from green->red, favoring green until near saturation
            var factor = seconds / (double)threshold;
            var blend = Blend(bad, good, factor * factor);
            PB_Lamp.BackColor = blend;
        }
    }

    private static Color Blend(Color color, Color backColor, double amount)
    {
        byte r = (byte)((color.R * amount) + (backColor.R * (1 - amount)));
        byte g = (byte)((color.G * amount) + (backColor.G * (1 - amount)));
        byte b = (byte)((color.B * amount) + (backColor.B * (1 - amount)));
        return Color.FromArgb(r, g, b);
    }

    public void TryRemove()
    {
        var bot = GetBot();
        if (!Runner!.Config.SkipConsoleBotCreation)
            bot.Stop();
        Remove?.Invoke(this, EventArgs.Empty);
    }

    public void SendCommand(BotControlCommand cmd, bool echo = true)
    {
        if (Runner?.Config.SkipConsoleBotCreation != false)
        {
            LogUtil.LogError("No bots were created because SkipConsoleBotCreation is on!", "Hub");
            return;
        }
        var bot = GetBot();
        switch (cmd)
        {
            case BotControlCommand.Idle: bot.Pause(); break;
            case BotControlCommand.Start:
                BeforeInitializeStart?.Invoke(Runner);
                Runner.InitializeStart();
                bot.Start(); break;
            case BotControlCommand.Stop: bot.Stop(); break;
            case BotControlCommand.RebootAndStop: bot.RebootAndStop(); break;
            case BotControlCommand.Resume: bot.Resume(); break;
            case BotControlCommand.Restart:
                {
                    var prompt = WinFormsUtil.Prompt(MessageBoxButtons.YesNo, "Are you sure you want to restart the connection?");
                    if (prompt != DialogResult.Yes)
                        return;

                    BeforeInitializeStart?.Invoke(Runner);
                    Runner.InitializeStart();
                    bot.Restart();
                    break;
                }
            default:
                WinFormsUtil.Alert($"{cmd} is not a command that can be sent to the Bot.");
                return;
        }
        if (echo)
            EchoUtil.Echo($"{bot.Bot.Connection.Name} ({bot.Bot.Config.InitialRoutine}) has been issued a command to {cmd}.");
    }

    private BotSource<PokeBotState> GetBot()
    {
        if (Runner == null)
            throw new ArgumentNullException(nameof(Runner));

        var bot = Runner.GetBot(State);
        if (bot == null)
            throw new ArgumentNullException(nameof(bot));
        return bot;
    }

    private void BotController_MouseEnter(object? sender, EventArgs e) => BackColor = Application.IsDarkModeEnabled ? Color.MidnightBlue : Color.LightSkyBlue;
    private void BotController_MouseLeave(object? sender, EventArgs e) => BackColor = Color.Transparent;

    public void ReadState()
    {
        var bot = GetBot();

        if (InvokeRequired)
        {
            BeginInvoke((MethodInvoker)(() => ReloadStatus(bot)));
        }
        else
        {
            ReloadStatus(bot);
        }
    }

    public void AddClickHandler(Action action)
    {
        Click += (_, _) => action();
        foreach (Control control in Controls)
            control.Click += (_, _) => action();
    }
}

public enum BotControlCommand
{
    None,
    Start,
    Stop,
    Idle,
    Resume,
    Restart,
    RebootAndStop,
}

public static class BotControlCommandExtensions
{
    public static bool IsUsable(this BotControlCommand cmd, bool running, bool paused)
    {
        return cmd switch
        {
            BotControlCommand.Start => !running,
            BotControlCommand.Stop => running,
            BotControlCommand.Idle => running && !paused,
            BotControlCommand.Resume => paused,
            BotControlCommand.Restart => true,
            _ => false,
        };
    }
}
