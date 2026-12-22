using System.Globalization;
using System.Text;

namespace PhysioLink.Application.Common;

// Finds people by a name someone typed or said, the way staff actually write names:
// Arabic with or without hamza and diacritics, English in any case, and either script for
// the same person (Ahmad / Ahmed / أحمد / احمد). Matching runs in memory over the names in
// scope; a clinic has hundreds of patients, not millions.
public static class NameMatching
{
    // How close the best matches are. Only the best tier comes back, so a spelling guess
    // never crowds out a name that was typed exactly.
    public enum MatchKind { None = 0, Similar = 1, Partial = 2, Exact = 3 }

    public sealed record Result<T>(MatchKind Kind, int Total, IReadOnlyList<T> Items);

    public static Result<T> Find<T>(IEnumerable<T> people, Func<T, string> fullName, string? query, int max = 5)
    {
        var queryWords = Words(query);
        if (queryWords.Count == 0) return new(MatchKind.None, 0, []);
        var querySkeletons = queryWords.Select(Skeleton).ToList();

        var scored = people
            .Select(p => (Person: p, Name: fullName(p), Kind: Compare(queryWords, querySkeletons, Words(fullName(p)))))
            .Where(x => x.Kind != MatchKind.None)
            .ToList();
        if (scored.Count == 0) return new(MatchKind.None, 0, []);

        var best = scored.Max(x => x.Kind);
        var top = scored.Where(x => x.Kind == best)
            .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new(best, top.Count, top.Take(max).Select(x => x.Person).ToList());
    }

    private static MatchKind Compare(List<string> query, List<string> querySkeletons, List<string> name)
    {
        if (name.Count == 0) return MatchKind.None;

        // Every word typed is a whole word of the name, in any order: "Handal Mayra".
        if (query.All(name.Contains)) return MatchKind.Exact;

        // Every word typed starts a word of the name: "may hand", "احم".
        if (query.All(q => name.Any(n => n.StartsWith(q, StringComparison.Ordinal))))
            return MatchKind.Partial;

        // The same consonants: other spellings and the other script.
        var nameSkeletons = name.Select(Skeleton).ToList();
        if (querySkeletons.All(q => q.Length > 0 && nameSkeletons.Any(n =>
                n == q || (q.Length >= 3 && n.StartsWith(q, StringComparison.Ordinal)))))
            return MatchKind.Similar;

        return MatchKind.None;
    }

    // Lower case, no diacritics, one spelling per Arabic letter, split into words.
    public static List<string> Words(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark) continue;   // Latin accents and Arabic harakat
            if (ch == '\u0640') continue;                                // tatweel
            sb.Append(ch switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                'ؤ' => 'و',
                'ئ' => 'ي',
                _ when char.IsLetterOrDigit(ch) => char.ToLowerInvariant(ch),
                _ => ' '
            });
        }
        return sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    // A word reduced to its consonants in Latin letters, so that Ahmad, Ahmed and احمد all
    // become "hmd", and Mohammad, Muhammad and محمد "mhmd". Rough on purpose: it only
    // decides what counts as "similar", and the caller asks the user before acting on it.
    public static string Skeleton(string word)
    {
        // A final h after a vowel, or a final ه (ة is folded into it), is usually the silent
        // ending: Sarah / سارة, Abdullah / عبدالله. Short words keep it (Taha / طه).
        if (word.Length > 2 && (word[^1] == 'ه' || (word[^1] == 'h' && "aeiou".Contains(word[^2]))))
            word = word[..^1];

        var sb = new StringBuilder(word.Length);
        for (var i = 0; i < word.Length; i++)
        {
            var first = i == 0;
            sb.Append(word[i] switch
            {
                // Arabic: long vowels and ain drop out like Latin vowels; w and y only start a word.
                'ا' or 'ع' or 'ء' => "",
                'و' => first ? "w" : "",
                'ي' => first ? "y" : "",
                'ب' => "b", 'ت' or 'ط' => "t", 'ث' => "th", 'ج' => "j", 'ح' or 'ه' => "h",
                'خ' => "kh", 'د' or 'ض' => "d", 'ذ' => "dh", 'ر' => "r", 'ز' or 'ظ' => "z",
                'س' or 'ص' => "s", 'ش' => "sh", 'غ' => "gh", 'ف' => "f", 'ق' or 'ك' => "k",
                'ل' => "l", 'م' => "m", 'ن' => "n",
                // Latin: vowels drop out; w and y only start a word; q and c are written k too.
                'a' or 'e' or 'i' or 'o' or 'u' => "",
                'w' or 'y' => first ? word[i].ToString() : "",
                'q' or 'c' => "k",
                _ => word[i].ToString()
            });
        }

        // Doubled letters (Mohammad, Hussein, Abdullah) count once.
        var collapsed = new StringBuilder(sb.Length);
        foreach (var ch in sb.ToString())
            if (collapsed.Length == 0 || collapsed[^1] != ch) collapsed.Append(ch);
        return collapsed.ToString();
    }
}
