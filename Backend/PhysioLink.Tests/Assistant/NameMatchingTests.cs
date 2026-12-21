using PhysioLink.Application.Common;
using static PhysioLink.Application.Common.NameMatching;

namespace PhysioLink.Tests.Assistant;

// How a typed or spoken name finds a patient. No database: NameMatching is pure.
public class NameMatchingTests
{
    private static readonly string[] Clinic =
    [
        "أحمد خليل", "Ahmad Saleh", "Mayra Handal", "محمد عودة", "Mahmoud Darwish",
        "فاطمة الزهراء", "Sarah Khoury", "يوسف حداد", "Hussein Ali", "عبدالله نصار"
    ];

    private static Result<string> Search(string query) => Find(Clinic, n => n, query);

    [Theory]
    [InlineData("أحمد خليل", "أحمد خليل")]     // as stored
    [InlineData("احمد خليل", "أحمد خليل")]      // no hamza
    [InlineData("أَحْمَد خليل", "أحمد خليل")]   // with harakat
    [InlineData("احـــمد خليل", "أحمد خليل")]   // with tatweel
    [InlineData("فاطمه", "فاطمة الزهراء")]      // ha for ta marbuta
    [InlineData("mayra handal", "Mayra Handal")]
    [InlineData("HANDAL MAYRA", "Mayra Handal")] // any case, any order
    public void Spellings_of_the_stored_name_are_exact(string query, string expected)
    {
        var result = Search(query);
        Assert.Equal(MatchKind.Exact, result.Kind);
        Assert.Equal(expected, Assert.Single(result.Items));
    }

    [Theory]
    [InlineData("may", "Mayra Handal")]
    [InlineData("may hand", "Mayra Handal")]
    [InlineData("عبدال", "عبدالله نصار")]
    public void The_start_of_a_name_is_a_partial_match(string query, string expected)
    {
        var result = Search(query);
        Assert.Equal(MatchKind.Partial, result.Kind);
        Assert.Equal(expected, Assert.Single(result.Items));
    }

    [Theory]
    [InlineData("Ahmed Khalil", "أحمد خليل")]   // English for an Arabic name
    [InlineData("Mohammad Odeh", "محمد عودة")]
    [InlineData("Muhammad", "محمد عودة")]
    [InlineData("Yousef Haddad", "يوسف حداد")]
    [InlineData("Abdullah", "عبدالله نصار")]
    [InlineData("Fatima", "فاطمة الزهراء")]
    [InlineData("سارة خوري", "Sarah Khoury")]   // Arabic for an English name
    [InlineData("مايرا", "Mayra Handal")]
    [InlineData("Hussain", "Hussein Ali")]
    public void Another_spelling_or_script_is_a_similar_match(string query, string expected)
    {
        var result = Search(query);
        Assert.Equal(MatchKind.Similar, result.Kind);
        Assert.Contains(expected, result.Items);
    }

    [Fact]
    public void Two_patients_with_the_name_both_come_back()
    {
        // Ahmad Saleh is typed as stored; أحمد خليل only sounds the same.
        var typed = Search("Ahmad");
        Assert.Equal(MatchKind.Exact, typed.Kind);
        Assert.Equal(["Ahmad Saleh"], typed.Items);

        // "Ahmed" matches neither as typed, so both come back as similar and Sina has to ask.
        var spoken = Search("Ahmed");
        Assert.Equal(MatchKind.Similar, spoken.Kind);
        Assert.Equal(2, spoken.Total);
        Assert.Contains("Ahmad Saleh", spoken.Items);
        Assert.Contains("أحمد خليل", spoken.Items);
    }

    [Fact]
    public void An_exact_name_hides_names_that_only_sound_like_it()
    {
        // Mohammad and Mahmoud share their consonants, but typing one never brings the other.
        var result = Search("Mahmoud");
        Assert.Equal(MatchKind.Exact, result.Kind);
        Assert.Equal(["Mahmoud Darwish"], result.Items);
    }

    [Theory]
    [InlineData("Rania")]
    [InlineData("رانيا")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("-- !!")]
    public void No_match_is_none(string query)
    {
        var result = Search(query);
        Assert.Equal(MatchKind.None, result.Kind);
        Assert.Equal(0, result.Total);
        Assert.Empty(result.Items);
    }

    [Fact]
    public void At_most_the_maximum_comes_back_with_the_true_total()
    {
        var many = Enumerable.Range(1, 12).Select(i => $"Rami Test{i:00}").ToList();

        var result = Find(many, n => n, "rami", max: 5);

        Assert.Equal(12, result.Total);
        Assert.Equal(5, result.Items.Count);
    }
}
