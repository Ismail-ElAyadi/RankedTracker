using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace RankedTracker.Data;

public sealed class BotDbContext(DbContextOptions<BotDbContext> options) : DbContext(options)
{
    public DbSet<TrackedPlayer> Players => Set<TrackedPlayer>();
    public DbSet<PlayerRank> Ranks => Set<PlayerRank>();
    public DbSet<TrackedChannel> Channels => Set<TrackedChannel>();
    public DbSet<PostedMatch> PostedMatches => Set<PostedMatch>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TrackedPlayer>(player =>
        {
            player.HasIndex(p => new { p.GuildId, p.Puuid }).IsUnique();
            player.HasMany(p => p.Ranks).WithOne().HasForeignKey(r => r.PlayerId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<PlayerRank>().HasKey(r => new { r.PlayerId, r.QueueId });
        modelBuilder.Entity<TrackedChannel>(channel =>
        {
            channel.HasKey(c => c.ChannelId);
            channel.Property(c => c.ChannelId).ValueGeneratedNever();
        });
        modelBuilder.Entity<PostedMatch>().HasKey(m => new { m.MatchId, m.ChannelId, m.Puuid });
    }

    // SQLite perd le Kind : on le rétablit à la lecture.
    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        value => value,
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
