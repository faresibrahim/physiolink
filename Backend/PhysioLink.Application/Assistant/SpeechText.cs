using System.Text;
using System.Text.RegularExpressions;

namespace PhysioLink.Application.Assistant;

// An answer as it should be read aloud: no asterisks, hashes or bullets, a pause after
// each line, and not longer than anyone would listen to.
public static partial class SpeechText
{
    public const int MaxLength = 1500;

    // Ends of sentences, Arabic ones included.
    private const string Stops = ".!?؟…";

    public static string Plain(string answer)
    {
        var spoken = new StringBuilder();
        foreach (var raw in answer.Split('\n'))
        {
            var line = LineStart().Replace(raw, "");
            line = line.Replace("**", "").Replace("`", "");
            // Control characters aren't allowed in SSML; surrogates are emoji.
            line = new string(line.Where(c => !char.IsControl(c) && !char.IsSurrogate(c) && c < '\uFFFE').ToArray()).Trim();
            if (line.Length == 0) continue;

            if (spoken.Length > 0) spoken.Append(' ');
            spoken.Append(line);
            if (!Stops.Contains(line[^1]) && line[^1] is not (':' or ',' or '،' or '؛' or ';')) spoken.Append('.');
        }

        return Shorten(spoken.ToString());
    }

    // Which voice reads it: the language most of the letters are in. An Arabic answer can
    // name exercises in English, and the other way round.
    public static bool IsArabic(string text) =>
        text.Count(c => c is >= '\u0621' and <= '\u064A') >= Math.Max(1, text.Count(char.IsAsciiLetter));

    // Cut at the end of a sentence, or of a word when there is none.
    private static string Shorten(string text)
    {
        if (text.Length <= MaxLength) return text;
        var cut = text[..MaxLength];
        var stop = cut.LastIndexOfAny(Stops.ToCharArray());
        if (stop > 0) return cut[..(stop + 1)];
        var space = cut.LastIndexOf(' ');
        return space > 0 ? cut[..space] : cut;
    }

    // "# ", "- ", "* ", "• " at the start of a line. Numbers ("1. ") are read.
    [GeneratedRegex(@"^\s*(?:#{1,6}|[-*•])\s+")]
    private static partial Regex LineStart();
}
