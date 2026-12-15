using System.Text.Json;
using System.Text.Json.Nodes;
using PhysioLink.Application.ClinicalNotes.Templates;

namespace PhysioLink.Tests;

// The v3 forms, from the physiotherapists' feedback on v2: more referral sources, the
// pain scale called "VAS Scale", behavior of symptoms by time of day, special tests per
// body region, response to treatment in the SOAP assessment, and home exercises filled
// in from the patient's assigned exercises. No database.
public class ClinicalNoteV3FormTests
{
    private static readonly TemplateDefinition Assessment = InitialAssessmentV3.Definition;
    private static readonly TemplateDefinition Soap = SoapNoteV3.Definition;

    private static Field FieldOf(TemplateDefinition t, string key) =>
        t.AllFields().Single(e => e.Field.Key == key).Field;

    private static string SectionOf(TemplateDefinition t, string key) =>
        t.AllFields().Single(e => e.Field.Key == key).Section.Key;

    private static JsonElement Json(JsonNode node) => JsonDocument.Parse(node.ToJsonString()).RootElement;

    [Fact]
    public void Assessment_V3_Changes_Only_What_The_Physiotherapists_Asked_For()
    {
        var v2 = InitialAssessmentV2.Definition.AllFields().Select(e => e.Field.Key).ToList();
        var v3 = Assessment.AllFields().Select(e => e.Field.Key).ToList();

        Assert.Equal(["pattern_24h", "special_tests"], v2.Except(v3).Order());
        Assert.Equal(["joint_tests", "special_tests_notes", "symptom_behavior"], v3.Except(v2).Order());
    }

    [Fact]
    public void Referral_Source_Offers_More_Options_Than_V2_Without_Losing_Any()
    {
        var v2 = FieldOf(InitialAssessmentV2.Definition, "referral_source").Options!.Select(o => o.Value).ToList();
        var v3 = FieldOf(Assessment, "referral_source").Options!.Select(o => o.Value).ToList();

        Assert.Empty(v2.Except(v3));
        Assert.True(v3.Count > v2.Count + 4);
        Assert.Contains("orthopedic", v3);
        Assert.Contains("gp", v3);
    }

    [Theory]
    [InlineData("initial_assessment")]
    [InlineData("soap_note")]
    public void The_One_Pain_Scale_Is_Called_VAS_Scale(string key)
    {
        var template = key == "soap_note" ? Soap : Assessment;
        var vas = FieldOf(template, "pain_vas");

        Assert.Equal(FieldTypes.Vas, vas.Type);
        Assert.Equal("VAS Scale", vas.LabelEn);
        Assert.Equal(PromoteTargets.PainScore, vas.PromoteTo);
        Assert.Single(template.AllFields(), e => e.Field.Type is FieldTypes.Vas or FieldTypes.Scale);
    }

    [Fact]
    public void Behavior_Of_Symptoms_Has_A_Part_For_Morning_Afternoon_And_Evening()
    {
        var field = FieldOf(Assessment, "symptom_behavior");

        Assert.Equal(FieldTypes.TextGroup, field.Type);
        Assert.Equal("Behavior of symptoms", field.LabelEn);
        Assert.Equal(["morning", "afternoon", "evening"], field.Options!.Select(o => o.Value));
        Assert.Equal("subjective", SectionOf(Assessment, "symptom_behavior"));
    }

    [Fact]
    public void Special_Tests_Are_Listed_For_Every_Body_Region_Except_Other()
    {
        var tests = FieldOf(Assessment, "joint_tests");
        var regions = FieldOf(Assessment, "body_region").Options!.Select(o => o.Value).ToList();

        Assert.Equal(FieldTypes.RegionTests, tests.Type);
        Assert.Equal("body_region", tests.GroupBy);
        Assert.Equal("objective", SectionOf(Assessment, "joint_tests"));

        var grouped = tests.Options!.GroupBy(o => o.Group).ToDictionary(g => g.Key!, g => g.Count());
        Assert.Equal(regions.Where(r => r != "other").Order(), grouped.Keys.Order());
        Assert.All(grouped.Values, count => Assert.InRange(count, 4, 20));
        Assert.All(tests.Options!, o => Assert.StartsWith(o.Group + "_", o.Value));
    }

