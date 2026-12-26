using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Discord;
using Discord.Net;
using Discord.Rest;
using Discord.Webhook;
using Discord.WebSocket;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RankedTracker.Data;
using RankedTracker.Models;
using RankedTracker.Services.Rendering;

namespace RankedTracker.Services;

public sealed class DiscordMatchPublisher(
    DiscordSocketClient client,
    DiscordRestConfig webhookConfig,
    IMatchImageRenderer renderer,
    IDbContextFactory<BotDbContext> databases,
    ILogger<DiscordMatchPublisher> logger) : IMatchPublisher, IDisposable
{
    private const string WebhookName = "RankedTracker";

    private readonly ConcurrentDictionary<ulong, DiscordWebhookClient> _webhooks = new();
    // La même card sert à tous les salons : l'image n'est dessinée qu'une fois.
    private readonly ConditionalWeakTable<MatchCard, Task<byte[]?>> _images = new();
    private ulong? _applicationId;

    public async Task<PublishResult> PublishAsync(TrackedChannel channel, MatchCard card, CancellationToken ct = default)
    {
        try
        {
            // Deux tours au plus : un webhook supprimé est recréé une fois.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (channel.WebhookId is null || string.IsNullOrEmpty(channel.WebhookToken))
                {
                    var target = await FindChannelAsync(channel.ChannelId, ct);
                    if (target is null)
                        return PublishResult.ChannelGone;

                    var webhook = await TryGetWebhookAsync(target, ct);
                    if (webhook is null)
                        return await SendAsBotAsync(target, card, ct);
                    await SaveWebhookAsync(channel, webhook.Id, webhook.Token, ct);
                }

                if (await TrySendByWebhookAsync(channel, card, ct))
                    return PublishResult.Published;

                if (_webhooks.TryRemove(channel.WebhookId!.Value, out var dead))
                    dead.Dispose();
                await SaveWebhookAsync(channel, null, null, ct);
            }
            return PublishResult.TransientFailure;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpException ex)
        {
            var result = Classify(ex);
            logger.LogWarning("Publication impossible dans le salon {Channel} : {Result} (code {Code}, HTTP {Status}).",
                channel.ChannelId, result, (int?)ex.DiscordCode, (int)ex.HttpCode);
            return result;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Publication impossible dans le salon {Channel} : {Error}.", channel.ChannelId, ex.Message);
            return PublishResult.TransientFailure;
        }
    }

    public static PublishResult Classify(HttpException exception) => exception.DiscordCode switch
    {
        DiscordErrorCode.UnknownChannel => PublishResult.ChannelGone,
        DiscordErrorCode.MissingPermissions or DiscordErrorCode.InsufficientPermissions => PublishResult.Forbidden,
        // 400 : le message lui-même est refusé, le renvoyer bloquerait le joueur pour toujours.
        _ when exception.HttpCode == HttpStatusCode.BadRequest => PublishResult.Rejected,
        _ => PublishResult.TransientFailure
    };

    /// <summary>Discord refuse « discord » et « clyde » dans un nom de webhook.</summary>
    public static string SanitizeUsername(string name)
    {
        // Lettres d'apparence identique (omicron grec, es cyrillique).
        var safe = Regex.Replace(name, "discord", m => m.Value.Replace('o', 'ο').Replace('O', 'Ο'), RegexOptions.IgnoreCase);
        safe = Regex.Replace(safe, "clyde", m => m.Value.Replace('c', 'с').Replace('C', 'С'), RegexOptions.IgnoreCase);
        safe = TextUtils.Truncate(safe.Trim(), 80);
        return safe.Length == 0 ? WebhookName : safe;
    }

    public void Dispose()
    {
        foreach (var webhook in _webhooks.Values)
            webhook.Dispose();
        _webhooks.Clear();
    }

    /// <summary>Faux si le webhook n'existe plus.</summary>
    private async Task<bool> TrySendByWebhookAsync(TrackedChannel channel, MatchCard card, CancellationToken ct)
    {
        var id = channel.WebhookId!.Value;
        try
        {
            if (!_webhooks.TryGetValue(id, out var webhook))
            {
                // Le constructeur appelle Discord de façon synchrone.
                var token = channel.WebhookToken!;
                webhook = await Task.Run(() => new DiscordWebhookClient(id, token, webhookConfig), ct);
                _webhooks[id] = webhook;
            }

            var options = new RequestOptions { CancelToken = ct };
            var username = SanitizeUsername(card.PlayerName);
            var components = MatchEmbedBuilder.BuildComponents(card);

            if (await ImageAsync(card, ct) is not { } image
                || !await TrySendImageAsync(card, image, file => webhook.SendFileAsync(file, card.Content,
                    username: username, avatarUrl: card.AvatarUrl, options: options,
                    allowedMentions: AllowedMentions.None, components: components), channel.ChannelId))
            {
                await webhook.SendMessageAsync(
                    embeds: [MatchEmbedBuilder.BuildEmbed(card, includeAuthor: false)],
                    username: username,
                    avatarUrl: card.AvatarUrl,
                    options: options,
                    allowedMentions: AllowedMentions.None,
                    components: components);
            }
            return true;
        }
        catch (InvalidOperationException)
        {
            // Levée par le constructeur quand le webhook est introuvable.
            return false;
        }
        catch (HttpException ex) when (ex.DiscordCode == DiscordErrorCode.UnknownWebhook
                                       || ex.HttpCode == HttpStatusCode.Unauthorized)
        {
            return false;
        }
    }

    private async Task<ITextChannel?> FindChannelAsync(ulong channelId, CancellationToken ct)
    {
        if (client.GetChannel(channelId) is ITextChannel cached)
            return cached;
        return await client.Rest.GetChannelAsync(channelId, new RequestOptions { CancelToken = ct }) as ITextChannel;
    }

    private async Task<IWebhook?> TryGetWebhookAsync(ITextChannel channel, CancellationToken ct)
    {
        var options = new RequestOptions { CancelToken = ct };
        try
        {
            var applicationId = _applicationId ??= (await client.Rest.GetApplicationInfoAsync(options)).Id;
            var existing = (await channel.GetWebhooksAsync(options))
                .FirstOrDefault(w => w.ApplicationId == applicationId && !string.IsNullOrEmpty(w.Token));
            return existing ?? await channel.CreateWebhookAsync(WebhookName, options: options);
        }
        catch (HttpException ex) when (ex.DiscordCode is DiscordErrorCode.MissingPermissions
                                           or DiscordErrorCode.InsufficientPermissions
                                           or DiscordErrorCode.MaximumNumberOfWebhooksReached)
        {
            logger.LogDebug("Pas de webhook dans le salon {Channel}, envoi par le bot.", channel.Id);
            return null;
        }
    }

    private async Task<PublishResult> SendAsBotAsync(ITextChannel channel, MatchCard card, CancellationToken ct)
    {
        var options = new RequestOptions { CancelToken = ct };
        var components = MatchEmbedBuilder.BuildComponents(card);
        // Sans webhook le message est au nom du bot : le joueur passe dans le texte.
        var content = $"**{TextUtils.EscapeMarkdown(card.PlayerName)}** · {card.Content}";

        if (await ImageAsync(card, ct) is not { } image
            || !await TrySendImageAsync(card, image, file => channel.SendFileAsync(file, content, options: options,
                allowedMentions: AllowedMentions.None, components: components), channel.Id))
        {
            await channel.SendMessageAsync(
                embed: MatchEmbedBuilder.BuildEmbed(card, includeAuthor: true),
                options: options,
                allowedMentions: AllowedMentions.None,
                components: components);
        }
        return PublishResult.Published;
    }

    private Task<byte[]?> ImageAsync(MatchCard card, CancellationToken ct)
    {
        if (card.Banner is not { } banner)
            return Task.FromResult<byte[]?>(null);
        if (_images.TryGetValue(card, out var rendered) && !rendered.IsFaulted && !rendered.IsCanceled)
            return rendered;

        rendered = renderer.RenderBannerAsync(banner, ct);
        _images.AddOrUpdate(card, rendered);
        return rendered;
    }

    /// <summary>Faux si Discord refuse le fichier : la partie part alors en texte.</summary>
    private async Task<bool> TrySendImageAsync(MatchCard card, byte[] image, Func<FileAttachment, Task> send, ulong channelId)
    {
        using var stream = new MemoryStream(image, writable: false);
        using var file = new FileAttachment(stream, card.FileName, card.AltText);
        try
        {
            await send(file);
            return true;
        }
        catch (HttpException ex) when (IsFileRefusal(ex))
        {
            logger.LogWarning("Image refusée dans le salon {Channel} (code {Code}, HTTP {Status}) : envoi en texte. " +
                              "Vérifiez le droit « Joindre des fichiers ».",
                channelId, (int?)ex.DiscordCode, (int)ex.HttpCode);
            return false;
        }
    }

    private static bool IsFileRefusal(HttpException exception) =>
        exception.HttpCode == HttpStatusCode.RequestEntityTooLarge
        || Classify(exception) is PublishResult.Forbidden or PublishResult.Rejected;

    private async Task SaveWebhookAsync(TrackedChannel channel, ulong? id, string? token, CancellationToken ct)
    {
        channel.WebhookId = id;
        channel.WebhookToken = token;
        await using var db = await databases.CreateDbContextAsync(ct);
        await db.Channels.Where(c => c.ChannelId == channel.ChannelId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.WebhookId, id).SetProperty(c => c.WebhookToken, token), ct);
    }
}
