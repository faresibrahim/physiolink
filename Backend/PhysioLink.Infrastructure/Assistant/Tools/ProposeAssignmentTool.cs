using System.Text.Json;
using FluentValidation;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs.Assignments;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Enums;

namespace PhysioLink.Infrastructure.Assistant.Tools;

// Prepares an exercise assignment for the user to confirm. It writes nothing: it checks
// what the assign endpoint would check (patient in scope, exercise in the library, the
// same validator for the numbers) and adds a proposal, which the panel shows as a card.
// Only the user's Confirm calls POST admin/patients/{id}/assignments.
public class ProposeAssignmentTool(
    IAdminPatientService patients,
    IAdminExerciseService exercises,
    IValidator<CreateAssignmentDto> validator,
    AssistantProposals proposals) : IAssistantTool
{
    // What the assign endpoint stores when a patient has no therapist (AssignmentController).
    public const string NoTherapistName = "Unassigned";

    public ToolDefinition Definition { get; } = new(
        Name: "propose_assignment",
        Description:
            "Prepares assigning one exercise to one patient. Nothing is saved: the user sees a card with the numbers, " +
            "can change them, and presses Confirm or Cancel. Get patientId from search_patients and exerciseId from " +
            "search_exercises first. Give the numbers the user asked for; leave out any they did not give and the card " +
            $"starts with the exercise's defaults. Limits: sets {AssignmentLimits.MinSets}-{AssignmentLimits.MaxSets}, " +
            $"reps {AssignmentLimits.MinReps}-{AssignmentLimits.MaxReps}, perWeek {AssignmentLimits.MinPerWeek}-{AssignmentLimits.MaxPerWeek}, " +
            $"durationMinutes {AssignmentLimits.MinDurationMinutes}-{AssignmentLimits.MaxDurationMinutes}, " +
            $"perDay {AssignmentLimits.MinPerDay}-{AssignmentLimits.MaxPerDay}. Call it once per exercise. " +
            "Afterwards tell the user to check the card and confirm. Never say the exercise is assigned.",
        InputSchemaJson: """
        {
          "type": "object",
          "properties": {
            "patientId": { "type": "string", "description": "The patient's id from search_patients." },
            "exerciseId": { "type": "string", "description": "The exercise's id from search_exercises." },
            "sets": { "type": "integer" },
            "reps": { "type": "integer" },
            "perWeek": { "type": "integer", "description": "Days per week." },
            "durationMinutes": { "type": "integer" },
            "perDay": { "type": "integer", "description": "Times per day, only if the user said so." }
          },
          "required": ["patientId", "exerciseId"]
        }
        """);

    public async Task<string> ExecuteAsync(JsonElement input, CancellationToken ct)
    {
        // The model's input is untrusted: validate it.
        if (!TryGuid(input, "patientId", out var patientId))
            return "Error: 'patientId' is missing or not an id. Find the patient with search_patients first.";
        if (!TryGuid(input, "exerciseId", out var exerciseId))
            return "Error: 'exerciseId' is missing or not an id. Find the exercise with search_exercises first.";

        var bad = new[]
        {
            TryInt(input, "sets", out var sets),
            TryInt(input, "reps", out var reps),
            TryInt(input, "perWeek", out var perWeek),
            TryInt(input, "durationMinutes", out var minutes),
            TryInt(input, "perDay", out var perDay)
        }.FirstOrDefault(name => name is not null);
        if (bad is not null)
            return $"Error: '{bad}' must be a whole number.";

        if (proposals.IsFull)
            return $"Error: at most {AssistantProposals.Max} cards per answer. Ask the user to confirm these first.";

        // Through the query filters: another clinic's patient, or (for a therapist) someone
        // else's patient, is not found, exactly as at the endpoint.
        var patient = await patients.GetByIdAsync(patientId);
        if (patient is null)
            return "Error: no patient with that id. Find the patient with search_patients first.";

        var exercise = await exercises.GetByIdAsync(exerciseId);
        if (exercise is null)
            return "Error: no exercise with that id. Find the exercise with search_exercises first.";

        var current = patient.Exercises.FirstOrDefault(a => a.ExerciseId == exerciseId && a.Status == AssignmentStatus.Active);
        if (current is not null)
            return $"Error: the patient already has this exercise, active, at {current.Sets} x {current.Reps}. " +
                   "Tell the user it can be changed on the patient's page.";

        var request = new CreateAssignmentDto
        {
            ExerciseId = exerciseId,
            TherapistName = string.IsNullOrWhiteSpace(patient.TherapistName) ? NoTherapistName : patient.TherapistName,
            Sets = sets ?? Default(exercise.Sets, AssignmentLimits.MinSets, AssignmentLimits.MaxSets, AssignmentLimits.DefaultSets),
            Reps = reps ?? Default(exercise.Reps, AssignmentLimits.MinReps, AssignmentLimits.MaxReps, AssignmentLimits.DefaultReps),
            DurationMinutes = minutes ?? AssignmentLimits.DefaultDurationMinutes,
            FrequencyPerWeek = perWeek ?? AssignmentLimits.DefaultPerWeek,
            FrequencyPerDay = perDay
        };

        // The endpoint's own validator, so the card never holds numbers it would refuse.
        var check = await validator.ValidateAsync(request, ct);
        if (!check.IsValid)
            return "Error: " + string.Join(" ", check.Errors.Select(e => e.ErrorMessage)) + " Ask the user for numbers within the limits.";

        var patientName = $"{patient.FirstName} {patient.LastName}".Trim();
        proposals.Add(new AssignmentProposal(
            patientId, patientName, request.TherapistName, exerciseId, exercise.Name,
            request.Sets, request.Reps, request.DurationMinutes, request.FrequencyPerWeek, request.FrequencyPerDay));

        return JsonSerializer.Serialize(new
        {
            proposed = true,
            saved = false,
            patient = patientName,
            exercise = exercise.Name,
            sets = request.Sets,
            reps = request.Reps,
            perWeek = request.FrequencyPerWeek,
            durationMinutes = request.DurationMinutes,
            perDay = request.FrequencyPerDay,
            patientActive = patient.IsActive,
            note = "Not saved yet. The user confirms or cancels on the card."
        });
    }

    // The exercise's own default when the assign form would accept it, else the form's.
    private static int Default(int exerciseValue, int min, int max, int fallback) =>
        exerciseValue >= min && exerciseValue <= max ? exerciseValue : fallback;

    private static bool TryGuid(JsonElement input, string name, out Guid value)
    {
        value = default;
        return input.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            && Guid.TryParse(p.GetString(), out value) && value != Guid.Empty;
    }

    // Null when fine (absent counts as fine); the property's name when it is not a whole number.
    private static string? TryInt(JsonElement input, string name, out int? value)
    {
        value = null;
        if (!input.TryGetProperty(name, out var p) || p.ValueKind == JsonValueKind.Null) return null;
        if (p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out var n)) return name;
        value = n;
        return null;
    }
}
