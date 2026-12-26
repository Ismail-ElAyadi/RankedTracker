# RankedTracker

Bot Discord qui suit les parties classées League of Legends (Solo/Duo et Flex) et publie une card par partie : KDA, farm, dégâts, rang et LP gagnés ou perdus, score de performance, scoreboard complet.

C# / .NET 10, Discord.Net, SQLite (un simple fichier, créé tout seul). Le bot n'a pas besoin de tourner en permanence : au redémarrage, il publie les parties manquées, de la plus ancienne à la plus récente, sans doublon.

## 1. Créer le bot sur Discord

Sur le [portail développeur Discord](https://discord.com/developers/applications) :

1. **New Application**, puis onglet **Bot** → **Reset Token**. Copiez le jeton : il ne s'affiche qu'une fois.
2. **Privileged Gateway Intents** : laissez tout désactivé, le bot n'en utilise aucun.
3. Invitez le bot avec ce lien, en remplaçant `VOTRE_APPLICATION_ID` (onglet **General Information**) :

```
https://discord.com/oauth2/authorize?client_id=VOTRE_APPLICATION_ID&scope=bot+applications.commands&permissions=536890368
```

| Permission demandée | Utilité |
|---|---|
| Voir les salons, Envoyer des messages, Intégrer des liens | Publier les cards (obligatoire) |
| Gérer les webhooks | Publier au nom du joueur, avec l'icône de son champion. Sans elle, le bot publie sous son propre nom |

## 2. Obtenir une clé Riot

Sur [developer.riotgames.com](https://developer.riotgames.com). La clé de développement affichée sur la page d'accueil **expire au bout de 24 h**. Pour un usage durable, demandez une **Personal API Key** (**Register Product**).

## 3. Configurer

Copiez `appsettings.example.json` en `appsettings.json`, au même endroit, puis remplissez `Discord:Token` et `Riot:ApiKey`. Ce fichier contient vos secrets : ne le partagez pas (il est déjà exclu de Git).

Pour garder les secrets hors du dossier du projet, au choix :

```
dotnet user-secrets set "Discord:Token" "..." --project src/RankedTracker
dotnet user-secrets set "Riot:ApiKey" "..." --project src/RankedTracker
```

ou les variables d'environnement `Discord__Token` et `Riot__ApiKey`.

| Réglage | Défaut | Rôle |
|---|---|---|
| `Discord:DevGuildId` | `null` | Identifiant d'un serveur de test : les commandes sont enregistrées sur ce serveur seulement |
| `Riot:RequestsPerSecond` / `RequestsPerTwoMinutes` | 20 / 100 | Quota de votre clé Riot |
| `Tracking:PollIntervalMinutes` | 2 | Délai entre deux vérifications |
| `Tracking:InitialMatchCount` | 3 | Parties déjà jouées publiées à l'inscription d'un joueur |
| `Tracking:MaxCatchUpMatches` | 50 | Nombre maximal de parties rattrapées par joueur ; au-delà, les plus anciennes sont ignorées |
| `Tracking:RankSettleMinutes` | 10 | Attente maximale quand Riot n'a pas encore mis le rang à jour |
| `Tracking:RankRefreshMinutes` | 60 | Relecture du rang sans nouvelle partie (perte de LP par inactivité) |
| `Tracking:MaxPlayersPerGuild` | 50 | Joueurs suivis par serveur Discord |
| `Tracking:DatabasePath` | `botdata.db` | Fichier de base de données |
| `Tracking:DataDragonLocale` | `fr_FR` | Langue des noms de champions et d'objets |
| `Tracking:MatchPageUrlTemplate` | League of Graphs | Bouton « Match Page » : `{region}`, `{gameId}`, `{gameName}`, `{tagLine}` |

## 4. Lancer

**Version Windows prête à l'emploi** : téléchargez `RankedTracker-win-x64.zip` dans les [Releases](https://github.com/Ismail-ElAyadi/RankedTracker/releases/latest) et décompressez-le, rien à installer. Placez `appsettings.json` à côté de `RankedTracker.exe`, puis lancez l'exe. L'exe n'est pas signé : si Windows SmartScreen s'affiche, choisissez **Informations complémentaires → Exécuter quand même**.

**Depuis les sources**, avec le [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) :

```
cd src/RankedTracker
dotnet run -c Release
```

Sous Windows, placez le projet dans un dossier au chemin court (par ex. `C:\Projets\RankedTracker`) : au-delà de 260 caractères, SQLite ne se charge pas.

`Ctrl+C` arrête le bot proprement. Ne lancez pas deux copies en même temps : elles publieraient en double.

Tests, depuis la racine : `dotnet test`

## 5. Utiliser

| Commande | Effet | Qui |
|---|---|---|
| `/channel-add channel` | Publie les parties dans ce salon (plusieurs possibles) | Droit « Gérer le serveur » |
| `/channel-remove channel` | Arrête d'y publier | Droit « Gérer le serveur » |
| `/register riot_id region [discord_user]` | Suit un joueur, par ex. `Shirro0#EUW` | Tout le monde |
| `/unregister riot_id` | Arrête de le suivre | Tout le monde |
| `/list` | Joueurs suivis et salons configurés | Tout le monde |

Pour restreindre une commande : **Paramètres du serveur → Intégrations → RankedTracker**.

Commencez par `/channel-add`, puis `/register`. Tant qu'aucun salon n'est configuré, rien n'est publié ni perdu.

## Bon à savoir

- **LP par partie** : Riot donne seulement le rang actuel, jamais les LP d'une partie donnée. Avec une seule nouvelle partie, le delta est exact : `36 LP (-2)`. Si plusieurs parties ont été jouées bot éteint, la plus récente affiche le total, `(+35 sur 3 parties)`, et les précédentes « LP non disponible (rattrapage) ».
- **Première partie après l'inscription** : les parties antérieures à `/register` n'ont pas de delta, faute de point de départ.
- **Score sur 100** : calcul propre au bot (KDA, participation, dégâts, farm, vision, victoire), pondéré différemment pour les supports. Formule dans `Services/PerformanceScorer.cs`.
- **Bouton Scoreboard** : ne répond que si le bot est allumé.
- **Emojis personnalisés** (facultatif) : copiez `emojis.example.json` en `emojis.json`, à côté de `appsettings.json`, et associez vos emojis aux objets, champions, rangs et runes. Sans lui, le bot affiche les noms.
- **Doublon possible** : si le bot est coupé dans l'instant entre l'envoi d'un message et son enregistrement, cette partie peut être publiée deux fois.

## En cas de problème

| Message ou symptôme | Que faire |
|---|---|
| « Jeton Discord refusé » | Régénérez le jeton (onglet **Bot**) et remplacez-le |
| « clé invalide ou expirée » | Renouvelez la clé Riot, puis relancez le bot |
| Les commandes n'apparaissent pas | Vérifiez que l'invitation contient `applications.commands`, puis redémarrez Discord. Pour un test rapide, renseignez `DevGuildId` |
| « Droits insuffisants dans le salon » | Rendez au bot ses permissions dans ce salon |
| Repartir de zéro | Arrêtez le bot, puis supprimez `botdata.db` et les éventuels `botdata.db-*` |

## Organisation du code

```
src/RankedTracker/
  Commands/        commandes slash, autocomplétion, bouton Scoreboard
  Services/        client Riot et quotas, synchronisation, cards, publication Discord
  Models/          régions, rangs, réponses de l'API Riot
  Data/            entités et contexte SQLite
  Configuration/   options et validation au démarrage
tests/RankedTracker.Tests/
```

La base est créée sans migrations : si vous modifiez les entités de `Data/`, supprimez `botdata.db` ou ajoutez des migrations EF Core.

---

RankedTracker n'est pas approuvé par Riot Games et ne reflète pas les opinions de Riot Games ni de quiconque participant officiellement à la production ou à la gestion de ses propriétés. Riot Games et League of Legends sont des marques de Riot Games, Inc.
