using System.Reflection;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RankedTracker.Configuration;

namespace RankedTracker.Services;

public sealed class DiscordBotService(
    DiscordSocketClient client,
    InteractionService interactions,
    TrackingService tracking,
    DiscordReadiness readiness,
    IServiceProvider services,
    IOptions<DiscordOptions> options,
    ILogger<DiscordBotService> logger) : IHostedService
{
    private int _commandsRegistered;

    /// <summary>Appelé avant le démarrage de l'hôte, pour qu'un jeton refusé donne un message clair.</summary>
    public async Task LoginAsync()
    {
        client.Log += LogAsync;
        interactions.Log += LogAsync;
        // La connexion du client gateway n'interroge pas Discord : sans cet appel, un jeton refusé
        // ne ferait que boucler sur des 401 au démarrage.
        await client.LoginAsync(TokenType.Bot, options.Value.Token.Trim(), validateToken: false);
        // Pas GetCurrentUserAsync : avant Ready, le client REST de la gateway n'a pas d'utilisateur courant.
        await client.Rest.GetApplicationInfoAsync();
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await interactions.AddModulesAsync(Assembly.GetExecutingAssembly(), services);
        interactions.InteractionExecuted += OnInteractionExecutedAsync;
        client.InteractionCreated += OnInteractionCreatedAsync;
        client.Ready += OnReadyAsync;
        client.ChannelDestroyed += OnChannelDestroyedAsync;
        await client.StartAsync();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await client.StopAsync();
        await client.LogoutAsync();
    }

    private Task OnReadyAsync()
    {
        // Rien de long sur le fil de la gateway.
        _ = Task.Run(async () =>
        {
            await RegisterCommandsAsync();
            readiness.SetReady();
        });
        return Task.CompletedTask;
    }

    private async Task RegisterCommandsAsync()
    {
        if (Interlocked.Exchange(ref _commandsRegistered, 1) == 1)
            return;
        try
        {
            if (options.Value.DevGuildId is { } guildId)
                await interactions.RegisterCommandsToGuildAsync(guildId);
            else
                await interactions.RegisterCommandsGloballyAsync();
            logger.LogInformation("Commandes slash enregistrées.");
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _commandsRegistered, 0);
            logger.LogError("Enregistrement des commandes impossible ({Error}). Vérifiez l'invitation du bot " +
                            "(scope applications.commands) et Discord:DevGuildId.", ex.Message);
        }
    }

    private Task OnInteractionCreatedAsync(SocketInteraction interaction)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await interactions.ExecuteCommandAsync(new SocketInteractionContext(client, interaction), services);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Interaction en échec.");
                await ReplyErrorAsync(interaction, ex);
            }
        });
        return Task.CompletedTask;
    }

    private async Task OnInteractionExecutedAsync(ICommandInfo command, IInteractionContext context, IResult result)
    {
        if (result.IsSuccess || context.Interaction is IAutocompleteInteraction)
            return;

        var exception = result is ExecuteResult execution ? execution.Exception : null;
        if (exception is not null)
            logger.LogError(exception, "Commande {Command} en échec.", command?.Name);
        else
            logger.LogWarning("Commande {Command} refusée : {Reason}", command?.Name, result.ErrorReason);
        await ReplyErrorAsync(context.Interaction, exception);
    }

    /// <summary>Message destiné à l'utilisateur : jamais de détail technique.</summary>
    public static string ErrorMessage(Exception? exception) => exception switch
    {
        RiotAuthException => "La clé API Riot du bot est invalide ou expirée. Prévenez la personne qui l'héberge.",
        RiotApiException => "L'API Riot ne répond pas correctement pour le moment. Réessayez dans quelques minutes.",
        { InnerException: { } inner } => ErrorMessage(inner),
        _ => "Une erreur est survenue. Réessayez dans un instant."
    };

    private async Task ReplyErrorAsync(IDiscordInteraction interaction, Exception? exception)
    {
        var message = ErrorMessage(exception);
        try
        {
            if (interaction.HasResponded)
                await interaction.FollowupAsync(message, ephemeral: true);
            else
                await interaction.RespondAsync(message, ephemeral: true);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Impossible de signaler l'erreur à l'utilisateur ({Error}).", ex.Message);
        }
    }

    private Task OnChannelDestroyedAsync(SocketChannel channel)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                if (await tracking.RemoveChannelAsync(channel.Id))
                    logger.LogInformation("Salon {Channel} supprimé : retiré de la liste.", channel.Id);
            }
            catch (Exception ex)
            {
                logger.LogWarning("Retrait du salon {Channel} impossible ({Error}).", channel.Id, ex.Message);
            }
        });
        return Task.CompletedTask;
    }

    private Task LogAsync(LogMessage message)
    {
        var level = message.Severity switch
        {
            LogSeverity.Critical => LogLevel.Critical,
            LogSeverity.Error => LogLevel.Error,
            LogSeverity.Warning => LogLevel.Warning,
            LogSeverity.Info => LogLevel.Information,
            LogSeverity.Verbose => LogLevel.Debug,
            _ => LogLevel.Trace
        };
        // Les reconnexions ordinaires arrivent avec une pile d'appels : inutile hors erreur.
        logger.Log(level, level >= LogLevel.Error ? message.Exception : null, "[{Source}] {Message}",
            message.Source, message.Message ?? message.Exception?.Message);
        return Task.CompletedTask;
    }
}
