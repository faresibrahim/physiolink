using System.Text.Json;
using PhysioLink.AdminPanel;
using PhysioLink.Application.ClinicalNotes.Templates;

namespace PhysioLink.Tests;

// initial_assessment v4: the body illustration under "Referral & diagnosis". No database.
public class ClinicalNoteV4FormTests
{
    private static readonly TemplateDefinition Assessment = InitialAssessmentV4.Definition;

    private static (Section Section, Field Field) BodyMap =>
        Assessment.AllFields().Single(e => e.Field.Key == "body_map");

    private static Dictionary<string, string[]> Validate(string json, bool forSigning = false) =>
        ClinicalNoteContentValidator.Validate(Assessment, JsonDocument.Parse(json).RootElement, forSigning);

    [Fact]
    public void V4_Only_Adds_The_Body_Map_To_Referral_And_Diagnosis()
    {
        var v3 = InitialAssessmentV3.Definition.AllFields().Select(e => $"{e.Section.Key}.{e.Field.Key}").ToList();
        var v4 = Assessment.AllFields().Select(e => $"{e.Section.Key}.{e.Field.Key}").ToList();

        Assert.Equal(v3, v4.Where(k => k != "header.body_map"));
        Assert.Contains("header.body_map", v4);
        Assert.Equal(FieldTypes.BodyMap, BodyMap.Field.Type);
        Assert.False(BodyMap.Field.RequiredToSign);
    }

    // A shape with no option couldn't be saved; an option with no shape couldn't be tapped.
    [Fact]
    public void Every_Shape_On_The_Illustration_Is_An_Option_And_Every_Option_Has_A_Shape()
    {
        var options = BodyMap.Field.Options!.Select(o => o.Value).Order();
        var shapes = BodyMapArt.Views.SelectMany(v => v.Areas.Concat(v.Muscles)).Select(s => s.Value).Distinct().Order();

        Assert.Equal(options, shapes);
    }

    [Fact]
    public void Side_Views_Only_Show_Their_Own_Side()
    {
        foreach (var side in new[] { "right", "left" })
        {
            var view = BodyMapArt.Views.Single(v => v.Key == side);
            Assert.All(view.Areas.Concat(view.Muscles).Where(s => s.Value != "head"), s => Assert.EndsWith("_" + side, s.Value));
        }
    }

    [Fact]
    public void Highlighted_Muscles_Are_A_List_Of_Known_Values()
    {
        Assert.Empty(Validate("""{"body_map":["biceps_right","knee_left","head"]}"""));
        Assert.Empty(Validate("""{"body_map":null}"""));
        Assert.Equal("header.body_map", Assert.Single(Validate("""{"body_map":["tail"]}""")).Key);
        Assert.Equal("header.body_map", Assert.Single(Validate("""{"body_map":["head","head"]}""")).Key);
        Assert.Equal("header.body_map", Assert.Single(Validate("""{"body_map":"head"}""")).Key);
    }
}
