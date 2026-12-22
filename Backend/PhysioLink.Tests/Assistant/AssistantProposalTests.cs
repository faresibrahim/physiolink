using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Assignments;
using PhysioLink.Application.DTOs.Exercises;
using PhysioLink.Application.DTOs.Patients;
using PhysioLink.Application.Interfaces;
using PhysioLink.Application.Validators.Assignments;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Assistant.Tools;

namespace PhysioLink.Tests.Assistant;

// Task 7: Sina proposes an assignment and never saves one. search_exercises and
// propose_assignment against fake services, the assign validator, and proposals coming
// back with the reply. Scoping by the real query filters is in AssistantScopingTests.
public class AssistantProposalTests
{
    private static readonly Guid Ahmad = Guid.NewGuid();
    private static readonly Guid Squat = Guid.NewGuid();
    private static readonly Guid WallSquat = Guid.NewGuid();
    private static readonly Guid Bridge = Guid.NewGuid();
    private static readonly Guid Plank = Guid.NewGuid();

    private static JsonElement Input(object value) => JsonSerializer.SerializeToElement(value);

    private static List<AdminExerciseDto> Library() =>
    [
        Exercise(Squat, "Squat", ExerciseCategory.Knee, sets: 3, reps: 12),
        Exercise(WallSquat, "Wall Squat", ExerciseCategory.Knee),
        Exercise(Guid.NewGuid(), "Single Leg Squat to Chair", ExerciseCategory.Knee),
        Exercise(Bridge, "Glute Bridge", ExerciseCategory.Hip),
        // A timed hold: reps 0 is outside the assign form's limits.
        Exercise(Plank, "Front Plank", ExerciseCategory.Core, sets: 3, reps: 0),
        Exercise(Guid.NewGuid(), "Shoulder Press", ExerciseCategory.Shoulder),
    ];

    private static AdminExerciseDto Exercise(Guid id, string name, ExerciseCategory category, int sets = 2, int reps = 10) => new()
    {
        ExerciseId = id, Name = name, Category = category, Difficulty = DifficultyLevel.Easy,
        Sets = sets, Reps = reps, DurationMinutes = 5, Description = "Steps"
    };

    private static PatientDetailDto Patient(string? therapist = "Mayra Handal", params AssignmentSummaryDto[] exercises) => new()
    {
        PatientId = Ahmad, FirstName = "Ahmad", LastName = "Saleh", Username = "ahmad", PhoneNumber = "+970599000000",
        Diagnosis = "Knee", TherapistName = therapist, IsActive = true, Exercises = [.. exercises], Appointments = []
    };

    private static (ProposeAssignmentTool Tool, AssistantProposals Proposals) Propose(PatientDetailDto? patient = null)
    {
        var proposals = new AssistantProposals();
        var tool = new ProposeAssignmentTool(
            new FakePatients(patient ?? Patient()), new FakeExercises(Library()), new CreateAssignmentValidator(), proposals);
        return (tool, proposals);
    }

    // ── The assign endpoint's validator ─────────────────────────────────────

    private static CreateAssignmentDto Assignment(int sets = 3, int reps = 10, int minutes = 30, int perWeek = 3, int? perDay = null) => new()
    {
        ExerciseId = Squat, TherapistName = "Mayra Handal",
        Sets = sets, Reps = reps, DurationMinutes = minutes, FrequencyPerWeek = perWeek, FrequencyPerDay = perDay
    };

    [Fact]
    public void The_assign_forms_defaults_and_its_limits_are_accepted()
    {
        var validator = new CreateAssignmentValidator();
        Assert.True(validator.Validate(Assignment()).IsValid);
        Assert.True(validator.Validate(Assignment(sets: 1, reps: 1, minutes: 1, perWeek: 1, perDay: 1)).IsValid);
        Assert.True(validator.Validate(Assignment(sets: 20, reps: 100, minutes: 120, perWeek: 7, perDay: 10)).IsValid);
    }

