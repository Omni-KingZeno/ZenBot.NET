using Discord;
using Discord.Commands;
using Fergun.Interactive;
using Fergun.Interactive.Pagination;

namespace SysBot.Pokemon.Discord;

public class HelpModule(CommandService Service, InteractiveService Interactive, SysCordContext cord, IServiceProvider services) : ModuleBase<SocketCommandContext>
{
    private const string PictoGuideUrl = "https://raw.githubusercontent.com/Omni-KingZeno/Pokemon-Sprites/refs/heads/main/Bot/PictoCodeChart.png";
    private const string OakThumbnailUrl = "https://static.wikia.nocookie.net/pokemonfireash/images/c/c2/Professor_Oak.png/revision/latest?cb=20220702133216";
    private const string PictoGuideTitle = "Choosing the Trade Code in Let's Go";
    private const string PictoGuideText =
        "Let's Go uses three pictures as the link code. Look up each picture's number on the chart below and type the three digits as your code.\n" +
        "- Example: `@BotMention trade 072 Snorlax` => Code would be **`Pikachu, Rattata, Bulbasaur`**\n" +
        "- With no code provided, a random one is chosen for you";
    private const int CommandsPerPage = 10;

    private bool IsLGPE => cord.HubConfig.Mode == GameMode.LGPE;

