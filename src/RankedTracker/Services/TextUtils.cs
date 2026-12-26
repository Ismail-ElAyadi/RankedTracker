using System.Globalization;
using System.Text;

namespace RankedTracker.Services;

public static class TextUtils
{
    public static string EscapeMarkdown(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\\' or '*' or '_' or '~' or '`' or '|' or '>' or '[' or ']' or '(' or ')' or '#' or '<' or '@')
                builder.Append('\\');
            builder.Append(c);
        }
        return builder.ToString();
    }

    /// <summary>Coupe sans casser un caractère composé (emoji, accent combiné).</summary>
    public static string Truncate(string text, int max)
    {
        if (text.Length <= max)
            return text;
        if (max <= 1)
            return max == 1 ? "…" : "";

        var builder = new StringBuilder(max);
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            if (builder.Length + element.Length > max - 1)
                break;
            builder.Append(element);
        }
        return builder.Append('…').ToString();
    }

    public static string Duration(TimeSpan duration) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)duration.TotalMinutes}m {duration.Seconds:00}s");

    public static string Thousands(int value) =>
        string.Create(CultureInfo.InvariantCulture, $"{value / 1000.0:0.0}k");

    /// <summary>FNV-1a : stable d'un lancement à l'autre, contrairement à string.GetHashCode.</summary>
    public static uint StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(text))
            hash = unchecked((hash ^ b) * 16777619u);
        return hash;
    }
}
