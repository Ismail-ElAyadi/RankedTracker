using Discord.Interactions;
using Discord.WebSocket;
using RankedTracker.Models;
using RankedTracker.Services;

namespace RankedTracker.Commands;

public sealed class ScoreboardInteractions(IRiotApiClient riot, IDataDragonService dataDragon)
    : InteractionModuleBase<SocketInteractionContext>
{
    [ComponentInteraction(MatchEmbedBuilder.ScoreboardPrefix + "*")]
    public async Task ShowAsync(string matchId)
    {
        // « Le bot réfléchit » visible du seul cliqueur, sans toucher à la card.
        await ((SocketMessageComponent)Context.Interaction).DeferLoadingAsync(ephemeral: true);

        var match = RiotRegions.TryFromMatchId(matchId, out var region)
            ? await riot.GetMatchAsync(region, matchId)
            : null;

        if (match is null)
            await FollowupAsync("Cette partie n'est plus disponible chez Riot.", ephemeral: true);
        else
            await FollowupAsync(embed: ScoreboardBuilder.Build(match, dataDragon), ephemeral: true);
    }
}
