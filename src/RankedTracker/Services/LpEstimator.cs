namespace RankedTracker.Services;

/// <summary>Riot ne donne que le total des LP : répartition estimée entre plusieurs parties.</summary>
public static class LpEstimator
{
    private const int Base = 20;
    private const int MaxOffset = 12;

    /// <param name="total">Variation de LP sur l'ensemble des parties.</param>
    /// <param name="wins">Résultats dans l'ordre chronologique.</param>
    /// <returns>Un delta par partie, de somme exacte ; null si aucune répartition plausible n'existe.</returns>
    public static int[]? Estimate(int total, IReadOnlyList<bool> wins)
    {
        var count = wins.Count;
        if (count == 0)
            return null;

        // Victoire = 20 + x, défaite = -(20 - x) : total = 20 (w - l) + x (w + l).
        var rest = total - Base * (2 * wins.Count(w => w) - count);
        if (Math.Abs((long)rest) > (long)MaxOffset * count)
            return null;

        var offset = (int)Math.Floor(rest / (double)count);
        var extra = rest - offset * count;
        return wins.Select((win, i) => (win ? Base : -Base) + offset + (i >= count - extra ? 1 : 0)).ToArray();
    }
}
