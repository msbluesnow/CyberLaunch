using System.Text;

namespace CyberLaunch.Core.Search;

/// <summary>
/// Case-insensitive, Unicode-aware (EN/RU/...) fuzzy scorer for launcher search.
/// Tiers (higher is better, tiers never overlap):
/// exact (1000) &gt; starts-with (800..899) &gt; word-boundary / acronym / multi-token (500..699)
/// &gt; substring (300..399) &gt; subsequence (100..299). Zero means no match.
/// </summary>
public static class FuzzyMatcher
{
    public const double ExactScore = 1000.0;
    public const double PrefixBase = 800.0;
    public const double WordPrefixBase = 650.0;
    public const double MultiTokenBase = 620.0;
    public const double AcronymPrefixBase = 600.0;
    public const double AcronymSubsequenceBase = 520.0;
    public const double SubstringBase = 300.0;
    public const double SubsequenceBase = 100.0;

    public static double Score(string? query, string? candidate)
    {
        var q = Normalize(query);
        var c = Normalize(candidate);
        if (q.Length == 0 || c.Length == 0)
        {
            return 0.0;
        }

        if (string.Equals(q, c, StringComparison.Ordinal))
        {
            return ExactScore;
        }

        var coverage = (double)q.Length / c.Length; // 0..1

        if (c.StartsWith(q, StringComparison.Ordinal))
        {
            return PrefixBase + (99.0 * coverage);
        }

        var words = SplitWords(candidate!);

        if (words.Count > 1 && words.Skip(1).Any(w => w.StartsWith(q, StringComparison.Ordinal)))
        {
            return WordPrefixBase + (49.0 * coverage);
        }

        var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length > 1 && MatchesTokensAsWordPrefixes(tokens, words))
        {
            return MultiTokenBase + (29.0 * coverage);
        }

        if (words.Count > 1 && q.Length >= 2 && !q.Contains(' '))
        {
            var initials = string.Concat(words.Select(w => w[0]));
            if (initials.StartsWith(q, StringComparison.Ordinal))
            {
                return AcronymPrefixBase + (49.0 * q.Length / initials.Length);
            }

            if (IsSubsequence(q, initials))
            {
                return AcronymSubsequenceBase + (49.0 * q.Length / initials.Length);
            }
        }

        var index = c.IndexOf(q, StringComparison.Ordinal);
        if (index >= 0)
        {
            var positionBonus = 30.0 * (1.0 - ((double)index / c.Length));
            return SubstringBase + (60.0 * coverage) + positionBonus;
        }

        return ScoreSubsequence(q.Replace(" ", string.Empty, StringComparison.Ordinal), c);
    }

    /// <summary>Lower-cases (invariant), folds 'ё' to 'е', trims and collapses whitespace.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        var lastWasSpace = false;
        foreach (var ch in text.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    sb.Append(' ');
                }

                lastWasSpace = true;
                continue;
            }

            lastWasSpace = false;
            var lower = char.ToLowerInvariant(ch);
            sb.Append(lower == 'ё' ? 'е' : lower);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Splits a display name into lower-cased words on non-alphanumeric separators and camelCase / letter-digit boundaries.
    /// </summary>
    public static IReadOnlyList<string> SplitWords(string text)
    {
        var words = new List<string>();
        var current = new StringBuilder();

        void Flush()
        {
            if (current.Length > 0)
            {
                words.Add(Normalize(current.ToString()));
                current.Clear();
            }
        }

        char prev = '\0';
        foreach (var ch in text)
        {
            if (!char.IsLetterOrDigit(ch))
            {
                Flush();
                prev = '\0';
                continue;
            }

            var boundary = current.Length > 0 && (
                (char.IsUpper(ch) && char.IsLower(prev)) ||
                (char.IsDigit(ch) != char.IsDigit(prev)));
            if (boundary)
            {
                Flush();
            }

            current.Append(ch);
            prev = ch;
        }

        Flush();
        return words;
    }

    private static bool MatchesTokensAsWordPrefixes(string[] tokens, IReadOnlyList<string> words)
    {
        var wordIndex = 0;
        foreach (var token in tokens)
        {
            var found = false;
            while (wordIndex < words.Count)
            {
                if (words[wordIndex++].StartsWith(token, StringComparison.Ordinal))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSubsequence(string needle, string haystack)
    {
        var j = 0;
        for (var i = 0; i < haystack.Length && j < needle.Length; i++)
        {
            if (haystack[i] == needle[j])
            {
                j++;
            }
        }

        return j == needle.Length;
    }

    private static double ScoreSubsequence(string q, string c)
    {
        if (q.Length == 0)
        {
            return 0.0;
        }

        var qi = 0;
        var consecutive = 0;
        var boundaryHits = 0;
        var firstIndex = -1;
        var lastMatch = -2;

        for (var ci = 0; ci < c.Length && qi < q.Length; ci++)
        {
            if (c[ci] != q[qi])
            {
                continue;
            }

            if (firstIndex < 0)
            {
                firstIndex = ci;
            }

            if (ci == lastMatch + 1)
            {
                consecutive++;
            }

            if (ci == 0 || !char.IsLetterOrDigit(c[ci - 1]))
            {
                boundaryHits++;
            }

            lastMatch = ci;
            qi++;
        }

        if (qi < q.Length)
        {
            return 0.0;
        }

        var span = lastMatch - firstIndex + 1;
        var compactness = (double)q.Length / Math.Max(q.Length, span);           // 0..1
        var consecutiveRatio = q.Length > 1 ? (double)consecutive / (q.Length - 1) : 1.0; // 0..1
        var boundaryRatio = (double)boundaryHits / q.Length;                    // 0..1
        var coverage = (double)q.Length / c.Length;                              // 0..1

        return SubsequenceBase
            + (70.0 * compactness)
            + (60.0 * consecutiveRatio)
            + (40.0 * boundaryRatio)
            + (29.0 * coverage);
    }
}
