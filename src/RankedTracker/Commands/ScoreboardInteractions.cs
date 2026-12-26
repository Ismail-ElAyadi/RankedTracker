using Discord;
using Discord.Interactions;
using Discord.Net;
using Discord.WebSocket;
using RankedTracker.Models;
using RankedTracker.Services;
using RankedTracker.Services.Rendering;

namespace RankedTracker.Commands;

public sealed class ScoreboardInteractions(IRiotApiClient riot, IDataDragonService dataDragon,
    IMatchImageRenderer renderer)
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
        {
            await FollowupAsync("Cette partie n'est plus disponible chez Riot.", ephemeral: true);
            return;
        }

        if (await renderer.RenderScoreboardAsync(ScoreboardBuilder.Model(match, dataDragon)) is { } image)
        {
            using var stream = new MemoryStream(image, writable: false);
            var name = $"scoreboard-{matchId[(matchId.IndexOf('_') + 1)..]}.png";
            using var file = new FileAttachment(stream, name, "Tableau des scores de la partie");
            try
            {
                await FollowupWithFileAsync(file, ephemeral: true);
                return;
            }
            catch (HttpException)
            {
                // Fichier refusé : le tableau texte reste lisible.
            }
        }
        await FollowupAsync(embed: ScoreboardBuilder.Build(match, dataDragon), ephemeral: true);
    }
}