    [Fact]
    public void Soap_V3_Moves_Response_To_Treatment_Into_The_Assessment_And_Drops_The_Free_Text_Assessment()
    {
        var v2 = SoapNoteV2.Definition.AllFields().Select(e => e.Field.Key).ToList();
        var v3 = Soap.AllFields().Select(e => e.Field.Key).ToList();

        Assert.Equal(["assessment", "hep_changes"], v2.Except(v3).Order());
        Assert.Equal(["home_exercises"], v3.Except(v2));

        Assert.Equal("assessment", SectionOf(Soap, "response_to_treatment"));
        Assert.Equal(["progress_toward_goals", "response_to_treatment"],
            Soap.Sections.Single(s => s.Key == "assessment").Fields.Select(f => f.Key));
        Assert.DoesNotContain(Soap.Sections.Single(s => s.Key == "objective").Fields, f => f.Key == "response_to_treatment");
    }

    [Fact]
    public void Soap_V3_Can_Be_Signed_With_The_Same_Kind_Of_Content_Plus_Response_To_Treatment()
    {
        Assert.Equal(["next_session_plan", "patient_report", "response_to_treatment"],
            Soap.AllFields().Where(e => e.Field.RequiredToSign).Select(e => e.Field.Key).Order());

        var errors = ClinicalNoteContentValidator.Validate(Soap, Json(new JsonObject
        {
            ["patient_report"] = "better",
            ["response_to_treatment"] = "tolerated well",
            ["next_session_plan"] = "progress"
        }), forSigning: true);

        Assert.Empty(errors);
    }

    [Fact]
    public void Home_Exercises_Are_Not_An_Input_The_Therapist_Fills_In()
    {
        var field = FieldOf(Soap, "home_exercises");

        Assert.Equal(FieldTypes.HomeExercises, field.Type);
        Assert.Equal("plan", SectionOf(Soap, "home_exercises"));
        Assert.False(field.RequiredToSign);
        Assert.False(field.CopyForward);
    }

    // ── content of the new field types ───────────────────────────────────────

    private static Dictionary<string, string[]> ValidateAssessment(string key, JsonNode value) =>
        ClinicalNoteContentValidator.Validate(Assessment, Json(new JsonObject { [key] = value }), forSigning: false);

    [Fact]
    public void Text_Group_Accepts_Its_Parts_And_Rejects_Anything_Else()
    {
        Assert.Empty(ValidateAssessment("symptom_behavior",
            new JsonObject { ["morning"] = "Stiff", ["evening"] = "Eases off" }));

        Assert.Equal(["subjective.symptom_behavior.night"],
            ValidateAssessment("symptom_behavior", new JsonObject { ["night"] = "Wakes" }).Keys);
        Assert.Equal(["subjective.symptom_behavior.morning"],
            ValidateAssessment("symptom_behavior", new JsonObject { ["morning"] = 5 }).Keys);
        Assert.Equal(["subjective.symptom_behavior.morning"],
            ValidateAssessment("symptom_behavior", new JsonObject { ["morning"] = new string('a', 4001) }).Keys);
        Assert.Equal(["subjective.symptom_behavior"], ValidateAssessment("symptom_behavior", "Stiff").Keys);
    }

    [Fact]
    public void Region_Tests_Accept_Known_Tests_With_A_Known_Result()
    {
        Assert.Empty(ValidateAssessment("joint_tests", new JsonObject
        {
            ["shoulder_neer"] = "positive",
            ["knee_lachman"] = "negative",
            ["lumbar_slr"] = "equivocal"
        }));

        Assert.Equal(["objective.joint_tests.shoulder_neer"],
            ValidateAssessment("joint_tests", new JsonObject { ["shoulder_neer"] = "maybe" }).Keys);
        Assert.Equal(["objective.joint_tests.not_a_test"],
            ValidateAssessment("joint_tests", new JsonObject { ["not_a_test"] = "positive" }).Keys);
        Assert.Equal(["objective.joint_tests"], ValidateAssessment("joint_tests", new JsonArray()).Keys);
    }

    [Fact]
    public void Region_Tests_Do_Not_Echo_Values_Back()
    {
        var errors = ValidateAssessment("joint_tests", new JsonObject { ["shoulder_neer"] = "secret-patient-detail" });

        Assert.DoesNotContain("secret-patient-detail", string.Join(" ", errors.Values.SelectMany(m => m)));
    }

