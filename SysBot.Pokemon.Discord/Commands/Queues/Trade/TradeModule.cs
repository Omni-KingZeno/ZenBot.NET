using System.Text;
using Discord;
using Discord.Commands;
using Discord.WebSocket;
using PKHeX.Core;
using PKHeX.Core.AutoMod;
using SysBot.Base;

namespace SysBot.Pokemon.Discord;

[Summary("Queues new Link Code trades")]
public class TradeModule<T> : ModuleBase<SocketCommandContext> where T : PKM, new()
{
    private static TradeQueueInfo<T> Info => SysCord<T>.Runner.Hub.Queues.Info;

    [Command("tradeList")]
    [Alias("tl")]
    [Summary("Prints the users in the trade queues.")]
    [RequireSudo]
    public async Task GetTradeListAsync()
    {
        string msg = Info.GetTradeList(PokeRoutineType.LinkTrade);
        var embed = new EmbedBuilder();
        embed.AddField(x =>
        {
            x.Name = "Pending Trades";
            x.Value = msg;
            x.IsInline = false;
        });
        await ReplyAsync("These are the users who are currently waiting:", embed: embed.Build()).ConfigureAwait(false);
    }

    [Command("trade")]
    [Alias("t")]
    [Summary("Makes the bot trade you the provided Pokémon file.")]
    [RequireQueueRole(nameof(DiscordManager.RolesTrade))]
    public Task TradeAsyncAttach([Summary("Trade Code")] int code)
    {
        var sig = Context.User.GetFavor();
        return TradeAsyncAttach(code, sig, Context.User);
    }

    [Command("trade")]
    [Alias("t")]
    [Summary("Makes the bot trade you a Pokémon converted from the provided Showdown Set.")]
    [RequireQueueRole(nameof(DiscordManager.RolesTrade))]
    public async Task TradeAsync([Summary("Trade Code")] int code, [Summary("Showdown Set")][Remainder] string content)
    {
        await TradeAsyncShowdown(code, content, Context.User).ConfigureAwait(false);
    }

    [Command("trade")]
    [Alias("t")]
    [Summary("Makes the bot trade you a Pokémon converted from the provided Showdown Set.")]
    [RequireQueueRole(nameof(DiscordManager.RolesTrade))]
    public Task TradeAsync([Summary("Showdown Set")][Remainder] string content)
    {
        var code = Info.GetRandomTradeCode();
        return TradeAsync(code, content);
    }

    [Command("trade")]
    [Alias("t")]
    [Summary("Makes the bot trade you the attached file.")]
    [RequireQueueRole(nameof(DiscordManager.RolesTrade))]
    public Task TradeAsyncAttach()
    {
        var code = Info.GetRandomTradeCode();
        return TradeAsyncAttach(code);
    }

    [Command("banTrade")]
    [Alias("bt")]
    [Summary("Adds provided NNID to the banned IDs list")]
    [RequireSudo]
    public async Task BanTradeAsync([Summary("Online ID")] ulong nnid, [Summary("Reason")] string comment)
    {
        SysCord<T>.Runner.Hub.Config.TradeAbuse.BannedIDs.AddIfNew([GetReference(nnid, comment)]);
        await ReplyAsync("Done.").ConfigureAwait(false);
    }

    private RemoteControlAccess GetReference(ulong id, string comment) => new()
    {
        ID = id,
        Name = id.ToString(),
        Comment = $"Added by {Context.User.Username} on {DateTime.Now:yyyy.MM.dd-hh:mm:ss} ({comment})",
    };

    [Command("tradeUser")]
    [Alias("tu", "tradeOther")]
    [Summary("Makes the bot trade the mentioned user the attached file.")]
    [RequireSudo]
    public async Task TradeAsyncAttachUser([Summary("Trade Code")] int code, [Summary("Target User")][Remainder] string? target = null)
    {
        var user = await ResolveTargetUserAsync(target).ConfigureAwait(false);
        if (user is null)
            return;

        var sig = user.GetFavor();
        await TradeAsyncAttach(code, sig, user).ConfigureAwait(false);
    }

    [Command("tradeUser")]
    [Alias("tu", "tradeOther")]
    [Summary("Makes the bot trade the mentioned user the attached file.")]
    [RequireSudo]
    public Task TradeAsyncAttachUser()
    {
        var code = Info.GetRandomTradeCode();
        return TradeAsyncAttachUser(code);
    }

    [Command("TradeUser")]
    [Alias("tu")]
    [Summary("Makes the bot trade the mentioned user the provided Showdown Set.")]
    [RequireSudo]
    public async Task TradeUserAsync([Summary("Mentioned User")] string targetUser, [Summary("Trade Code")] int code, [Summary("Showdown Set")][Remainder] string content)
    {
        var user = await ResolveTargetUserAsync(targetUser).ConfigureAwait(false);
        if (user is null)
            return;

        await TradeAsyncShowdown(code, content, user).ConfigureAwait(false);
    }

