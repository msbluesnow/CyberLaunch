namespace CyberLaunch.Core.Search;

/// <summary>
/// Pure-C# bidirectional ANSI QWERTY ↔ Russian ЙЦУКЕН converter used as fallback and in platform-independent unit tests.
/// </summary>
public sealed class QwertyCyrillicLayoutConverter : IKeyboardLayoutConverter
{
    private const string EnChars = "`qwertyuiop[]asdfghjkl;'zxcvbnm,.~QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>@#$^&/";
    private const string RuChars = "ёйцукенгшщзхъфывапролджэячсмитьбюЁЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ\"№;:?.";

    private static readonly Dictionary<char, char> EnToRu = BuildMap(EnChars, RuChars);
    private static readonly Dictionary<char, char> RuToEn = BuildMap(RuChars, EnChars);

    public IReadOnlyList<string> ExpandAcrossInstalledLayouts(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var results = new List<string>(3) { query };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { query };

        TryAddVariant(query, EnToRu, results, seen);
        TryAddVariant(query, RuToEn, results, seen);
        return results;
    }

    private static void TryAddVariant(
        string query,
        IReadOnlyDictionary<char, char> map,
        List<string> results,
        HashSet<string> seen)
    {
        var chars = new char[query.Length];
        var changed = false;

        for (var i = 0; i < query.Length; i++)
        {
            var ch = query[i];
            if (map.TryGetValue(ch, out var mapped))
            {
                chars[i] = mapped;
                changed = true;
            }
            else
            {
                chars[i] = ch;
            }
        }

        if (!changed)
        {
            return;
        }

        var converted = new string(chars);
        if (!string.IsNullOrWhiteSpace(converted) && seen.Add(converted))
        {
            results.Add(converted);
        }
    }

    private static Dictionary<char, char> BuildMap(string from, string to)
    {
        var len = Math.Min(from.Length, to.Length);
        var map = new Dictionary<char, char>(len);
        for (var i = 0; i < len; i++)
        {
            map.TryAdd(from[i], to[i]);
        }

        return map;
    }
}
