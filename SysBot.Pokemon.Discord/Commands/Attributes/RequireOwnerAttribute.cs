using Discord;
using Discord.Commands;
using Microsoft.Extensions.DependencyInjection;

namespace SysBot.Pokemon.Discord;

public sealed class RequireOwnerAttribute : PreconditionAttribute
{
    // Override the CheckPermissions method
    public override async Task<PreconditionResult> CheckPermissionsAsync(ICommandContext context, CommandInfo command, IServiceProvider services)
    {
        var admins = services?.GetService<SysCordContext>()?.Admins ?? SysCordSettings.Admins;
        IApplication application = await context.Client.GetApplicationInfoAsync().ConfigureAwait(continueOnCapturedContext: false);
        if (context.User.Id != application.Owner.Id && !admins.Contains(context.User.Id))
        {
            return PreconditionResult.FromError(ErrorMessage ?? "Command can only be run by the owner of the bot.");
        }

        return PreconditionResult.FromSuccess();
    }
}