    [Theory]
    [InlineData(0, 10, 30, 3, null, "Sets")]
    [InlineData(21, 10, 30, 3, null, "Sets")]
    [InlineData(3, 0, 30, 3, null, "Reps")]
    [InlineData(3, 101, 30, 3, null, "Reps")]
    [InlineData(3, 10, 0, 3, null, "DurationMinutes")]
    [InlineData(3, 10, 121, 3, null, "DurationMinutes")]
    [InlineData(3, 10, 30, 0, null, "FrequencyPerWeek")]
    [InlineData(3, 10, 30, 8, null, "FrequencyPerWeek")]
    [InlineData(3, 10, 30, 3, 0, "FrequencyPerDay")]
    [InlineData(3, 10, 30, 3, 11, "FrequencyPerDay")]
    public void Numbers_outside_the_limits_are_refused(int sets, int reps, int minutes, int perWeek, int? perDay, string field)
    {
        var result = new CreateAssignmentValidator().Validate(Assignment(sets, reps, minutes, perWeek, perDay));
        Assert.Equal(field, Assert.Single(result.Errors).PropertyName);
    }

    [Fact]
    public void Editing_an_assignment_has_the_same_limits()
    {
        var validator = new UpdateAssignmentValidator();
        UpdateAssignmentDto Update(int sets) => new()
        {
            TherapistName = "Mayra Handal", Sets = sets, Reps = 10, DurationMinutes = 30, FrequencyPerWeek = 3,
            Status = AssignmentStatus.Active
        };
        Assert.True(validator.Validate(Update(3)).IsValid);
        Assert.False(validator.Validate(Update(21)).IsValid);
    }

    // ── search_exercises ────────────────────────────────────────────────────

    private static async Task<JsonDocument> SearchAsync(object input) =>
        JsonDocument.Parse(await new SearchExercisesTool(new FakeExercises(Library())).ExecuteAsync(Input(input), default));

    private static List<string?> Names(JsonDocument json) =>
        json.RootElement.GetProperty("exercises").EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToList();

    [Fact]
    public async Task A_plural_finds_the_exact_name_first_then_the_other_names_with_that_word()
    {
        using var json = await SearchAsync(new { query = "squats" });

        Assert.Equal("Exact", json.RootElement.GetProperty("match").GetString());
        Assert.Equal(3, json.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(["Squat", "Wall Squat", "Single Leg Squat to Chair"], Names(json));
        var first = json.RootElement.GetProperty("exercises")[0];
        Assert.Equal(Squat, first.GetProperty("exerciseId").GetGuid());
        Assert.Equal(12, first.GetProperty("defaultReps").GetInt32());
    }

    [Fact]
    public async Task Every_word_must_be_in_the_name_for_all_words()
    {
        using var json = await SearchAsync(new { query = "WALL squat" });

        Assert.Equal("Exact", json.RootElement.GetProperty("match").GetString());
        Assert.Equal(["Wall Squat"], Names(json));

        using var partial = await SearchAsync(new { query = "leg squat" });
        Assert.Equal("All words", partial.RootElement.GetProperty("match").GetString());
        Assert.Equal(["Single Leg Squat to Chair"], Names(partial));
    }

    [Fact]
    public async Task When_no_name_has_every_word_the_closest_come_back_as_some_words()
    {
        using var json = await SearchAsync(new { query = "bridge march" });

        Assert.Equal("Some words", json.RootElement.GetProperty("match").GetString());
        Assert.Equal(["Glute Bridge"], Names(json));
    }

    [Fact]
    public async Task A_category_lists_that_body_part()
    {
        using var json = await SearchAsync(new { category = "knee" });

        Assert.Equal(3, json.RootElement.GetProperty("total").GetInt32());
        Assert.All(json.RootElement.GetProperty("exercises").EnumerateArray(),
            e => Assert.Equal("Knee", e.GetProperty("category").GetString()));

        using var both = await SearchAsync(new { query = "bridge", category = "Knee" });
        Assert.Equal("None", both.RootElement.GetProperty("match").GetString());
    }

    [Fact]
    public async Task Arabic_finds_nothing_because_the_names_are_english()
    {
        // The description tells the model to search in English; this is what happens if it doesn't.
        using var json = await SearchAsync(new { query = "سكوات" });
        Assert.Equal("None", json.RootElement.GetProperty("match").GetString());
        Assert.Equal(0, json.RootElement.GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("{}", "Error: give 'query', 'category', or both.")]
    [InlineData("""{"query":"  "}""", "Error: give 'query', 'category', or both.")]
    [InlineData("""{"query":5}""", "Error: 'query' must be text.")]
    [InlineData("""{"category":"Neck"}""", "Error: 'category' must be one of")]
    [InlineData("""{"category":"7"}""", "Error: 'category' must be one of")]
    public async Task Bad_search_input_is_an_error_for_the_model(string input, string expected)
    {
        var tool = new SearchExercisesTool(new FakeExercises(Library()));
        Assert.StartsWith(expected, await tool.ExecuteAsync(JsonDocument.Parse(input).RootElement, default));
    }

    // ── propose_assignment ──────────────────────────────────────────────────

    [Fact]
    public async Task A_proposal_carries_the_numbers_asked_for_and_saves_nothing()
    {
        var (tool, proposals) = Propose();

        var result = await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = Squat, sets = 4, reps = 8, perWeek = 5 }), default);

