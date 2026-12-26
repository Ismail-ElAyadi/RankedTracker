using Discord;
using Discord.Interactions;
using Microsoft.Extensions.DependencyInjection;
using RankedTracker.Services;

namespace RankedTracker.Commands;

public sealed class PlayerAutocompleteHandler : AutocompleteHandler
{
    public override async Task<AutocompletionResult> GenerateSuggestionsAsync(IInteractionContext context,
        IAutocompleteInteraction autocompleteInteraction, IParameterInfo parameter, IServiceProvider services)
    {
        if (context.Guild is null)
            return AutocompletionResult.FromSuccess();

        var typed = autocompleteInteraction.Data.Current.Value?.ToString() ?? "";
        var players = await services.GetRequiredService<TrackingService>().GetPlayersAsync(context.Guild.Id);

        return AutocompletionResult.FromSuccess(players
            .Where(p => p.RiotId.Contains(typed, StringComparison.OrdinalIgnoreCase))
            .Take(25)
            .Select(p => new AutocompleteResult(TextUtils.Truncate($"{p.RiotId} ({p.Region})", 100), p.RiotId)));
    }
}
