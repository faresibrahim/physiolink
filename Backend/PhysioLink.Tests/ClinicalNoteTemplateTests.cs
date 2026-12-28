using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.API.Controllers.Admin;
using PhysioLink.Application.ClinicalNotes.Templates;
using PhysioLink.Application.DTOs.ClinicalNotes;
using PhysioLink.Domain.Enums;

namespace PhysioLink.Tests;

// Task 1 of clinical notes: the code-defined templates, the registry's startup
// self-check, and content validation. No database.
public class ClinicalNoteTemplateRegistryTests
{
    [Fact]
    public void Published_Templates_Pass_The_Self_Check()
    {
        Assert.Empty(ClinicalNoteTemplateRegistry.Check(ClinicalNoteTemplateRegistry.PublishedTemplates));

        var registry = ClinicalNoteTemplateRegistry.CreateDefault();

        Assert.Equal(2, registry.GetAllLatest().Count);
        Assert.Same(InitialAssessmentV1.Definition, registry.Get("initial_assessment", 1));
        Assert.Same(InitialAssessmentV2.Definition, registry.Get("initial_assessment", 2));
        Assert.Same(InitialAssessmentV3.Definition, registry.Get("initial_assessment", 3));
        Assert.Same(InitialAssessmentV4.Definition, registry.Get("initial_assessment", 4));
        Assert.Same(InitialAssessmentV5.Definition, registry.GetLatest("initial_assessment"));
        Assert.Same(SoapNoteV1.Definition, registry.Get("soap_note", 1));
        Assert.Same(SoapNoteV2.Definition, registry.Get("soap_note", 2));
        Assert.Same(SoapNoteV3.Definition, registry.Get("soap_note", 3));
        Assert.Same(SoapNoteV4.Definition, registry.GetLatest("soap_note"));
        Assert.Same(SoapNoteV4.Definition, registry.GetLatestForNoteType(ClinicalNoteType.SoapNote));
        Assert.Null(registry.Get("soap_note", 99));
        Assert.Null(registry.GetLatest("nope"));
    }

    // Both v2 forms rate pain with one VAS where v1 had 0-10 scales, and change
    // nothing else.
    [Theory]
    [InlineData("initial_assessment", "pain_current")]
    [InlineData("soap_note", "pain_today")]
    public void V2_Forms_Have_One_Pain_Scale_And_Are_Otherwise_V1(string key, string replaced)
    {
        static List<(string Section, string Key, string Type, string En, string Ar, bool Required, bool Copied)> Fields(TemplateDefinition t) =>
            t.AllFields().Select(e => (e.Section.Key, e.Field.Key, e.Field.Type, e.Field.LabelEn, e.Field.LabelAr,
                e.Field.RequiredToSign, e.Field.CopyForward)).ToList();

        string[] pain = ["pain_current", "pain_worst", "pain_best", "pain_today", "pain_vas"];
        var registry = ClinicalNoteTemplateRegistry.CreateDefault();
        var v1 = Fields(registry.Get(key, 1)!);
        var v2 = Fields(registry.Get(key, 2)!);

        Assert.Equal(["pain_vas"], v2.Select(f => f.Key).Intersect(pain));
        Assert.Equal(v1.Where(f => !pain.Contains(f.Key)), v2.Where(f => !pain.Contains(f.Key)));
        Assert.Equal(v1.FindIndex(f => f.Key == replaced), v2.FindIndex(f => f.Key == "pain_vas"));
    }

    [Theory]
    [InlineData("initial_assessment", "interventions")]
    [InlineData("soap_note", "interventions_provided")]
    public void V2_Forms_Offer_Shockwave_And_V1_Forms_Do_Not(string key, string field)
    {
        var registry = ClinicalNoteTemplateRegistry.CreateDefault();
        IReadOnlyList<FieldOption> Options(int version) =>
            registry.Get(key, version)!.AllFields().Single(e => e.Field.Key == field).Field.Options!;

        Assert.DoesNotContain(Options(1), o => o.Value == "shockwave");
        Assert.Contains(Options(2), o => o.Value == "shockwave");
        Assert.Equal(Options(1), Options(2).Where(o => o.Value != "shockwave"));
    }

    [Fact]
    public void Vas_Field_With_Another_Range_Is_Reported()
    {
        var broken = WithExtraField(SoapNoteV1.Definition, "plan",
            new Field { Key = "extra_vas", Type = FieldTypes.Vas, LabelEn = "x", LabelAr = "x", Min = 0, Max = 10 });

        Assert.Single(ClinicalNoteTemplateRegistry.Check([broken]));
    }

