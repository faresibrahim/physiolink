using System.Text.Json;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.Infrastructure.Assistant.Tools;

// Finds a patient by name, so other tools get an id instead of a guess. Runs as the
// current profile: a therapist only ever finds their own patients.
public class SearchPatientsTool(IAdminPatientService patients) : IAssistantTool
{
    public const int MaxResults = 5;
    private const int MaxQueryLength = 100;

    public ToolDefinition Definition { get; } = new(
        Name: "search_patients",
        Description:
            "Finds patients by name, in Arabic or English, tolerating other spellings (Ahmad, Ahmed, أحمد, احمد). " +
            "Call it first whenever the user names a patient. " +
            "match is 'Exact' or 'Partial' when the name was typed as stored, 'Similar' when only the spelling or script differs. " +
            "If more than one patient comes back, ask the user which one, listing the names; never pick one yourself. " +
            "If the match is 'Similar', say which name you found. If none comes back, say so and ask for the name again. " +
            "total can be larger than the patients listed: ask for a fuller name.",
        InputSchemaJson: """
        {
          "type": "object",
          "properties": {
            "name": { "type": "string", "description": "The patient's name, or part of it, as the user gave it." }
          },
          "required": ["name"]
        }
        """);

    public async Task<string> ExecuteAsync(JsonElement input, CancellationToken ct)
    {
        // The model's input is untrusted: validate it.
        if (!input.TryGetProperty("name", out var nameProp) || nameProp.ValueKind != JsonValueKind.String)
            return "Error: 'name' is missing.";
        var name = nameProp.GetString()!.Trim();
        if (name.Length == 0 || name.Length > MaxQueryLength)
            return $"Error: 'name' must be 1 to {MaxQueryLength} characters.";

        var result = await patients.SearchByNameAsync(name, MaxResults, ct);

        return JsonSerializer.Serialize(new
        {
            match = result.Kind,
            total = result.Total,
            patients = result.Patients.Select(p => new
            {
                patientId = p.PatientId,
                name = p.FullName,
                therapist = p.TherapistName,
                active = p.IsActive
            })
        });
    }
}
