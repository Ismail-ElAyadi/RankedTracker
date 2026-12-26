using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RankedTracker.Configuration;
using RankedTracker.Data;
using RankedTracker.Models;

namespace RankedTracker.Services;

public static class RiotId
{
    public static bool TryParse(string? input, out string gameName, out string tagLine)
    {
        gameName = tagLine = "";
        var separator = input?.LastIndexOf('#') ?? -1;
        if (separator < 0)
            return false;
        gameName = input![..separator].Trim();
        tagLine = input[(separator + 1)..].Trim();
        return gameName.Length is > 0 and <= 32 && tagLine.Length is > 0 and <= 16;
    }
}

public enum RegisterStatus { Registered, InvalidRiotId, AlreadyTracked, LimitReached, AccountNotFound, NoProfileInRegion }

public sealed record RegisterResult(RegisterStatus Status, TrackedPlayer? Player = null, bool HasChannel = false);

/// <summary>Gestion des joueurs et des salons d'un serveur.</summary>
public sealed class TrackingService(
    IDbContextFactory<BotDbContext> databases,
    IRiotApiClient riot,
    IOptions<TrackingOptions> options,
    SyncTrigger trigger,
    TimeProvider time)
{
    public async Task<RegisterResult> RegisterAsync(ulong guildId, string riotId, RiotRegion region, ulong? discordUserId,
        CancellationToken ct = default)
    {
        if (!RiotId.TryParse(riotId, out var gameName, out var tagLine))
            return new RegisterResult(RegisterStatus.InvalidRiotId);

        var players = await GetPlayersAsync(guildId, ct);
        if (players.Any(p => Matches(p, gameName, tagLine)))
            return new RegisterResult(RegisterStatus.AlreadyTracked);
        if (players.Count >= options.Value.MaxPlayersPerGuild)
            return new RegisterResult(RegisterStatus.LimitReached);

        var account = await riot.GetAccountByRiotIdAsync(region, gameName, tagLine, ct);
        if (account is null)
            return new RegisterResult(RegisterStatus.AccountNotFound);
        if (players.Any(p => p.Puuid == account.Puuid))
            return new RegisterResult(RegisterStatus.AlreadyTracked);

        var summoner = await riot.GetSummonerByPuuidAsync(region, account.Puuid, ct);
        if (summoner is null)
            return new RegisterResult(RegisterStatus.NoProfileInRegion);
        var entries = await riot.GetLeagueEntriesByPuuidAsync(region, account.Puuid, ct);

        var now = time.GetUtcNow().UtcDateTime;
        var player = new TrackedPlayer
        {
            GuildId = guildId,
            Puuid = account.Puuid,
            GameName = string.IsNullOrWhiteSpace(account.GameName) ? gameName : account.GameName,
            TagLine = string.IsNullOrWhiteSpace(account.TagLine) ? tagLine : account.TagLine,
            Region = region,
            DiscordUserId = discordUserId,
            ProfileIconId = summoner.ProfileIconId,
            LastRankCheckAt = now,
            RegisteredAt = now,
            Ranks = Queues.Ranked.Select(q => PlayerRank.From(q, RankSnapshot.For(entries, q))).ToList()
        };

        await using var db = await databases.CreateDbContextAsync(ct);
        db.Players.Add(player);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Deux /register simultanés du même compte.
            return new RegisterResult(RegisterStatus.AlreadyTracked);
        }

        var hasChannel = await db.Channels.AnyAsync(c => c.GuildId == guildId, ct);
        trigger.Request();
        return new RegisterResult(RegisterStatus.Registered, player, hasChannel);
    }

    /// <returns>Le joueur retiré, ou null s'il n'était pas suivi.</returns>
    public async Task<TrackedPlayer?> UnregisterAsync(ulong guildId, string riotId, CancellationToken ct = default)
    {
        if (!RiotId.TryParse(riotId, out var gameName, out var tagLine))
            return null;

        var player = (await GetPlayersAsync(guildId, ct)).FirstOrDefault(p => Matches(p, gameName, tagLine));
        if (player is null)
            return null;

        await using var db = await databases.CreateDbContextAsync(ct);
        await db.Players.Where(p => p.Id == player.Id).ExecuteDeleteAsync(ct);
        return player;
    }

    public async Task<IReadOnlyList<TrackedPlayer>> GetPlayersAsync(ulong guildId, CancellationToken ct = default)
    {
        await using var db = await databases.CreateDbContextAsync(ct);
        var players = await db.Players.AsNoTracking().Include(p => p.Ranks).Where(p => p.GuildId == guildId).ToListAsync(ct);
        return players.OrderBy(p => p.RiotId, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<IReadOnlyList<TrackedChannel>> GetChannelsAsync(ulong guildId, CancellationToken ct = default)
    {
        await using var db = await databases.CreateDbContextAsync(ct);
        return await db.Channels.AsNoTracking().Where(c => c.GuildId == guildId).ToListAsync(ct);
    }

    /// <returns>Faux si le salon était déjà configuré.</returns>
    public async Task<bool> AddChannelAsync(ulong guildId, ulong channelId, CancellationToken ct = default)
    {
        await using var db = await databases.CreateDbContextAsync(ct);
        if (await db.Channels.AnyAsync(c => c.ChannelId == channelId, ct))
            return false;
        db.Channels.Add(new TrackedChannel { ChannelId = channelId, GuildId = guildId });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return false;
        }
        trigger.Request();
        return true;
    }

    public async Task<bool> RemoveChannelAsync(ulong channelId, CancellationToken ct = default)
    {
        await using var db = await databases.CreateDbContextAsync(ct);
        return await db.Channels.Where(c => c.ChannelId == channelId).ExecuteDeleteAsync(ct) > 0;
    }

    private static bool Matches(TrackedPlayer player, string gameName, string tagLine) =>
        string.Equals(player.GameName, gameName, StringComparison.OrdinalIgnoreCase)
        && string.Equals(player.TagLine, tagLine, StringComparison.OrdinalIgnoreCase);
}