    [Fact]
    public void Home_Exercises_Content_Must_Be_A_Short_List_Of_Rows()
    {
        Assert.Empty(ClinicalNoteContentValidator.Validate(Soap, Json(new JsonObject
        {
            ["home_exercises"] = new JsonArray(new JsonObject { ["exercise"] = "Squat", ["sets"] = 3 })
        }), forSigning: false));

        Assert.Equal(["plan.home_exercises"], ClinicalNoteContentValidator.Validate(Soap, Json(new JsonObject
        {
            ["home_exercises"] = "Squats"
        }), forSigning: false).Keys);
        Assert.Equal(["plan.home_exercises"], ClinicalNoteContentValidator.Validate(Soap, Json(new JsonObject
        {
            ["home_exercises"] = new JsonArray("Squat")
        }), forSigning: false).Keys);
    }

    // ── startup self-check of the new types ──────────────────────────────────

    private static TemplateDefinition WithExtraField(TemplateDefinition template, string sectionKey, Field field) =>
        template with
        {
            Sections = template.Sections
                .Select(s => s.Key == sectionKey ? s with { Fields = [.. s.Fields, field] } : s)
                .ToList()
        };

    [Fact]
    public void Region_Tests_Must_Be_Grouped_By_A_Multiselect_Of_The_Same_Template()
    {
        var option = new FieldOption { Value = "knee_x", LabelEn = "X", LabelAr = "س", Group = "knee" };

        var noSource = WithExtraField(Assessment, "objective", new Field
        {
            Key = "extra_tests", Type = FieldTypes.RegionTests, LabelEn = "Tests", LabelAr = "اختبارات",
            GroupBy = "no_such_field", Options = [option]
        });
        var notMultiselect = WithExtraField(Assessment, "objective", new Field
        {
            Key = "extra_tests", Type = FieldTypes.RegionTests, LabelEn = "Tests", LabelAr = "اختبارات",
            GroupBy = "side", Options = [option]
        });
        var unknownGroup = WithExtraField(Assessment, "objective", new Field
        {
            Key = "extra_tests", Type = FieldTypes.RegionTests, LabelEn = "Tests", LabelAr = "اختبارات",
            GroupBy = "body_region", Options = [option with { Group = "tail" }]
        });
        var good = WithExtraField(Assessment, "objective", new Field
        {
            Key = "extra_tests", Type = FieldTypes.RegionTests, LabelEn = "Tests", LabelAr = "اختبارات",
            GroupBy = "body_region", Options = [option]
        });

        Assert.Single(ClinicalNoteTemplateRegistry.Check([noSource]));
        Assert.Single(ClinicalNoteTemplateRegistry.Check([notMultiselect]));
        Assert.Single(ClinicalNoteTemplateRegistry.Check([unknownGroup]));
        Assert.Empty(ClinicalNoteTemplateRegistry.Check([good]));
    }

    [Fact]
    public void Only_Region_Tests_Have_A_GroupBy_Or_Grouped_Options()
    {
        var grouped = WithExtraField(Soap, "plan", new Field
        {
            Key = "mood", Type = FieldTypes.Select, LabelEn = "Mood", LabelAr = "المزاج",
            Options = [new FieldOption { Value = "a", LabelEn = "A", LabelAr = "أ", Group = "x" }]
        });
        var groupedBy = WithExtraField(Soap, "plan", new Field
        {
            Key = "note", Type = FieldTypes.Text, LabelEn = "Note", LabelAr = "ملاحظة", GroupBy = "patient_report"
        });

        Assert.Single(ClinicalNoteTemplateRegistry.Check([grouped]));
        Assert.Single(ClinicalNoteTemplateRegistry.Check([groupedBy]));
    }

    [Fact]
    public void A_Server_Filled_Field_Cannot_Be_Required_Or_Copied_Forward()
    {
        var required = WithExtraField(Soap, "plan", new Field
        {
            Key = "more_exercises", Type = FieldTypes.HomeExercises, LabelEn = "More", LabelAr = "المزيد", RequiredToSign = true
        });
        var copied = WithExtraField(Soap, "plan", new Field
        {
            Key = "more_exercises", Type = FieldTypes.HomeExercises, LabelEn = "More", LabelAr = "المزيد", CopyForward = true
        });

        Assert.Single(ClinicalNoteTemplateRegistry.Check([required]));
        Assert.Single(ClinicalNoteTemplateRegistry.Check([copied]));
    }

    // A text group needs its parts, like a select needs its options.
    [Fact]
    public void Text_Group_Without_Parts_Fails_At_Startup()
    {
        var broken = WithExtraField(Soap, "plan", new Field
        {
            Key = "parts", Type = FieldTypes.TextGroup, LabelEn = "Parts", LabelAr = "أجزاء"
        });

        Assert.Throws<InvalidOperationException>(() => new ClinicalNoteTemplateRegistry([broken]));
    }
}