    [Fact]
    public void GetLatest_Picks_The_Highest_Version()
    {
        var v2 = SoapNoteV1.Definition with { Version = 2 };
        var registry = new ClinicalNoteTemplateRegistry([SoapNoteV1.Definition, v2]);

        Assert.Same(v2, registry.GetLatest("soap_note"));
        Assert.Same(SoapNoteV1.Definition, registry.Get("soap_note", 1));
    }

    [Fact]
    public void Duplicate_Field_Key_Across_Sections_Fails_At_Startup()
    {
        var broken = WithExtraField(SoapNoteV1.Definition, "plan",
            new Field { Key = "patient_report", Type = FieldTypes.Text, LabelEn = "Dup", LabelAr = "مكرر" });

        var ex = Assert.Throws<InvalidOperationException>(() => new ClinicalNoteTemplateRegistry([broken]));
        Assert.Contains("patient_report", ex.Message);
    }

    [Fact]
    public void Select_Without_Options_Fails_At_Startup()
    {
        var broken = WithExtraField(SoapNoteV1.Definition, "plan",
            new Field { Key = "mood", Type = FieldTypes.Select, LabelEn = "Mood", LabelAr = "المزاج" });

        Assert.Throws<InvalidOperationException>(() => new ClinicalNoteTemplateRegistry([broken]));
    }

    [Fact]
    public void Table_Without_Columns_Fails_At_Startup()
    {
        var broken = WithExtraField(SoapNoteV1.Definition, "plan",
            new Field { Key = "grid", Type = FieldTypes.Table, LabelEn = "Grid", LabelAr = "جدول" });

        Assert.Throws<InvalidOperationException>(() => new ClinicalNoteTemplateRegistry([broken]));
    }

    [Fact]
    public void Missing_Arabic_Label_Fails_At_Startup()
    {
        var broken = WithExtraField(SoapNoteV1.Definition, "plan",
            new Field { Key = "extra", Type = FieldTypes.Text, LabelEn = "Extra", LabelAr = "" });

        Assert.Throws<InvalidOperationException>(() => new ClinicalNoteTemplateRegistry([broken]));
    }

    [Fact]
    public void Same_Version_Defined_Twice_Fails_At_Startup()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new ClinicalNoteTemplateRegistry([SoapNoteV1.Definition, SoapNoteV1.Definition]));
    }

    private static TemplateDefinition WithExtraField(TemplateDefinition template, string sectionKey, Field field) =>
        template with
        {
            Sections = template.Sections
                .Select(s => s.Key == sectionKey ? s with { Fields = [.. s.Fields, field] } : s)
                .ToList()
        };
}

public class ClinicalNoteContentValidatorTests
{
    private static readonly TemplateDefinition Assessment = InitialAssessmentV1.Definition;
    private static readonly TemplateDefinition Soap = SoapNoteV1.Definition;

    // Every field of the initial assessment, filled with a valid value.
    private static JsonObject FullAssessment() => new()
    {
        ["referral_source"] = "physician",
        ["referring_physician"] = "Dr. Haddad",
        ["medical_diagnosis"] = "Lumbar strain",
        ["body_region"] = new JsonArray("lumbar", "hip"),
        ["side"] = "bilateral",
        ["chief_complaint"] = "ألم أسفل الظهر منذ أسبوعين / low back pain",
        ["history_present_condition"] = "Started after lifting.",
        ["onset_date"] = "2026-11-20",
        ["mechanism_of_injury"] = "Lifting",
        ["pain_current"] = 6,
        ["pain_worst"] = 8,
        ["pain_best"] = 2,
        ["pain_quality"] = new JsonArray("aching", "sharp"),
        ["aggravating_factors"] = "Sitting",
        ["easing_factors"] = "Walking",
        ["pattern_24h"] = "Worse in the morning",
        ["past_medical_history"] = "None",
        ["medications"] = "Ibuprofen",
        ["red_flags"] = new JsonArray("none"),
        ["occupation_activity"] = "Office worker",
        ["patient_goals"] = "Sit through a work day",
        ["observation_posture"] = "Reduced lordosis",
        ["palpation"] = "Tender L4-L5",
        ["rom"] = new JsonArray(new JsonObject
        {
            ["joint"] = "Lumbar", ["movement"] = "Flexion", ["side"] = "left",
            ["active_deg"] = 40, ["passive_deg"] = 45.5, ["end_feel_notes"] = "Firm"
        }),
        ["strength_mmt"] = new JsonArray(new JsonObject
        {
            ["muscle"] = "Glute med", ["side"] = "right", ["grade"] = "4-", ["notes"] = null
        }),
        ["special_tests"] = new JsonArray(new JsonObject
        {
            ["test"] = "SLR", ["side"] = "left", ["result"] = "negative"
        }),
        ["neuro_screen"] = "NAD",
        ["outcome_measures"] = new JsonArray(new JsonObject { ["measure"] = "ODI", ["score"] = 32 }),
        ["gait_balance_function"] = "Antalgic gait",
        ["clinical_impression"] = "Mechanical LBP",
        ["problem_list"] = "Pain, reduced ROM",
        ["prognosis"] = "good",
        ["short_term_goals"] = new JsonArray(new JsonObject { ["goal"] = "Pain 3/10", ["target_date"] = "2026-12-24" }),
        ["long_term_goals"] = new JsonArray(new JsonObject { ["goal"] = "Return to gym", ["target_date"] = "2027-02-01" }),
        ["frequency_per_week"] = 2,
        ["duration_weeks"] = 6,
        ["interventions"] = new JsonArray("manual_therapy", "therapeutic_exercise", "home_exercise_program"),
        ["plan_details"] = "Mobilisation + core program",
        ["hep_notes"] = "Daily",
        ["next_review_date"] = "2026-12-31",
    };

