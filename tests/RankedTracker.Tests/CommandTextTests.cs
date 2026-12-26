using RankedTracker.Commands;
using RankedTracker.Data;
using RankedTracker.Services;

namespace RankedTracker.Tests;

public sealed class CommandTextTests
{
    [Fact]
    public void List_stays_within_4096_characters_and_keeps_the_channels()
    {
        var players = Enumerable.Range(0, 300)
            .Select(i => new TrackedPlayer { GameName = new string('x', 16) + i, TagLine = "EUW", DiscordUserId = 123456789012345678 })
            .ToList();

        var text = PlayerCommands.ListText(players, [new TrackedChannel { ChannelId = 10 }], new EmojiMapper());

        Assert.True(text.Length <= 4096);
        Assert.Contains("<#10>", text);
        Assert.Contains("autres.", text);
    }

    [Fact]
    public void Errors_shown_to_users_carry_no_technical_detail()
    {
        Assert.Contains("clé API Riot", DiscordBotService.ErrorMessage(new RiotAuthException()));
        Assert.Contains("API Riot", DiscordBotService.ErrorMessage(new RiotApiException("x")));
        Assert.DoesNotContain("secret", DiscordBotService.ErrorMessage(new Exception("secret")));
    }
}