        Assert.Contains("\"saved\":false", result);
        var card = Assert.IsType<AssignmentProposal>(Assert.Single(proposals.Items));
        Assert.Equal(new AssignmentProposal(Ahmad, "Ahmad Saleh", "Mayra Handal", Squat, "Squat", 4, 8, 30, 5, null), card);
    }

    [Fact]
    public async Task Numbers_not_given_start_at_the_exercises_defaults_or_the_forms()
    {
        var (tool, proposals) = Propose();

        await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = Squat }), default);
        await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = Plank }), default);

        var squat = (AssignmentProposal)proposals.Items[0];
        Assert.Equal((3, 12, 30, 3), (squat.Sets, squat.Reps, squat.DurationMinutes, squat.FrequencyPerWeek));
        // The plank's reps (0) would be refused, so the card starts at the form's 10.
        var plank = (AssignmentProposal)proposals.Items[1];
        Assert.Equal((3, 10), (plank.Sets, plank.Reps));
    }

    [Fact]
    public async Task A_patient_without_a_therapist_is_stored_as_unassigned_like_the_form()
    {
        var (tool, proposals) = Propose(Patient(therapist: null));

        await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = Squat }), default);

        Assert.Equal("Unassigned", ((AssignmentProposal)Assert.Single(proposals.Items)).TherapistName);
    }

    [Fact]
    public async Task Numbers_the_endpoint_would_refuse_are_refused_before_any_card()
    {
        var (tool, proposals) = Propose();

        var result = await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = Squat, sets = 30, perWeek = 9 }), default);

        Assert.StartsWith("Error: ", result);
        Assert.Contains("Sets", result);
        Assert.Contains("Frequency Per Week", result);
        Assert.Empty(proposals.Items);
    }

    [Theory]
    [InlineData("""{"exerciseId":"EX"}""", "Error: 'patientId' is missing")]
    [InlineData("""{"patientId":"Ahmad","exerciseId":"EX"}""", "Error: 'patientId' is missing")]
    [InlineData("""{"patientId":"PT"}""", "Error: 'exerciseId' is missing")]
    [InlineData("""{"patientId":"PT","exerciseId":"EX","sets":3.5}""", "Error: 'sets' must be a whole number.")]
    [InlineData("""{"patientId":"PT","exerciseId":"EX","reps":"ten"}""", "Error: 'reps' must be a whole number.")]
    public async Task Bad_proposal_input_is_an_error_for_the_model(string input, string expected)
    {
        var (tool, proposals) = Propose();
        var json = input.Replace("PT", Ahmad.ToString()).Replace("EX", Squat.ToString());

        Assert.StartsWith(expected, await tool.ExecuteAsync(JsonDocument.Parse(json).RootElement, default));
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task A_patient_out_of_scope_is_not_found_and_gets_no_card()
    {
        var proposals = new AssistantProposals();
        var tool = new ProposeAssignmentTool(new FakePatients(null), new FakeExercises(Library()), new CreateAssignmentValidator(), proposals);

        var result = await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = Squat }), default);

        Assert.StartsWith("Error: no patient with that id.", result);
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task An_exercise_not_in_the_library_is_not_found()
    {
        var (tool, proposals) = Propose();

        var result = await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = Guid.NewGuid() }), default);

        Assert.StartsWith("Error: no exercise with that id.", result);
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task An_exercise_the_patient_already_does_is_refused_but_a_paused_one_can_be_proposed()
    {
        var active = new AssignmentSummaryDto { ExerciseId = Squat, ExerciseName = "Squat", Sets = 3, Reps = 10, Status = AssignmentStatus.Active };
        var paused = new AssignmentSummaryDto { ExerciseId = Bridge, ExerciseName = "Glute Bridge", Sets = 2, Reps = 10, Status = AssignmentStatus.Paused };
        var (tool, proposals) = Propose(Patient("Mayra Handal", active, paused));

        Assert.StartsWith("Error: the patient already has this exercise, active, at 3 x 10.",
            await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = Squat }), default));
        Assert.Contains("\"proposed\":true", await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = Bridge }), default));
        Assert.Equal(Bridge, ((AssignmentProposal)Assert.Single(proposals.Items)).ExerciseId);
    }

    [Fact]
    public async Task The_same_exercise_proposed_twice_is_one_card_with_the_latest_numbers()
    {
        var (tool, proposals) = Propose();

        await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = Squat, sets = 3 }), default);
        await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = Squat, sets = 4 }), default);

        Assert.Equal(4, ((AssignmentProposal)Assert.Single(proposals.Items)).Sets);
    }

    [Fact]
    public async Task One_answer_holds_at_most_five_cards()
    {
        var library = Enumerable.Range(1, 6).Select(i => Exercise(Guid.NewGuid(), $"Exercise {i}", ExerciseCategory.Knee)).ToList();
        var proposals = new AssistantProposals();
        var tool = new ProposeAssignmentTool(new FakePatients(Patient()), new FakeExercises(library), new CreateAssignmentValidator(), proposals);

        foreach (var exercise in library.Take(5))
            Assert.Contains("\"proposed\":true", await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = exercise.ExerciseId }), default));
        var sixth = await tool.ExecuteAsync(Input(new { patientId = Ahmad, exerciseId = library[5].ExerciseId }), default);

        Assert.StartsWith("Error: at most 5 cards", sixth);
        Assert.Equal(5, proposals.Items.Count);
    }

    // ── Proposals come back with the reply ─────────────────────────────────

    private static AssistantService Loop(FakeLlmClient llm, AssistantProposals proposals, PatientDetailDto? patient = null)
    {
        IAssistantTool[] tools =
        [
            new SearchExercisesTool(new FakeExercises(Library())),
            new ProposeAssignmentTool(new FakePatients(patient ?? Patient()), new FakeExercises(Library()), new CreateAssignmentValidator(), proposals)
        ];
        return new AssistantService(llm, tools, new FakeClinicService(Guid.NewGuid(), role: ProfileRoles.Therapist),
            proposals, NullLogger<AssistantService>.Instance);
    }

    private static ChatTurn Asks(string tool, object input) =>
        new(ChatRole.Assistant, ToolCalls: [new ToolCall("call-" + Guid.NewGuid().ToString("N")[..6], tool, Input(input))]);

    [Fact]
    public async Task The_reply_carries_the_card_and_both_tools_are_offered_to_a_therapist()
    {
        var proposals = new AssistantProposals();
        var llm = new FakeLlmClient(
            Asks("propose_assignment", new { patientId = Ahmad, exerciseId = Squat, sets = 3, reps = 10 }),
            new ChatTurn(ChatRole.Assistant, Text: "The card is ready to check."));

        var reply = await Loop(llm, proposals).AskAsync("assign squats 3x10 to Ahmad", "system", default);

        Assert.Contains("search_exercises", llm.ToolsOffered[0]);
        Assert.Contains("propose_assignment", llm.ToolsOffered[0]);
        Assert.Equal("The card is ready to check.", reply.Text);
        Assert.Equal(Squat, ((AssignmentProposal)Assert.Single(reply.Proposals)).ExerciseId);
    }

    [Fact]
    public async Task The_card_reaches_the_panel_as_json_with_its_kind()
    {
        var proposals = new AssistantProposals();
        var llm = new FakeLlmClient(
            Asks("propose_assignment", new { patientId = Ahmad, exerciseId = Squat }),
            new ChatTurn(ChatRole.Assistant, Text: "Check the card."));

        var reply = await Loop(llm, proposals).AskAsync("assign squats to Ahmad", "system", default);

        // ASP.NET Core's web defaults: camelCase, the "kind" discriminator first.
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(reply, JsonSerializerOptions.Web));
        var card = Assert.Single(json.RootElement.GetProperty("proposals").EnumerateArray().ToList());
        Assert.Equal("kind", card.EnumerateObject().First().Name);
        Assert.Equal("assignment", card.GetProperty("kind").GetString());
        Assert.Equal("Ahmad Saleh", card.GetProperty("patientName").GetString());
        Assert.Equal(3, card.GetProperty("frequencyPerWeek").GetInt32());
    }

    [Fact]
    public async Task A_reply_that_ran_out_of_rounds_has_no_cards()
    {
        var proposals = new AssistantProposals();
        // Proposes on every round and never answers.
        var llm = new FakeLlmClient(Asks("propose_assignment", new { patientId = Ahmad, exerciseId = Squat }));

        var reply = await Loop(llm, proposals).AskAsync("assign squats to Ahmad", "system", default);

        Assert.StartsWith("I couldn't finish", reply.Text);
        Assert.Empty(reply.Proposals);
    }

    [Fact]
    public async Task A_refused_proposal_leaves_the_reply_without_a_card()
    {
        var proposals = new AssistantProposals();
        var llm = new FakeLlmClient(
            Asks("propose_assignment", new { patientId = Ahmad, exerciseId = Squat, reps = 500 }),
            new ChatTurn(ChatRole.Assistant, Text: "That is more reps than allowed."));

        var reply = await Loop(llm, proposals).AskAsync("assign squats 3x500 to Ahmad", "system", default);

        Assert.Empty(reply.Proposals);
    }

    // ── Fakes ───────────────────────────────────────────────────────────────

    // Null plays a patient the query filters hide: another clinic's, or another therapist's.
    private sealed class FakePatients(PatientDetailDto? patient) : IAdminPatientService
    {
        public Task<PatientDetailDto?> GetByIdAsync(Guid id) =>
            Task.FromResult(patient is not null && patient.PatientId == id ? patient : null);

        public Task<PagedResult<PatientDto>> GetAllAsync(int page, int pageSize, Guid? therapistId, string? search = null) => throw new NotSupportedException();
        public Task<PatientNameSearchResult> SearchByNameAsync(string query, int max, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PatientDto> CreateAsync(CreatePatientDto createPatientDto) => throw new NotSupportedException();
        public Task<PatientDto?> UpdateAsync(Guid id, UpdatePatientDto updatePatientDto) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id) => throw new NotSupportedException();
        public Task<bool> SetActiveAsync(Guid id, bool isActive) => throw new NotSupportedException();
    }

    private sealed class FakeExercises(List<AdminExerciseDto> library) : IAdminExerciseService
    {
        public Task<List<AdminExerciseDto>> GetAllAsync(string? search = null, string? difficulty = null, string? category = null) =>
            Task.FromResult(library
                .Where(e => category is null || string.Equals(e.Category.ToString(), category, StringComparison.OrdinalIgnoreCase))
                .ToList());

        public Task<AdminExerciseDto?> GetByIdAsync(Guid id) => Task.FromResult(library.FirstOrDefault(e => e.ExerciseId == id));

        public Task<AdminExerciseDto> CreateAsync(CreateAdminExerciseDto dto) => throw new NotSupportedException();
    }
}