    private static JsonElement Json(JsonNode node) => JsonDocument.Parse(node.ToJsonString()).RootElement;

    private static Dictionary<string, string[]> ValidateWith(string key, JsonNode? value, bool forSigning = false)
    {
        var content = FullAssessment();
        content[key] = value;
        return ClinicalNoteContentValidator.Validate(Assessment, Json(content), forSigning);
    }

    [Fact]
    public void Full_Valid_Note_Has_No_Errors_For_Draft_Or_Signing()
    {
        var content = Json(FullAssessment());

        Assert.Empty(ClinicalNoteContentValidator.Validate(Assessment, content, forSigning: false));
        Assert.Empty(ClinicalNoteContentValidator.Validate(Assessment, content, forSigning: true));
    }

    [Fact]
    public void Every_Assessment_Field_Is_Covered_By_The_Full_Note()
    {
        var keys = FullAssessment().Select(p => p.Key).ToHashSet();
        Assert.All(Assessment.AllFields(), e => Assert.Contains(e.Field.Key, keys));
    }

    [Fact]
    public void Empty_Draft_Is_Valid()
    {
        Assert.Empty(ClinicalNoteContentValidator.Validate(Soap, Json(new JsonObject()), forSigning: false));
    }

    [Fact]
    public void Unknown_Key_Is_Rejected()
    {
        var content = FullAssessment();
        content["favourite_colour"] = "blue";

        var errors = ClinicalNoteContentValidator.Validate(Assessment, Json(content), forSigning: false);

        Assert.Equal(["favourite_colour"], errors.Keys);
    }

    [Fact]
    public void Wrong_Type_Is_Rejected_With_A_Section_Qualified_Key()
    {
        var errors = ValidateWith("chief_complaint", 5);

        Assert.Equal(["subjective.chief_complaint"], errors.Keys);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(-1)]
    [InlineData(3.5)]
    public void Scale_Outside_0_To_10_Or_Fractional_Is_Rejected(double score)
    {
        var errors = ValidateWith("pain_current", score);

        Assert.Equal(["subjective.pain_current"], errors.Keys);
    }

    [Fact]
    public void Select_Value_Not_In_Options_Is_Rejected()
    {
        var errors = ValidateWith("prognosis", "excellent");

        Assert.Equal(["assessment.prognosis"], errors.Keys);
    }

    [Fact]
    public void Multiselect_Value_Not_In_Options_Is_Rejected()
    {
        var errors = ValidateWith("body_region", new JsonArray("lumbar", "tail"));

        Assert.Equal(["header.body_region"], errors.Keys);
    }

    [Fact]
    public void Over_Long_Textarea_Is_Rejected()
    {
        Assert.Empty(ValidateWith("chief_complaint", new string('a', 4000)));

        var errors = ValidateWith("chief_complaint", new string('a', 4001));

        Assert.Equal(["subjective.chief_complaint"], errors.Keys);
    }

    [Fact]
    public void Over_Long_Text_Is_Rejected()
    {
        var errors = ValidateWith("medical_diagnosis", new string('a', 301));

        Assert.Equal(["header.medical_diagnosis"], errors.Keys);
    }

