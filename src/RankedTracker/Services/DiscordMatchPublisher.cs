using System.Collections.Concurrent;
using System.Net;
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

namespace RankedTracker.Services;

public sealed class DiscordMatchPublisher(
    DiscordSocketClient client,
    DiscordRestConfig webhookConfig,
    IDbContextFactory<BotDbContext> databases,
    ILogger<DiscordMatchPublisher> logger) : IMatchPublisher, IDisposable
{
    private const string WebhookName = "RankedTracker";

    private readonly ConcurrentDictionary<ulong, DiscordWebhookClient> _webhooks = new();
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

            await webhook.SendMessageAsync(
                embeds: [MatchEmbedBuilder.BuildEmbed(card, includeAuthor: false)],
                username: SanitizeUsername(card.PlayerName),
                avatarUrl: card.AvatarUrl,
                options: new RequestOptions { CancelToken = ct },
                allowedMentions: AllowedMentions.None,
                components: MatchEmbedBuilder.BuildComponents(card));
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

    private static async Task<PublishResult> SendAsBotAsync(ITextChannel channel, MatchCard card, CancellationToken ct)
    {
        await channel.SendMessageAsync(
            embed: MatchEmbedBuilder.BuildEmbed(card, includeAuthor: true),
            options: new RequestOptions { CancelToken = ct },
            allowedMentions: AllowedMentions.None,
            components: MatchEmbedBuilder.BuildComponents(card));
        return PublishResult.Published;
    }

    private async Task SaveWebhookAsync(TrackedChannel channel, ulong? id, string? token, CancellationToken ct)
    {
        channel.WebhookId = id;
        channel.WebhookToken = token;
        await using var db = await databases.CreateDbContextAsync(ct);
        await db.Channels.Where(c => c.ChannelId == channel.ChannelId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.WebhookId, id).SetProperty(c => c.WebhookToken, token), ct);
    }
}
