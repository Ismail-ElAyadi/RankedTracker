using Discord;
using Discord.Interactions;
using RankedTracker.Services;

namespace RankedTracker.Commands;

[CommandContextType(InteractionContextType.Guild)]
[IntegrationType(ApplicationIntegrationType.GuildInstall)]
[DefaultMemberPermissions(GuildPermission.ManageGuild)]
public sealed class ChannelCommands(TrackingService tracking) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("channel-add", "Publier les parties dans un salon")]
    public async Task AddAsync(
        [Summary("channel", "Salon texte ou d'annonces"), ChannelTypes(ChannelType.Text, ChannelType.News)] IGuildChannel channel)
    {
        await DeferAsync(ephemeral: true);
        var permissions = Context.Guild.CurrentUser.GetPermissions(channel);

        var missing = new List<string>();
        if (!permissions.ViewChannel) missing.Add("Voir le salon");
        if (!permissions.SendMessages) missing.Add("Envoyer des messages");
        if (!permissions.EmbedLinks) missing.Add("Intégrer des liens");
        if (missing.Count > 0)
        {
            await FollowupAsync($"Il me manque des droits dans <#{channel.Id}> : {string.Join(", ", missing)}. " +
                                "Accordez-les puis relancez la commande.", ephemeral: true);
            return;
        }

        var message = await tracking.AddChannelAsync(Context.Guild.Id, channel.Id)
            ? $"Les parties seront publiées dans <#{channel.Id}>."
            : $"<#{channel.Id}> est déjà configuré.";
        if (!permissions.ManageWebhooks)
            message += "\n⚠️ Sans le droit « Gérer les webhooks », les messages seront envoyés au nom du bot.";
        if (!permissions.AttachFiles)
            message += "\n⚠️ Sans le droit « Joindre des fichiers », les parties risquent d'être publiées en texte, sans image.";
        await FollowupAsync(message, ephemeral: true);
    }

    [SlashCommand("channel-remove", "Ne plus publier dans un salon")]
    public async Task RemoveAsync(
        [Summary("channel", "Salon à retirer"), ChannelTypes(ChannelType.Text, ChannelType.News)] IGuildChannel channel)
    {
        await DeferAsync(ephemeral: true);
        await FollowupAsync(await tracking.RemoveChannelAsync(channel.Id)
            ? $"<#{channel.Id}> a été retiré."
            : $"<#{channel.Id}> n'était pas configuré.", ephemeral: true);
    }
}