    [Fact]
    public void Table_With_51_Rows_Is_Rejected_And_50_Is_Fine()
    {
        static JsonArray Rows(int count) =>
            new(Enumerable.Range(0, count).Select(_ => (JsonNode?)new JsonObject { ["test"] = "SLR" }).ToArray());

        Assert.Empty(ValidateWith("special_tests", Rows(50)));

        var errors = ValidateWith("special_tests", Rows(51));

        Assert.Equal(["objective.special_tests"], errors.Keys);
    }

    [Fact]
    public void Bad_Table_Cell_Is_Reported_With_Row_And_Column()
    {
        var errors = ValidateWith("strength_mmt", new JsonArray(
            new JsonObject { ["muscle"] = "Quads", ["grade"] = "5" },
            new JsonObject { ["muscle"] = "Hamstrings", ["grade"] = "6" }));

        Assert.Equal(["objective.strength_mmt[1].grade"], errors.Keys);
    }

    [Fact]
    public void Unknown_Table_Column_Is_Rejected()
    {
        var errors = ValidateWith("rom", new JsonArray(new JsonObject { ["joint"] = "Knee", ["colour"] = "red" }));

        Assert.Equal(["objective.rom[0].colour"], errors.Keys);
    }

    [Fact]
    public void Invalid_Date_Is_Rejected()
    {
        var errors = ValidateWith("onset_date", "20/11/2026");

        Assert.Equal(["subjective.onset_date"], errors.Keys);
    }

    [Fact]
    public void Number_Out_Of_Range_Is_Rejected()
    {
        var errors = ValidateWith("frequency_per_week", 20);

        Assert.Equal(["plan.frequency_per_week"], errors.Keys);
    }

    [Fact]
    public void Null_Clears_A_Field()
    {
        Assert.Empty(ValidateWith("pain_worst", null));
    }

    [Fact]
    public void Missing_Required_Field_Passes_As_Draft_And_Fails_When_Signing()
    {
        var content = FullAssessment();
        content.Remove("chief_complaint");
        content["plan_details"] = "   ";
        var json = Json(content);

        Assert.Empty(ClinicalNoteContentValidator.Validate(Assessment, json, forSigning: false));

        var errors = ClinicalNoteContentValidator.Validate(Assessment, json, forSigning: true);

        Assert.Equal(
            new[] { "plan.plan_details", "subjective.chief_complaint" },
            errors.Keys.Order().ToArray());
    }

    [Fact]
    public void Empty_Soap_Note_Lists_All_Required_Fields_When_Signing()
    {
        var errors = ClinicalNoteContentValidator.Validate(Soap, Json(new JsonObject()), forSigning: true);

        Assert.Equal(
            new[] { "assessment.assessment", "plan.next_session_plan", "subjective.patient_report" },
            errors.Keys.Order().ToArray());
    }

    [Fact]
    public void Non_Object_Content_Is_Rejected()
    {
        var errors = ClinicalNoteContentValidator.Validate(Soap, JsonDocument.Parse("[]").RootElement, forSigning: false);

        Assert.Equal(["content"], errors.Keys);
    }

    [Fact]
    public void Content_Over_256_KB_Is_Rejected()
    {
        var content = new JsonObject();
        foreach (var key in new[] { "patient_report", "changes_since_last_visit", "treatment_details", "response_to_treatment",
                                    "assessment", "next_session_plan", "hep_changes" })
        {
            content[key] = new string('a', 4000);
        }
        // 50 table rows of Arabic text at the 300-character cell limit. The serializer
        // escapes each Arabic character as \uXXXX, so every field is within its own
        // limit but the whole payload is over 256 KB.
        var arabic = new string('ع', 300);
        content["measurements"] = new JsonArray(Enumerable.Range(0, 50).Select(_ => (JsonNode?)new JsonObject
        {
            ["joint"] = arabic, ["movement"] = arabic, ["end_feel_notes"] = arabic
        }).ToArray());
        var json = Json(content);
        Assert.True(json.GetRawText().Length > FieldLimits.MaxContentBytes);

        var errors = ClinicalNoteContentValidator.Validate(Soap, json, forSigning: false);

        Assert.Equal(["content"], errors.Keys);
    }

    [Fact]
    public void Error_Messages_Never_Echo_The_Submitted_Value()
    {
        const string secret = "patient-private-detail";
        var errors = ValidateWith("prognosis", secret);

        Assert.DoesNotContain(errors.Values.SelectMany(v => v), m => m.Contains(secret));
    }

