using RankedTracker.Data;
using RankedTracker.Models;

namespace RankedTracker.Services;

public enum PublishResult { Published, ChannelGone, Forbidden, TransientFailure, Rejected }

public interface IMatchPublisher
{
    Task<PublishResult> PublishAsync(TrackedChannel channel, MatchCard card, CancellationToken ct = default);
}
