using System.Text.Json;
using PhysioLink.Application.ClinicalNotes.Templates;

namespace PhysioLink.Tests;

// "Start from previous note" rules, without a database.
public class ClinicalNoteCopyForwardTests
{
    private static Dictionary<string, JsonElement> Copy(TemplateDefinition source, string sourceJson, TemplateDefinition target)
    {
        using var doc = JsonDocument.Parse(sourceJson);
        var json = ClinicalNoteCopyForward.BuildContent(source, doc.RootElement, target);
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
    }

    // Patients' previous notes were written with v1; new ones start on v2.
    [Fact]
    public void A_V1_Soap_Note_Carries_Over_To_V2_Without_Its_Pain_Score()
    {
        const string previous = """
            {"patient_report":"better","pain_today":3,"treatment_details":"STM","next_session_plan":"progress"}
            """;

        var copied = Copy(SoapNoteV1.Definition, previous, SoapNoteV2.Definition);

        Assert.Equal(["next_session_plan", "treatment_details"], copied.Keys.Order());
        Assert.Equal("STM", copied["treatment_details"].GetString());
        Assert.Equal("progress", copied["next_session_plan"].GetString());
    }

    [Fact]
    public void Soap_To_Soap_Copies_Only_CopyForward_Fields()
    {
        var copied = Copy(SoapNoteV1.Definition, """
            {"patient_report":"better","pain_today":3,"assessment":"good","hep_changes":"none",
             "treatment_details":"STM","next_session_plan":"progress","interventions_provided":["heat"]}
            """, SoapNoteV1.Definition);

        Assert.Equal(["interventions_provided", "next_session_plan", "treatment_details"], copied.Keys.Order());
    }

    [Fact]
    public void Empty_Values_Are_Not_Copied()
    {
        var copied = Copy(SoapNoteV1.Definition,
            """{"treatment_details":"  ","next_session_plan":null,"interventions_provided":[]}""",
            SoapNoteV1.Definition);

        Assert.Empty(copied);
    }

    [Fact]
    public void Options_The_New_Form_No_Longer_Has_Are_Dropped()
    {
        var copied = Copy(SoapNoteV1.Definition,
            """{"interventions_provided":["manual_therapy","retired_option","manual_therapy"]}""",
            SoapNoteV1.Definition);

        Assert.Equal(["manual_therapy"], copied["interventions_provided"].EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public void A_Field_Whose_Type_Changed_Is_Not_Copied()
    {
        // A hypothetical older form where treatment_details was a one-line text field.
        var older = SoapNoteV1.Definition with
        {
            Version = 0,
            Sections = SoapNoteV1.Definition.Sections
                .Select(s => s with
                {
                    Fields = s.Fields.Select(f => f.Key == "treatment_details" ? f with { Type = FieldTypes.Text } : f).ToList()
                })
                .ToList()
        };

        var copied = Copy(older, """{"treatment_details":"STM","next_session_plan":"progress"}""", SoapNoteV1.Definition);

        Assert.Equal(["next_session_plan"], copied.Keys);
    }

    [Fact]
    public void A_Value_That_Fails_The_New_Form_Is_Skipped()
    {
        var copied = Copy(SoapNoteV1.Definition,
            $$"""{"treatment_details":"{{new string('a', 5000)}}","next_session_plan":"progress"}""",
            SoapNoteV1.Definition);

        Assert.Equal(["next_session_plan"], copied.Keys);
    }

    [Fact]
    public void Assessment_To_Soap_Copies_Nothing_Without_Shared_Keys()
    {
        var copied = Copy(InitialAssessmentV1.Definition,
            """{"chief_complaint":"knee pain","plan_details":"6 sessions"}""",
            SoapNoteV1.Definition);

        Assert.Empty(copied);
    }

    [Fact]
    public void Copied_Content_Always_Passes_Draft_Validation()
    {
        using var doc = JsonDocument.Parse("""{"treatment_details":"STM","interventions_provided":["heat","gone"]}""");
        var json = ClinicalNoteCopyForward.BuildContent(SoapNoteV1.Definition, doc.RootElement, SoapNoteV1.Definition);

        using var copied = JsonDocument.Parse(json);
        Assert.Empty(ClinicalNoteContentValidator.Validate(SoapNoteV1.Definition, copied.RootElement, forSigning: false));
    }
}
