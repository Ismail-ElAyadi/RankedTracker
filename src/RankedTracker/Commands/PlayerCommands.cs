using System.Text;
using Discord;
using Discord.Interactions;
using RankedTracker.Data;
using RankedTracker.Models;
using RankedTracker.Services;

namespace RankedTracker.Commands;

[CommandContextType(InteractionContextType.Guild)]
[IntegrationType(ApplicationIntegrationType.GuildInstall)]
public sealed class PlayerCommands(TrackingService tracking, EmojiMapper emojis) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("register", "Suivre les parties classées d'un joueur")]
    public async Task RegisterAsync(
        [Summary("riot_id", "Riot ID au format Pseudo#TAG")] string riotId,
        [Summary("region", "Région du compte")] RiotRegion region,
        [Summary("discord_user", "Membre Discord à mentionner sur ses parties")] IUser? discordUser = null)
    {
        await DeferAsync(ephemeral: true);
        var result = await tracking.RegisterAsync(Context.Guild.Id, riotId, region, discordUser?.Id);

        var message = result.Status switch
        {
            RegisterStatus.InvalidRiotId => "Riot ID invalide. Format attendu : `Pseudo#TAG`.",
            RegisterStatus.AlreadyTracked => "Ce joueur est déjà suivi sur ce serveur.",
            RegisterStatus.LimitReached => "Le nombre maximal de joueurs suivis sur ce serveur est atteint. Retirez-en un avec `/unregister`.",
            RegisterStatus.AccountNotFound => "Compte Riot introuvable. Vérifiez le pseudo et le tag.",
            RegisterStatus.NoProfileInRegion => $"Ce compte n'a pas de profil League of Legends en {region}.",
            _ => Confirmation(result)
        };
        await FollowupAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("unregister", "Ne plus suivre un joueur")]
    public async Task UnregisterAsync(
        [Summary("riot_id", "Joueur à retirer (Pseudo#TAG)"), Autocomplete(typeof(PlayerAutocompleteHandler))] string riotId)
    {
        await DeferAsync(ephemeral: true);
        var player = await tracking.UnregisterAsync(Context.Guild.Id, riotId);
        await FollowupAsync(player is null
                ? "Ce joueur n'est pas suivi sur ce serveur."
                : $"**{TextUtils.EscapeMarkdown(player.RiotId)}** n'est plus suivi.",
            ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("list", "Voir les joueurs suivis et les salons configurés")]
    public async Task ListAsync()
    {
        await DeferAsync(ephemeral: true);
        var players = await tracking.GetPlayersAsync(Context.Guild.Id);
        var channels = await tracking.GetChannelsAsync(Context.Guild.Id);

        var embed = new EmbedBuilder()
            .WithTitle("RankedTracker")
            .WithColor(new Color(MatchCardFactory.VictoryColor))
            .WithDescription(ListText(players, channels, emojis))
            .Build();
        await FollowupAsync(embed: embed, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    public static string ListText(IReadOnlyList<TrackedPlayer> players, IReadOnlyList<TrackedChannel> channels, EmojiMapper emojis)
    {
        // Les salons d'abord : ils restent visibles même si la liste des joueurs est tronquée.
        var channelList = channels.Count == 0
            ? "Aucun salon. Ajoutez-en un avec `/channel-add`."
            : TextUtils.Truncate(string.Join(" ", channels.Select(c => $"<#{c.ChannelId}>")), 1000);
        var text = new StringBuilder($"**Salons**\n{channelList}\n\n**Joueurs ({players.Count})**\n");
        if (players.Count == 0)
            return text.Append("Aucun joueur. Ajoutez-en un avec `/register`.").ToString();

        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            var solo = player.Ranks.FirstOrDefault(r => r.QueueId == Queues.SoloDuo)?.ToSnapshot() ?? RankSnapshot.Unranked;
            var line = $"• {TextUtils.EscapeMarkdown(player.RiotId)} ({player.Region}) — {RankLabel(solo, emojis)}";
            if (player.DiscordUserId is { } userId)
                line += $" — <@{userId}>";

            // Marge réservée à la ligne « et N autres ».
            if (text.Length + line.Length + 1 > EmbedBuilder.MaxDescriptionLength - 40)
                return text.Append($"… et {players.Count - i} autres.").ToString();
            text.Append(line).Append('\n');
        }
        return text.ToString();
    }

    private string Confirmation(RegisterResult result)
    {
        var player = result.Player!;
        var ranks = string.Join("\n", Queues.Ranked.Select(q =>
        {
            var snapshot = player.Ranks.FirstOrDefault(r => r.QueueId == q)?.ToSnapshot() ?? RankSnapshot.Unranked;
            return $"{Queues.Label(q)} : {RankLabel(snapshot, emojis)}";
        }));
        var message = $"**{TextUtils.EscapeMarkdown(player.RiotId)}** ({player.Region}) est maintenant suivi.\n{ranks}";
        return result.HasChannel
            ? message
            : message + "\n⚠️ Aucun salon n'est configuré : ajoutez-en un avec `/channel-add`.";
    }

    private static string RankLabel(RankSnapshot snapshot, EmojiMapper emojis)
    {
        if (snapshot.Tier is null)
            return $"{emojis.Rank(null)} UNRANKED";
        var division = RankMath.IsApex(snapshot.Tier) || snapshot.Rank is null ? "" : $" {snapshot.Rank}";
        return $"{emojis.Rank(snapshot.Tier)} {snapshot.Tier}{division} · {snapshot.LeaguePoints} LP";
    }
}
