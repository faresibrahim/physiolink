using System.Text.Json;
using PhysioLink.Application.ClinicalNotes.Templates;

namespace PhysioLink.Tests;

// initial_assessment v5: typed onset date, whole-number VAS, "Nature of pain".
// soap_note v4: the same whole-number VAS. No database.
public class ClinicalNoteV5FormTests
{
    private static readonly TemplateDefinition Assessment = InitialAssessmentV5.Definition;

    private static Field FieldOf(TemplateDefinition template, string key) =>
        template.AllFields().Single(e => e.Field.Key == key).Field;

    private static Dictionary<string, string[]> Validate(TemplateDefinition template, string json) =>
        ClinicalNoteContentValidator.Validate(template, JsonDocument.Parse(json).RootElement, forSigning: false);

    private static List<(string Key, string Json)> Fields(TemplateDefinition t) =>
        t.AllFields().Select(e => ($"{e.Section.Key}.{e.Field.Key}", JsonSerializer.Serialize(e.Field))).ToList();

    [Fact]
    public void Soap_V4_Changes_Only_The_Vas()
    {
        var v3 = Fields(SoapNoteV3.Definition);
        var v4 = Fields(SoapNoteV4.Definition);

        Assert.Equal(v3.Select(f => f.Key), v4.Select(f => f.Key));
        Assert.Equal(["subjective.pain_vas"], v4.Except(v3).Select(f => f.Key));
        Assert.Empty(Validate(SoapNoteV4.Definition, """{"pain_vas":60}"""));
        Assert.NotEmpty(Validate(SoapNoteV4.Definition, """{"pain_vas":64}"""));
        Assert.Empty(Validate(SoapNoteV3.Definition, """{"pain_vas":64}"""));
    }

    [Fact]
    public void V5_Changes_Only_The_Three_Subjective_Fields()
    {
        var v4 = Fields(InitialAssessmentV4.Definition);
        var v5 = Fields(Assessment);

        Assert.Equal(v4.Select(f => f.Key), v5.Select(f => f.Key));
        Assert.Equal(["subjective.onset_date", "subjective.pain_vas", "subjective.pain_quality"], v5.Except(v4).Select(f => f.Key));
    }

    [Fact]
    public void Onset_Date_Is_Typed()
    {
        Assert.Equal(FieldTypes.Text, FieldOf(Assessment, "onset_date").Type);
        Assert.Empty(Validate(Assessment, """{"onset_date":"قبل أسبوعين / two weeks ago"}"""));
        Assert.NotEmpty(Validate(InitialAssessmentV4.Definition, """{"onset_date":"two weeks ago"}"""));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(60, true)]
    [InlineData(100, true)]
    [InlineData(64, false)]
    [InlineData(110, false)]
    public void Vas_Takes_Whole_Numbers_Only(int mm, bool valid)
    {
        var errors = Validate(Assessment, $$"""{"pain_vas":{{mm}}}""");

        Assert.Equal(valid ? [] : ["subjective.pain_vas"], errors.Keys);
    }

    // Notes already written on v4 keep their decimals.
    [Fact]
    public void V4_Still_Takes_Every_Mark() =>
        Assert.Empty(Validate(InitialAssessmentV4.Definition, """{"pain_vas":64}"""));

    [Fact]
    public void Pain_Quality_Is_Called_Nature_Of_Pain_With_The_Same_Choices()
    {
        var before = FieldOf(InitialAssessmentV4.Definition, "pain_quality");
        var now = FieldOf(Assessment, "pain_quality");

        Assert.Equal("Nature of pain", now.LabelEn);
        Assert.Equal("طبيعة الألم", now.LabelAr);
        Assert.Equal(before.Options!, now.Options!);
    }

    [Fact]
    public void Step_On_Another_Field_Type_Is_Reported()
    {
        var section = Assessment.Sections[0];
        var broken = Assessment with
        {
            Sections = [section with { Fields = [new Field { Key = "x", Type = FieldTypes.Number, LabelEn = "x", LabelAr = "x", Step = 10 }] }]
        };

        Assert.Single(ClinicalNoteTemplateRegistry.Check([broken]));
    }
}