    [Command("TradeUser")]
    [Alias("tu")]
    [Summary("Makes the bot trade the mentioned user the provided Showdown Set.")]
    [RequireSudo]
    public async Task TradeUserAsync([Summary("Mentioned User")] string targetUser, [Summary("Showdown Set")][Remainder] string content)
    {
        var user = await ResolveTargetUserAsync(targetUser).ConfigureAwait(false);
        if (user is null)
            return;

        var code = Info.GetRandomTradeCode();
        await TradeAsyncShowdown(code, content, user).ConfigureAwait(false);
    }

    private async Task<IUser?> ResolveTargetUserAsync(string? rawTarget = null)
    {
        var botId = Context.Client.CurrentUser.Id;
        var mentioned = Context.Message.MentionedUsers.Where(u => u.Id != botId).ToList();

        if (mentioned.Count > 1)
        {
            await ReplyAsync("Too many mentions. Queue one user at a time.").ConfigureAwait(false);
            return null;
        }

        if (mentioned.Count == 1)
            return mentioned[0];

        // Fallback: supports raw user IDs
        if (!string.IsNullOrWhiteSpace(rawTarget) &&
            (MentionUtils.TryParseUser(rawTarget.Trim(), out ulong userId) || ulong.TryParse(rawTarget.Trim(), out userId)) &&
            userId != botId)
        {
            var user = await Context.Client.GetUserAsync(userId).ConfigureAwait(false);
            if (user is not null)
                return user;
        }

        await ReplyAsync("A valid user must be mentioned (or user ID provided) in order to do this.").ConfigureAwait(false);
        return null;
    }

    [Command("eggtrade")]
    [Alias("egg")]
    [Summary("Makes the bot trade you a Pokémon Egg converted from the provided Showdown Set.")]
    [RequireQueueRole(nameof(DiscordManager.RolesTrade))]
    public async Task TradeEggAsync([Summary("Trade Code")] int code, [Summary("Showdown Set")][Remainder] string content)
    {
        await TradeAsyncShowdown(code, content, Context.User, true).ConfigureAwait(false);
    }

    [Command("eggtrade")]
    [Alias("egg")]
    [Summary("Makes the bot trade you a Pokémon Egg converted from the provided Showdown Set.")]
    [RequireQueueRole(nameof(DiscordManager.RolesTrade))]
    public Task TradeEggAsync([Summary("Showdown Set")][Remainder] string content)
    {
        var code = Info.GetRandomTradeCode();
        return TradeAsyncShowdown(code, content, Context.User, true);
    }

    /// <summary>
    /// For PB7, a code of 0-999 is read as three Pictocode digits (e.g. 072 = Pikachu, Rattata, Bulbasaur)
    /// and converted to a seed that produces those pictures. Anything else is used as a raw seed.
    /// </summary>
    private bool TryResolveCode(int code, out int resolved, out string error)
    {
        resolved = code;
        error = string.Empty;

        if (typeof(T) != typeof(PB7) || code is < 0 or > 999)
            return true;

        var wanted = PictoCodesExtensions.FromDigits(code);
        var banned = Info.Hub.Config.Trade.BannedTradeCodes;
        if (!PictoCodesExtensions.TryGetLinkCode(wanted, out resolved, s => !banned.Contains((uint)s)))
        {
            error = "Couldn't find a code for that combination.";
            return false;
        }

        return true;
    }

    private async Task TradeAsyncShowdown(int code, string content, IUser user, bool eggTrade = false)
    {
        if (!TryResolveCode(code, out var resolvedCode, out var codeError))
        {
            await ReplyAsync(codeError).ConfigureAwait(false);
            return;
        }
        code = resolvedCode;

        content = ReusableActions.StripCodeBlock(content);
        var set = new ShowdownSet(content);
        var template = AutoLegalityWrapper.GetTemplate(set);
        if (set.InvalidLines.Count != 0 || set.Species is 0)
        {
            var sb = new StringBuilder(128);
            sb.AppendLine("Unable to parse Showdown Set.");
            var invalidlines = set.InvalidLines;
            if (invalidlines.Count != 0)
            {
                var localization = BattleTemplateParseErrorLocalization.Get();
                sb.AppendLine("Invalid lines detected:\n```");
                foreach (var line in invalidlines)
                {
                    var error = line.Humanize(localization);
                    sb.AppendLine(error);
                }
                sb.AppendLine("```");
            }
            if (set.Species is 0)
                sb.AppendLine("Species could not be identified. Check your spelling.");

            var msg = sb.ToString();
            await ReplyAsync(msg).ConfigureAwait(false);
            return;
        }

        try
        {
            var sav = AutoLegalityWrapper.GetTrainerInfo<T>();
            var pkm = eggTrade ? sav.GenerateEgg((RegenTemplate)template, out LegalizationResult result) : sav.GetLegal(template, out result);
            var la = new LegalityAnalysis(pkm);
            var spec = GameInfo.Strings.Species[template.Species];
            pkm = EntityConverter.ConvertToType(pkm, typeof(T), out _) ?? pkm;
            if (pkm is not T pk || !la.Valid)
            {
                var reason = result switch
                {
                    LegalizationResult.Timeout => $"That {spec} set took too long to generate.",
                    LegalizationResult.VersionMismatch => "Request refused: PKHeX and Auto-Legality Mod version mismatch.",
                    _ => $"I wasn't able to create a {spec} from that set.",
                };
                var imsg = $"Oops! {reason}";
                if (result == LegalizationResult.Failed)
                    imsg += $"\n{AutoLegalityWrapper.GetLegalizationHint(template, sav, pkm, Info.Hub.Config.Trade.DisallowNonNatives)}";
                await ReplyAsync(imsg).ConfigureAwait(false);
                return;
            }
            pk.ResetPartyStats();

            var sig = user.GetFavor();
            await AddTradeToQueueAsync(code, user.Username, pk, sig, user).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogUtil.LogSafe(ex, nameof(TradeModule<T>));
            var msg = $"Oops! An unexpected problem happened with this Showdown Set:\n```{string.Join("\n", set.GetSetLines())}```";
            await ReplyAsync(msg).ConfigureAwait(false);
        }
    }

