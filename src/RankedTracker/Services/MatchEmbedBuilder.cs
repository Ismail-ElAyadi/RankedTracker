using Discord;
using RankedTracker.Models;

namespace RankedTracker.Services;

public static class MatchEmbedBuilder
{
    public const string ScoreboardPrefix = "scoreboard:";

    /// <param name="includeAuthor">Vrai quand on ne passe pas par un webhook au nom du joueur.</param>
    public static Embed BuildEmbed(MatchCard card, bool includeAuthor)
    {
        var title = TextUtils.Truncate(card.Title, EmbedBuilder.MaxTitleLength);
        var footer = TextUtils.Truncate(card.Footer, EmbedFooterBuilder.MaxFooterTextLength);
        var author = includeAuthor ? TextUtils.Truncate(card.PlayerName, EmbedAuthorBuilder.MaxAuthorNameLength) : null;
        // La limite de 6000 caractères vaut pour l'ensemble : la description prend ce qui reste.
        var room = EmbedBuilder.MaxEmbedLength - title.Length - footer.Length - (author?.Length ?? 0);
        var builder = new EmbedBuilder()
            .WithTitle(title)
            .WithColor(new Color(card.Color))
            .WithDescription(TextUtils.Truncate(card.Description, Math.Min(EmbedBuilder.MaxDescriptionLength, room)))
            .WithFooter(footer)
            .WithTimestamp(card.Timestamp);

        // Pas de vignette : elle ramènerait les champs à deux par rangée et allongerait le message.
        if (author is not null)
            builder.WithAuthor(author, card.AvatarUrl);

        foreach (var field in card.Fields.Take(EmbedBuilder.MaxFieldCount))
        {
            var remaining = EmbedBuilder.MaxEmbedLength - builder.Length - field.Name.Length;
            if (remaining <= 1)
                break;
            builder.AddField(field.Name,
                TextUtils.Truncate(field.Value, Math.Min(EmbedFieldBuilder.MaxFieldValueLength, remaining)), field.Inline);
        }

        return builder.Build();
    }

    public static MessageComponent BuildComponents(MatchCard card)
    {
        var builder = new ComponentBuilder();
        if (card.MatchPageUrl is not null)
            builder.WithButton("Match Page", style: ButtonStyle.Link, url: card.MatchPageUrl);
        builder.WithButton("Scoreboard", ScoreboardPrefix + card.MatchId, ButtonStyle.Secondary);
        return builder.Build();
    }
}
