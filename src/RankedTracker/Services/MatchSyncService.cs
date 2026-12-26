using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RankedTracker.Configuration;
using RankedTracker.Data;
using RankedTracker.Models;

namespace RankedTracker.Services;

public sealed class MatchSyncService(
    IDbContextFactory<BotDbContext> databases,
    IRiotApiClient riot,
    IMatchPublisher publisher,
    IDataDragonService dataDragon,
    EmojiMapper emojis,
    IOptions<TrackingOptions> options,
    TimeProvider time,
    ILogger<MatchSyncService> logger)
{
    private const int PageSize = 100;

    private readonly SemaphoreSlim _running = new(1, 1);
    private TrackingOptions Settings => options.Value;
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task SyncAllAsync(CancellationToken ct = default)
    {
        await _running.WaitAsync(ct);
        try
        {
            List<int> ids;
            await using (var db = await databases.CreateDbContextAsync(ct))
                ids = await db.Players.OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(ct);

            foreach (var id in ids)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await SyncPlayerAsync(id, ct);
                }
                catch (RiotAuthException ex)
                {
                    logger.LogError("Synchronisation interrompue : {Message}", ex.Message);
                    return;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogError(ex, "Synchronisation du joueur {PlayerId} en échec.", id);
                }
            }
        }
        finally
        {
            _running.Release();
        }
    }

    private async Task SyncPlayerAsync(int playerId, CancellationToken ct)
    {
        TrackedPlayer? player;
        List<TrackedChannel> channels;
        await using (var db = await databases.CreateDbContextAsync(ct))
        {
            player = await db.Players.AsNoTracking().Include(p => p.Ranks).FirstOrDefaultAsync(p => p.Id == playerId, ct);
            if (player is null)
                return;
            channels = await db.Channels.AsNoTracking().Where(c => c.GuildId == player.GuildId).ToListAsync(ct);
        }

        // Sans salon on n'avance pas : tout sera rattrapé dès qu'un salon sera ajouté.
        if (channels.Count == 0)
            return;

        try
        {
            var ids = await FindNewMatchIdsAsync(player, ct);
            if (ids.Count == 0)
                await RefreshRankAsync(player, ct);
            else
                await ProcessMatchesAsync(player, channels, ids, ct);

            await UpdatePlayerAsync(player.Id, s => s.SetProperty(p => p.LastSyncTimestamp, Now), ct);
        }
        catch (RiotBadPuuidException)
        {
            await ReResolvePuuidAsync(player, ct);
        }
    }

    /// <summary>Identifiants pas encore traités, de la plus récente à la plus ancienne.</summary>
    private async Task<List<string>> FindNewMatchIdsAsync(TrackedPlayer player, CancellationToken ct)
    {
        List<string> ids;
        if (player.LastMatchId is null)
        {
            ids = await PageAsync(player, Unix(player.RegisteredAt), null, ct);
            if (Settings.InitialMatchCount > 0)
            {
                var latest = await riot.GetMatchIdsAsync(player.Region, player.Puuid, 0, Settings.InitialMatchCount, null, ct);
                ids = ids.Union(latest)
                    .OrderByDescending(id => RiotRegions.TrySplitMatchId(id, out _, out var number) ? number : 0)
                    .ToList();
            }
        }
        else
        {
            long? since = player.LastMatchEndedAt is { } ended ? Unix(ended.AddHours(-24)) : null;
            ids = await PageAsync(player, since, player.LastMatchId, ct);
        }

        if (ids.Count > Settings.MaxCatchUpMatches)
        {
            logger.LogWarning("{Player} : plus de {Max} parties à rattraper, seules les plus récentes sont publiées.",
                player.RiotId, Settings.MaxCatchUpMatches);
            ids = ids.Take(Settings.MaxCatchUpMatches).ToList();
        }
        return ids;
    }

    private async Task<List<string>> PageAsync(TrackedPlayer player, long? startTime, string? lastMatchId, CancellationToken ct)
    {
        var hasLast = RiotRegions.TrySplitMatchId(lastMatchId, out var lastPrefix, out var lastNumber);
        var result = new List<string>();
        var seen = new HashSet<string>();

        for (var start = 0; ; start += PageSize)
        {
            var page = await riot.GetMatchIdsAsync(player.Region, player.Puuid, start, PageSize, startTime, ct);
            foreach (var id in page)
            {
                if (id == lastMatchId)
                    return result;
                if (hasLast && RiotRegions.TrySplitMatchId(id, out var prefix, out var number)
                            && prefix == lastPrefix && number <= lastNumber)
                    return result;
                if (seen.Add(id))
                    result.Add(id);
            }

            // Un de plus que le plafond suffit à savoir qu'il est dépassé.
            if (page.Count < PageSize || result.Count > Settings.MaxCatchUpMatches)
                return result;
        }
    }

    /// <summary>Sans nouvelle partie : capte le decay, sans absorber le delta d'une partie pas encore visible.</summary>
    private async Task RefreshRankAsync(TrackedPlayer player, CancellationToken ct)
    {
        if (player.LastRankCheckAt is { } last && Now - last <= TimeSpan.FromMinutes(Settings.RankRefreshMinutes))
            return;

        var entries = await riot.GetLeagueEntriesByPuuidAsync(player.Region, player.Puuid, ct);
        foreach (var queueId in Queues.Ranked)
        {
            var current = RankSnapshot.For(entries, queueId);
            var stored = player.Ranks.FirstOrDefault(r => r.QueueId == queueId)?.ToSnapshot();
            if (stored is null || stored.Games == current.Games)
                await SaveRankAsync(player.Id, queueId, current, ct);
        }
        await UpdatePlayerAsync(player.Id, s => s.SetProperty(p => p.LastRankCheckAt, Now), ct);
    }

    private async Task ProcessMatchesAsync(TrackedPlayer player, List<TrackedChannel> channels, List<string> ids,
        CancellationToken ct)
    {
        var matches = new List<(string Id, MatchDto Match)>();
        foreach (var id in ids)
        {
            var region = RiotRegions.TryFromMatchId(id, out var fromId) ? fromId : player.Region;
            var match = await riot.GetMatchAsync(region, id, ct);
            if (match is not null)
                matches.Add((id, match));
            // 404 sur la plus récente : rien n'est encore lu, elle reste après le curseur pour le prochain passage.
        }
        if (matches.Count == 0)
            return;

        matches = matches.OrderBy(m => m.Match.EndedAtUtc).ToList();
        var ranked = matches
            .Where(m => Queues.IsRanked(m.Match.Info.QueueId) && m.Match.FindParticipant(player.Puuid) is not null)
            .ToList();

        IReadOnlyList<LeagueEntry> entries = ranked.Count > 0
            ? await riot.GetLeagueEntriesByPuuidAsync(player.Region, player.Puuid, ct)
            : [];

        var plans = new Dictionary<int, QueuePlan>();
        foreach (var queue in ranked.GroupBy(m => m.Match.Info.QueueId))
        {
            var current = RankSnapshot.For(entries, queue.Key);
            var stored = player.Ranks.FirstOrDefault(r => r.QueueId == queue.Key)?.ToSnapshot();
            var played = queue.Where(m => !m.Match.IsRemake).ToList();
            var games = stored is null ? 0 : current.Games - stored.Games;

            // Riot publie parfois le match avant de mettre le rang à jour : on attend.
            var expected = played.Count(m => m.Match.EndedAtUtc > player.RegisteredAt);
            if (stored?.Tier is not null && current.Tier is not null && expected > 0 && games < expected
                && Now - played[^1].Match.EndedAtUtc < TimeSpan.FromMinutes(Settings.RankSettleMinutes))
            {
                logger.LogDebug("{Player} : rang pas encore à jour, publication reportée.", player.RiotId);
                return;
            }

            var carrierId = played.Count > 0 ? played[^1].Id : null;
            var delta = stored is null ? null : RankMath.Delta(stored, current);
            var change = delta is null ? RankChange.None : RankMath.Change(stored!, current);

            // Estimation seulement si les parties lues sont exactement celles que Riot a comptées.
            var estimates = new Dictionary<string, int>();
            if (delta is { } total && games > 1 && games == played.Count
                && LpEstimator.Estimate(total, played.Select(m => m.Match.FindParticipant(player.Puuid)!.Win).ToList())
                    is { } shares)
            {
                for (var i = 0; i < played.Count; i++)
                    estimates[played[i].Id] = shares[i];
            }
            plans[queue.Key] = new QueuePlan(current, carrierId, delta, Math.Max(1, games), change, estimates);
        }

        foreach (var (id, match) in matches)
        {
            var participant = match.FindParticipant(player.Puuid);
            if (!Queues.IsRanked(match.Info.QueueId) || participant is null)
            {
                await AdvanceCursorAsync(player, id, match, null, ct);
                continue;
            }

            var plan = plans[match.Info.QueueId];
            var isCarrier = id == plan.CarrierId;
            var card = MatchCardFactory.Create(new CardRequest
            {
                Match = match,
                Player = participant,
                Rank = CardRankFor(plan, id, match, isCarrier, ranked),
                Region = player.Region,
                GameName = NonEmpty(participant.RiotIdGameName, player.GameName),
                TagLine = NonEmpty(participant.RiotIdTagline, player.TagLine),
                DiscordUserId = player.DiscordUserId,
                MatchPageUrlTemplate = Settings.MatchPageUrlTemplate
            }, dataDragon, emojis);

            if (!await PublishToChannelsAsync(player, channels, id, card, ct))
                return;

            if (isCarrier)
            {
                await SaveRankAsync(player.Id, match.Info.QueueId, plan.Current, ct);
                await UpdatePlayerAsync(player.Id, s => s.SetProperty(p => p.LastRankCheckAt, Now), ct);
            }
            await AdvanceCursorAsync(player, id, match, participant, ct);
        }
    }

    private static CardRank CardRankFor(QueuePlan plan, string matchId, MatchDto match, bool isCarrier,
        List<(string Id, MatchDto Match)> ranked)
    {
        var estimated = plan.Estimates.TryGetValue(matchId, out var share);
        if (isCarrier)
        {
            return estimated
                ? new CardRank(plan.Current, share, Estimated: true, Change: plan.Change)
                : new CardRank(plan.Current, plan.Delta, plan.Games, Change: plan.Change);
        }
        if (estimated)
            return new CardRank(null, share, Estimated: true);

        // Un remake ne change pas les LP : le rang actuel reste vrai si rien n'a été joué après.
        var playedAfter = ranked.Any(m => m.Match.Info.QueueId == match.Info.QueueId && !m.Match.IsRemake
                                          && m.Match.EndedAtUtc > match.EndedAtUtc);
        return match.IsRemake && !playedAfter ? new CardRank(plan.Current) : CardRank.CatchUp;
    }

    /// <summary>Faux s'il faut arrêter ce joueur sans avancer le curseur.</summary>
    private async Task<bool> PublishToChannelsAsync(TrackedPlayer player, List<TrackedChannel> channels, string matchId,
        MatchCard card, CancellationToken ct)
    {
        var retryLater = false;
        var forbidden = false;
        var delivered = false;
        var configured = channels.Select(c => c.ChannelId).ToList();
        foreach (var channel in channels.ToList())
        {
            await using (var db = await databases.CreateDbContextAsync(ct))
            {
                // /unregister ou /channel-remove ont pu passer pendant la synchronisation.
                if (!await db.Players.AnyAsync(p => p.Id == player.Id, ct))
                    return false;
                if (!await db.Channels.AnyAsync(c => c.ChannelId == channel.ChannelId, ct))
                {
                    channels.Remove(channel);
                    continue;
                }
                if (await db.PostedMatches.AnyAsync(
                        m => m.MatchId == matchId && m.ChannelId == channel.ChannelId && m.Puuid == player.Puuid, ct))
                {
                    delivered = true;
                    continue;
                }
            }

            switch (await publisher.PublishAsync(channel, card, ct))
            {
                case PublishResult.Published:
                    delivered = true;
                    // Enregistré aussitôt, même si un arrêt est demandé : sinon doublon au redémarrage.
                    await using (var db = await databases.CreateDbContextAsync(CancellationToken.None))
                    {
                        db.PostedMatches.Add(new PostedMatch
                        {
                            MatchId = matchId,
                            ChannelId = channel.ChannelId,
                            Puuid = player.Puuid,
                            PostedAt = Now
                        });
                        await db.SaveChangesAsync(CancellationToken.None);
                    }
                    break;

                case PublishResult.ChannelGone:
                    logger.LogWarning("Salon {Channel} introuvable : retiré de la liste.", channel.ChannelId);
                    await using (var db = await databases.CreateDbContextAsync(ct))
                        await db.Channels.Where(c => c.ChannelId == channel.ChannelId).ExecuteDeleteAsync(ct);
                    channels.Remove(channel);
                    break;

                case PublishResult.Rejected:
                    logger.LogError("Discord refuse la partie {Match} dans le salon {Channel} : elle n'y sera pas publiée.",
                        matchId, channel.ChannelId);
                    break;

                case PublishResult.Forbidden:
                    forbidden = true;
                    logger.LogWarning("Droits insuffisants dans le salon {Channel} : partie {Match} non publiée ici.",
                        channel.ChannelId, matchId);
                    break;

                default:
                    retryLater = true;
                    break;
            }
        }
        if (retryLater || channels.Count == 0)
            return false;
        if (!forbidden || delivered)
            return true;

        // Un salon déjà servi à un passage précédent peut ne plus figurer dans la boucle.
        // Sinon personne ne l'a reçue : on la garde pour quand les droits seront rétablis.
        await using var history = await databases.CreateDbContextAsync(ct);
        return await history.PostedMatches.AnyAsync(
            m => m.MatchId == matchId && m.Puuid == player.Puuid && configured.Contains(m.ChannelId), ct);
    }

    private Task AdvanceCursorAsync(TrackedPlayer player, string matchId, MatchDto match, MatchParticipant? participant,
        CancellationToken ct)
    {
        var gameName = NonEmpty(participant?.RiotIdGameName, player.GameName);
        var tagLine = NonEmpty(participant?.RiotIdTagline, player.TagLine);
        player.GameName = gameName;
        player.TagLine = tagLine;
        var endedAt = match.EndedAtUtc;

        return UpdatePlayerAsync(player.Id, s => s
            .SetProperty(p => p.LastMatchId, matchId)
            .SetProperty(p => p.LastMatchEndedAt, endedAt)
            .SetProperty(p => p.GameName, gameName)
            .SetProperty(p => p.TagLine, tagLine), ct);
    }

    private async Task UpdatePlayerAsync(int playerId,
        Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<TrackedPlayer>> setters, CancellationToken ct)
    {
        await using var db = await databases.CreateDbContextAsync(ct);
        await db.Players.Where(p => p.Id == playerId).ExecuteUpdateAsync(setters, ct);
    }

    private async Task SaveRankAsync(int playerId, int queueId, RankSnapshot snapshot, CancellationToken ct)
    {
        await using var db = await databases.CreateDbContextAsync(ct);
        var updated = await db.Ranks.Where(r => r.PlayerId == playerId && r.QueueId == queueId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.LastKnownTier, snapshot.Tier)
                .SetProperty(r => r.LastKnownRank, snapshot.Rank)
                .SetProperty(r => r.LastKnownLP, snapshot.LeaguePoints)
                .SetProperty(r => r.Wins, snapshot.Wins)
                .SetProperty(r => r.Losses, snapshot.Losses), ct);

        // Ligne manquante : on la crée, sauf si le joueur vient d'être désinscrit.
        if (updated > 0 || !await db.Players.AnyAsync(p => p.Id == playerId, ct))
            return;
        var rank = PlayerRank.From(queueId, snapshot);
        rank.PlayerId = playerId;
        db.Ranks.Add(rank);
        await db.SaveChangesAsync(ct);
    }

    private async Task ReResolvePuuidAsync(TrackedPlayer player, CancellationToken ct)
    {
        var account = await riot.GetAccountByRiotIdAsync(player.Region, player.GameName, player.TagLine, ct);
        if (account is null || account.Puuid == player.Puuid)
        {
            logger.LogWarning("{Player} : PUUID illisible et compte introuvable. Refaites /unregister puis /register.",
                player.RiotId);
            return;
        }

        await using var db = await databases.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Players.Where(p => p.Id == player.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Puuid, account.Puuid), ct);
        await db.PostedMatches.Where(m => m.Puuid == player.Puuid)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Puuid, account.Puuid), ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("{Player} : PUUID renouvelé, reprise au prochain passage.", player.RiotId);
    }

    private static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private static string NonEmpty(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;

    private sealed record QueuePlan(RankSnapshot Current, string? CarrierId, int? Delta, int Games,
        RankChange Change, IReadOnlyDictionary<string, int> Estimates);
}
