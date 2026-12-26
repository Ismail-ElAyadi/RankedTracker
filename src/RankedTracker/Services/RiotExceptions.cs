namespace RankedTracker.Services;

public class RiotApiException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>401/403 : clé invalide ou expirée.</summary>
public sealed class RiotAuthException()
    : RiotApiException("Clé API Riot invalide ou expirée (une clé de développement dure 24 h). Renouvelez Riot:ApiKey puis redémarrez le bot.");

/// <summary>PUUID chiffré pour une autre application Riot.</summary>
public sealed class RiotBadPuuidException()
    : RiotApiException("PUUID illisible avec cette clé Riot (il a été obtenu avec une autre application).");