    private static readonly HashSet<string> TradeCommandNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "trade", "tradeuser",
    };

    private sealed record HelpCommandEntry(string ModuleName, CommandInfo Command, string AliasesText, string SummaryText);
    private sealed record HelpPageData(string Description, List<(string Name, string Value)> Fields, bool IncludePictoGuide);

    [Command("Legacyhelp")]
    [Summary("Lists available commands.")]
    public async Task HelpAsync()
    {
        var embeds = new List<EmbedBuilder>();
        var builder = new EmbedBuilder
        {
            Color = Color.Purple,
            Title = "These are the commands you can use:",
        };
        embeds.Add(builder);

        var mgr = cord.Manager;
        var app = await Context.Client.GetApplicationInfoAsync().ConfigureAwait(false);
        var owner = app.Team?.OwnerUserId ?? app.Owner.Id;
        var uid = Context.User.Id;

        HashSet<string> mentioned = [];
        foreach (var module in Service.Modules.OrderBy(module => module.Name))
        {
            string? description = null;
            foreach (var cmd in module.Commands)
            {
                var name = cmd.Name;
                if (mentioned.Contains(name))
                    continue;
                if (ShouldHideCommand(cmd))
                    continue;
                if (cmd.Attributes.Any(z => z is RequireOwnerAttribute) && owner != uid)
                    continue;
                if (cmd.Attributes.Any(z => z is RequireSudoAttribute) && !mgr.CanUseSudo(uid))
                    continue;

                mentioned.Add(name);
                var result = await cmd.CheckPreconditionsAsync(Context, services).ConfigureAwait(false);
                if (result.IsSuccess)
                    description += $"{cmd.Aliases[0]}\n";
            }
            if (string.IsNullOrWhiteSpace(description))
                continue;

            var moduleName = module.Name;
            var gen = moduleName.IndexOf('`');
            if (gen != -1)
                moduleName = moduleName[..gen];

            if (builder.Fields.Count >= 24)
            {
                builder = new EmbedBuilder
                {
                    Color = Color.Purple,
                    Title = "Commands (continued):",
                };
                embeds.Add(builder);
            }

            builder.AddField(x =>
            {
                x.Name = moduleName;
                x.Value = description;
                x.IsInline = false;
            });
        }

        bool isFirst = true;
        foreach (var embed in embeds)
        {
            var message = isFirst ? "Help has arrived!" : null;
            await ReplyAsync(message, false, embed.Build()).ConfigureAwait(false);
            isFirst = false;
        }
    }

    [Command("help")]
    [Summary("Lists information about a specific command.")]
    public async Task HelpAsync([Summary("The command you want help for")] string command)
    {
        var result = Service.Search(Context, command);

        if (!result.IsSuccess)
        {
            await ReplyAsync($"Sorry, I couldn't find a command like **{command}**.").ConfigureAwait(false);
            return;
        }

        var builder = new EmbedBuilder
        {
            Color = Color.Purple,
            Description = $"Here are some commands like **{command}**:",
        };

        bool includesTradeCmd = false;

        foreach (var match in result.Commands)
        {
            var cmd = match.Command;
            if (ShouldHideCommand(cmd))
                continue;

            if (cmd.Aliases.Any(a => TradeCommandNames.Contains(a)))
                includesTradeCmd = true;

            builder.AddField(x =>
            {
                x.Name = string.Join(", ", cmd.Aliases);
                x.Value = GetCommandSummary(cmd);
                x.IsInline = false;
            });
        }

        if (builder.Fields.Count == 0)
        {
            await ReplyAsync($"Sorry, I couldn't find a command like **{command}**.").ConfigureAwait(false);
            return;
        }

        if (IsLGPE && includesTradeCmd)
        {
            AddPictoGuide(builder);
        }

        await ReplyAsync("Help has arrived!", false, builder.Build()).ConfigureAwait(false);
    }

    [Command("ListCommands")]
    [Alias("help", "commands", "cmds")]
    [Summary("Lists available commands by modules in paged format.")]
    public async Task ListCommands()
    {
        var app = await Context.Client.GetApplicationInfoAsync().ConfigureAwait(false);
        var ownerId = app.Team?.OwnerUserId ?? app.Owner.Id;
        var uid = Context.User.Id;
        var modules = Service.Modules.OrderBy(module => !module.Name.StartsWith("TradeM")).ThenBy(module => module.Name).ToList();

        var allEntries = new List<HelpCommandEntry>();
        foreach (var module in modules)
        {
            var moduleName = module.Name.Replace("`1", string.Empty).Replace("Module", string.Empty);
            var commands = module.Commands.OrderBy(cmd => cmd.Name).ToList();
            HashSet<string> mentioned = [];

            foreach (var cmd in commands)
            {
                var name = cmd.Name;
                if (!mentioned.Add(name))
                    continue;
                if (ShouldHideCommand(cmd))
                    continue;
                if (cmd.Attributes.Any(z => z is RequireOwnerAttribute) && ownerId != uid)
                    continue;
                if (cmd.Attributes.Any(z => z is RequireSudoAttribute) && !cord.Manager.CanUseSudo(uid))
                    continue;
                if (module.Name.Contains("Sudo") && uid == app.Owner.Id)
                    continue;

                var result = await cmd.CheckPreconditionsAsync(Context, services).ConfigureAwait(false);
                if (!result.IsSuccess)
                    continue;

                allEntries.Add(new HelpCommandEntry(
                    moduleName,
                    cmd,
                    string.Join(", ", cmd.Aliases),
                    GetCommandSummary(cmd) + "\n"));
            }
        }

        if (allEntries.Count == 0)
        {
            await ReplyAsync("No commands available for you.").ConfigureAwait(false);
            return;
        }

        var defaultPages = BuildModulePages(allEntries);
        var currentPages = defaultPages;
        string activeQuery = string.Empty;
        SearchablePaginator? paginator = null;

        var builder = new ComponentPaginatorBuilder()
            .AddUser(Context.User)
            .WithPageCount(defaultPages.Count)
            .WithActionOnTimeout(ActionOnStop.DisableInput)
            .WithActionOnCancellation(ActionOnStop.DisableInput)
            .WithPageFactory(p => BuildHelpPage(p, paginator!.SearchButtonId, currentPages, activeQuery));

        paginator = new SearchablePaginator(
            builder,
            onSearch: query =>
            {
                activeQuery = query;
                currentPages = string.IsNullOrWhiteSpace(query)
                    ? defaultPages
                    : BuildSearchPages(allEntries, query);
                return currentPages.Count;
            },
            modalTitle: "Search Commands",
            inputLabel: "Command, Alias, Module, or Keyword",
            inputPlaceholder: "e.g. trade, peek, pool (leave blank to show all)");

        await Interactive.SendPaginatorAsync(paginator, Context.Channel, TimeSpan.FromSeconds(60), resetTimeoutOnInput: true).ConfigureAwait(false);
    }

    private List<HelpPageData> BuildModulePages(List<HelpCommandEntry> entries)
    {
        var pages = new List<HelpPageData>();
        foreach (var group in entries.GroupBy(e => e.ModuleName))
        {
            var chunks = group.Chunk(CommandsPerPage).ToList();
            for (int i = 0; i < chunks.Count; i++)
            {
                var description = i == 0
                    ? $"## Commands in the {group.Key} module:"
                    : $"## Commands in the {group.Key} module (Cont'd):";
                var fields = chunks[i].Select(e => (e.AliasesText, e.SummaryText)).ToList();
                var includePicto = IsLGPE && i == chunks.Count - 1 && group.Key.Equals("Trade", StringComparison.OrdinalIgnoreCase);
                pages.Add(new HelpPageData(description, fields, includePicto));
            }
        }
        return pages;
    }

    private List<HelpPageData> BuildSearchPages(List<HelpCommandEntry> entries, string query)
    {
        var matches = entries
            .Where(e => MatchesQuery(e, query))
            .ToList();

        if (matches.Count == 0)
            return [];

        var pages = new List<HelpPageData>();
        var chunks = matches.Chunk(CommandsPerPage).ToList();
        for (int i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            var suffix = chunks.Count > 1 ? $" (Page {i + 1}/{chunks.Count})" : string.Empty;
            var description = $"## Commands matching \"{query}\" ({matches.Count}){suffix}:";
            var fields = chunk.Select(e => ($"{e.AliasesText} ({e.ModuleName})", e.SummaryText)).ToList();
            var includePicto = IsLGPE && chunk.Any(e => e.Command.Aliases.Any(a => TradeCommandNames.Contains(a)));
            pages.Add(new HelpPageData(description, fields, includePicto));
        }
        return pages;
    }

    private static bool MatchesQuery(HelpCommandEntry entry, string query) =>
        entry.ModuleName.Contains(query, StringComparison.OrdinalIgnoreCase)
        || entry.Command.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
        || entry.Command.Aliases.Any(a => a.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (entry.Command.Summary?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

    private static IPage BuildHelpPage(
        IComponentPaginator paginator,
        string searchButtonId,
        List<HelpPageData> pages,
        string activeQuery)
    {
        var pageBuilder = new PageBuilder()
            .WithColor(Color.Purple)
            .WithThumbnailUrl(OakThumbnailUrl)
            .WithFooter($"Page {paginator.CurrentPageIndex + 1} of {paginator.PageCount}");

        if (pages.Count == 0)
        {
            pageBuilder.WithDescription($"No commands matched **\"{activeQuery}\"**.\nClick **Search** and submit an empty box to view all.");
        }
        else
        {
            var pageIndex = Math.Clamp(paginator.CurrentPageIndex, 0, pages.Count - 1);
            var data = pages[pageIndex];
            pageBuilder.WithDescription(data.Description);
            foreach (var (name, value) in data.Fields)
                pageBuilder.AddField(name, value, inline: false);

            if (data.IncludePictoGuide)
                AddPictoGuide(pageBuilder);
        }

        var components = SearchablePaginator.BuildNavigationComponents(paginator, searchButtonId);
        return pageBuilder.WithComponents(components).Build();
    }

    private static void AddPictoGuide(EmbedBuilder builder)
    {
        builder.AddField(x =>
        {
            x.Name = PictoGuideTitle;
            x.Value = PictoGuideText;
            x.IsInline = false;
        });
        builder.WithImageUrl(PictoGuideUrl);
    }

    private static void AddPictoGuide(PageBuilder builder)
    {
        builder.AddField(PictoGuideTitle, PictoGuideText, inline: false);
        builder.WithImageUrl(PictoGuideUrl);
    }

    private static string GetCommandSummary(CommandInfo cmd)
    {
        return $"-# **Summary:**\n-  -# {cmd.Summary}\n-# **Parameters:** {GetParameterSummary(cmd.Parameters)}";
    }

    private static string GetParameterSummary(IReadOnlyList<ParameterInfo> p)
    {
        if (p.Count == 0)
            return "None";
        return $"{p.Count}\n  - -# " + string.Join("\n  - -# ", p.Select(GetParameterSummary));
    }

    private static string GetParameterSummary(ParameterInfo z)
    {
        var result = z.Name;
        if (!string.IsNullOrWhiteSpace(z.Summary))
            result += $" ({z.Summary})";
        return result;
    }

    private bool ShouldHideCommand(CommandInfo cmd)
    {
        return IsLGPE && (cmd.Name.Equals("eggtrade", StringComparison.OrdinalIgnoreCase) ||
                          cmd.Aliases.Any(a => a.Equals("eggtrade", StringComparison.OrdinalIgnoreCase)));
    }

}
