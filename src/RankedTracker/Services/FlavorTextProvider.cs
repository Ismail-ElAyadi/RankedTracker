using RankedTracker.Models;

namespace RankedTracker.Services;

public enum FlavorCategory
{
    Remake, Pentakill, PerfectWin, GreatKdaLoss, CarriedWin, RoughLoss, Mvp, Ace,
    ShortGame, LongGame, Farm, Vision, Win, Loss
}

public static class FlavorTextProvider
{
    private static readonly IReadOnlyDictionary<FlavorCategory, string[]> Phrases = new Dictionary<FlavorCategory, string[]>
    {
        [FlavorCategory.Remake] =
        [
            "Partie annulée : personne n'a rien vu, personne n'a rien fait.",
            "Remake ! Le temps d'aller remplir sa bouteille d'eau.",
            "La partie la plus paisible de la journée."
        ],
        [FlavorCategory.Pentakill] =
        [
            "PENTAKILL ! L'équipe adverse demande une pause.",
            "Cinq sur cinq. Il n'en restait plus pour les copains.",
            "Un pentakill : à encadrer dans le salon."
        ],
        [FlavorCategory.PerfectWin] =
        [
            "Zéro mort, une victoire : la copie parfaite.",
            "L'écran gris ? Jamais entendu parler.",
            "Intouchable du début à la fin."
        ],
        [FlavorCategory.GreatKdaLoss] =
        [
            "Un KDA superbe, un Nexus en ruines. La vie est injuste.",
            "Tout donné, mais on ne gagne pas à un contre cinq.",
            "Les statistiques sont belles, le résultat beaucoup moins."
        ],
        [FlavorCategory.CarriedWin] =
        [
            "Victoire ! Un grand merci aux quatre coéquipiers.",
            "Le sac à dos était confortable, apparemment.",
            "La participation était surtout morale, mais elle compte."
        ],
        [FlavorCategory.RoughLoss] =
        [
            "L'écran gris n'avait plus aucun secret aujourd'hui.",
            "Une partie à oublier, et vite.",
            "Au moins, la fontaine aura eu de la visite."
        ],
        [FlavorCategory.Mvp] =
        [
            "La partie avait un patron, et ce n'était pas dur à trouver.",
            "Meilleur joueur de la partie : l'équipe peut dire merci.",
            "Tout est passé par là, et tout s'est bien fini."
        ],
        [FlavorCategory.Ace] =
        [
            "Meilleur de l'équipe, mais l'équipe n'a pas suivi.",
            "Une belle résistance dans un bateau qui coulait.",
            "La défaite n'est clairement pas venue d'ici."
        ],
        [FlavorCategory.ShortGame] =
        [
            "Expéditif : même pas le temps de finir son café.",
            "Une partie éclair, sans détour.",
            "Réglé avant que les choses sérieuses commencent."
        ],
        [FlavorCategory.LongGame] =
        [
            "Un marathon : les hydratations sont de rigueur.",
            "Plus long qu'un film, avec autant de rebondissements.",
            "Une partie interminable, les nerfs ont tenu."
        ],
        [FlavorCategory.Farm] =
        [
            "Aucun sbire n'a survécu à son passage.",
            "Un farm d'orfèvre, chaque pièce d'or comptée.",
            "Les sbires en parlent encore."
        ],
        [FlavorCategory.Vision] =
        [
            "La carte n'avait aucun secret, les balises étaient partout.",
            "Des yeux dans chaque buisson.",
            "Un éclairagiste hors pair."
        ],
        [FlavorCategory.Win] =
        [
            "Une victoire propre et sans histoire.",
            "Des LP dans la poche, on prend.",
            "Mission accomplie, au suivant."
        ],
        [FlavorCategory.Loss] =
        [
            "Ça ne voulait pas cette fois. On relance ?",
            "La prochaine sera la bonne, promis.",
            "Une défaite, mais l'honneur est sauf."
        ]
    };

    public static IReadOnlyList<string> PhrasesFor(FlavorCategory category) => Phrases[category];

    public static FlavorCategory Categorize(MatchDto match, MatchParticipant player, PerformanceBadge badge)
    {
        var kda = PerformanceScorer.Kda(player);
        if (match.IsRemake) return FlavorCategory.Remake;
        if (player.PentaKills > 0) return FlavorCategory.Pentakill;
        if (player.Win && player.Deaths == 0 && player.Kills + player.Assists > 0) return FlavorCategory.PerfectWin;
        if (!player.Win && kda >= 4) return FlavorCategory.GreatKdaLoss;
        if (kda < 1.5 && player.Deaths >= 5) return player.Win ? FlavorCategory.CarriedWin : FlavorCategory.RoughLoss;
        if (badge == PerformanceBadge.Mvp) return FlavorCategory.Mvp;
        if (badge == PerformanceBadge.Ace) return FlavorCategory.Ace;
        if (match.Duration < TimeSpan.FromMinutes(20)) return FlavorCategory.ShortGame;
        if (match.Duration > TimeSpan.FromMinutes(40)) return FlavorCategory.LongGame;
        if (PerformanceScorer.CsPerMinute(player, match) >= 8.5) return FlavorCategory.Farm;
        if (PerformanceScorer.VisionPerMinute(player, match) >= 2) return FlavorCategory.Vision;
        return player.Win ? FlavorCategory.Win : FlavorCategory.Loss;
    }

    public static string Get(MatchDto match, MatchParticipant player, PerformanceBadge badge)
    {
        var phrases = Phrases[Categorize(match, player, badge)];
        return phrases[TextUtils.StableHash(match.Metadata.MatchId + player.Puuid) % (uint)phrases.Length];
    }
}