    private async Task TradeAsyncAttach(int code, RequestSignificance sig, IUser user)
    {
        if (!TryResolveCode(code, out var resolvedCode, out var codeError))
        {
            await ReplyAsync(codeError).ConfigureAwait(false);
            return;
        }
        code = resolvedCode;

        var attachment = Context.Message.Attachments.FirstOrDefault();
        if (attachment == null)
        {
            await ReplyAsync("No attachment provided!").ConfigureAwait(false);
            return;
        }

        var att = await NetUtil.DownloadAttachmentAsync(attachment).ConfigureAwait(false);
        var pk = GetRequest(att);
        if (pk == null)
        {
            await ReplyAsync("Attachment provided is not compatible with this module!").ConfigureAwait(false);
            return;
        }

        await AddTradeToQueueAsync(code, user.Username, pk, sig, user).ConfigureAwait(false);
    }

    private static T? GetRequest(Download<ISpeciesForm> dl)
    {
        if (!dl.Success)
            return null;

        return dl.Data switch
        {
            T entity => entity,
            PKM pkm => ConvertToFormat(pkm),
            MysteryGift mg => ConvertMysteryGiftToPKM(mg),
            _ => null,
        };

        static T? ConvertMysteryGiftToPKM(IEncounterable enc)
        {
            var trainer = AutoLegalityWrapper.GetTrainerInfo<T>();
            var pkm = enc.ConvertToPKM(trainer);
            return ConvertToFormat(pkm);
        }

        static T? ConvertToFormat(PKM pkm) => EntityConverter.ConvertToType(pkm, typeof(T), out _) as T;
    }

    private async Task AddTradeToQueueAsync(int code, string trainerName, T pk, RequestSignificance sig, IUser user)
    {
        // Old generation entities are converted with no Handling trainer, resulting in a broken legality analysis.
        var la = new LegalityAnalysis(pk);
        if (la.Results.Any(memory => memory.Identifier is CheckIdentifier.Memory && !memory.Valid) && pk is IHandlerUpdate h)
        {
            h.UpdateHandler(AutoLegalityWrapper.GetTrainerInfo<T>());
            la = new LegalityAnalysis((T)h);
        }

        if (!la.Valid)
        {
            // Disallow trading illegal Pokémon.
            await ReplyAsync($"{typeof(T).Name} entity is not legal, and cannot be traded!").ConfigureAwait(false);
            return;
        }

        var enc = la.EncounterOriginal;
        var (canBeTraded, errorMessage) = pk.CanBeTraded(enc);
        if (!canBeTraded)
        {
            // Disallow anything that cannot be traded from the game (e.g. Fusions).
            await ReplyAsync($"{Context.User.Mention}, {errorMessage}").ConfigureAwait(false);
            return;
        }
        var cfg = Info.Hub.Config.Trade;
        if (cfg.DisallowNonNatives && (la.EncounterOriginal.Context != pk.Context || pk.GO))
        {
            // Allow the owner to prevent trading entities that require a HOME Tracker even if the file has one already.
            await ReplyAsync($"{typeof(T).Name} entity is not native, and cannot be traded!").ConfigureAwait(false);
            return;
        }
        if (cfg.DisallowTracked && pk is IHomeTrack { HasTracker: true })
        {
            // Allow the owner to prevent trading entities that already have a HOME Tracker.
            await ReplyAsync($"{typeof(T).Name} attachment is tracked by HOME, and cannot be traded!").ConfigureAwait(false);
            return;
        }

        await QueueHelper<T>.AddToQueueAsync(Context, code, trainerName, sig, pk, PokeRoutineType.LinkTrade, PokeTradeType.Specific, user).ConfigureAwait(false);
    }
}