    [Fact]
    public void PainScore_Is_Extracted_From_The_Promoted_Field()
    {
        Assert.Equal(6, ClinicalNoteContentValidator.ExtractPromoted(Assessment, Json(FullAssessment())).PainScore);
        Assert.Equal(3, ClinicalNoteContentValidator.ExtractPromoted(Soap, Json(new JsonObject { ["pain_today"] = 3 })).PainScore);
        Assert.Equal(0, ClinicalNoteContentValidator.ExtractPromoted(Soap, Json(new JsonObject { ["pain_today"] = 0 })).PainScore);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 0)]
    [InlineData(5, 1)]
    [InlineData(64, 6)]
    [InlineData(65, 7)]
    [InlineData(100, 10)]
    public void PainScore_From_A_Vas_Mark_Is_Rounded_To_0_To_10(int mm, int expected)
    {
        var content = Json(new JsonObject { ["pain_vas"] = mm });

        Assert.Empty(ClinicalNoteContentValidator.Validate(InitialAssessmentV2.Definition, content, forSigning: false));
        Assert.Equal(expected, ClinicalNoteContentValidator.ExtractPromoted(InitialAssessmentV2.Definition, content).PainScore);
    }

    [Theory]
    [InlineData(101)]
    [InlineData(-1)]
    [InlineData(6.4)]
    public void Vas_Outside_0_To_100_Or_Fractional_Is_Rejected(double mark)
    {
        var content = Json(new JsonObject { ["pain_vas"] = mark });

        Assert.Equal(["subjective.pain_vas"], ClinicalNoteContentValidator.Validate(InitialAssessmentV2.Definition, content, forSigning: false).Keys);
        Assert.Null(ClinicalNoteContentValidator.ExtractPromoted(InitialAssessmentV2.Definition, content).PainScore);
    }

    [Fact]
    public void PainScore_Is_Null_When_Missing_Or_Invalid()
    {
        Assert.Null(ClinicalNoteContentValidator.ExtractPromoted(Soap, Json(new JsonObject())).PainScore);
        Assert.Null(ClinicalNoteContentValidator.ExtractPromoted(Soap, Json(new JsonObject { ["pain_today"] = 12 })).PainScore);
        Assert.Null(ClinicalNoteContentValidator.ExtractPromoted(Soap, Json(new JsonObject { ["pain_today"] = "7" })).PainScore);
    }
}

public class ClinicalNoteTemplatesControllerTests
{
    private readonly ClinicalNoteTemplatesController _controller =
        new(ClinicalNoteTemplateRegistry.CreateDefault(), new UnusedFeedbackService());

    // The template reads never touch feedback (it has its own tests).
    private sealed class UnusedFeedbackService : PhysioLink.Application.Interfaces.ITemplateFeedbackService
    {
        public Task<ClinicalNoteResult<TemplateFeedbackDto>> SubmitAsync(CreateTemplateFeedbackDto request, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    [Fact]
    public void GetAll_Returns_Both_Templates_With_English_And_Arabic_Labels()
    {
        var ok = Assert.IsType<OkObjectResult>(_controller.GetAll().Result);
        var templates = Assert.IsAssignableFrom<List<ClinicalNoteTemplateDto>>(ok.Value);

        Assert.Equal(["initial_assessment", "soap_note"], templates.Select(t => t.Key).Order());
        var chiefComplaint = templates.Single(t => t.Key == "initial_assessment")
            .Sections.SelectMany(s => s.Fields).Single(f => f.Key == "chief_complaint");
        Assert.Equal("Chief complaint", chiefComplaint.LabelEn);
        Assert.False(string.IsNullOrWhiteSpace(chiefComplaint.LabelAr));
        Assert.True(chiefComplaint.RequiredToSign);
        Assert.Equal(4000, chiefComplaint.MaxLength);
    }

    [Fact]
    public void GetVersion_Returns_The_Exact_Version()
    {
        var ok = Assert.IsType<OkObjectResult>(_controller.GetVersion("soap_note", 1).Result);
        var template = Assert.IsType<ClinicalNoteTemplateDto>(ok.Value);

        Assert.Equal("SoapNote", template.NoteType);
        Assert.Equal(1, template.Version);
    }

    [Theory]
    [InlineData("soap_note", 99)]
    [InlineData("discharge_summary", 1)]
    public void GetVersion_Unknown_Returns_404(string key, int version)
    {
        Assert.IsType<NotFoundResult>(_controller.GetVersion(key, version).Result);
    }
}
