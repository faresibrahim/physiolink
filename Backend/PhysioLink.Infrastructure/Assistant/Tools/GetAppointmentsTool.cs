using System.Globalization;
using System.Text.Json;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.Infrastructure.Assistant.Tools;

public class GetAppointmentsTool(IAdminAppointmentService appointments) : IAssistantTool
{
    // Half 1: what the model sees (same idea as your console version)
    public ToolDefinition Definition { get; } = new(
        Name: "get_appointments",
        Description: "Lists the clinic's appointments for one calendar day. " +
                     "Use it for questions like 'how many appointments do I have today' or 'who is booked tomorrow'.",
        InputSchemaJson: """
        {
          "type": "object",
          "properties": {
            "date": { "type": "string", "description": "The day to look up, in YYYY-MM-DD format." }
          },
          "required": ["date"]
        }
        """);

    // Half 2: what actually runs
    public async Task<string> ExecuteAsync(JsonElement input, CancellationToken ct)
    {
        // The model's input is untrusted: validate it.
        if (!input.TryGetProperty("date", out var dateProp)
            || !DateOnly.TryParse(dateProp.GetString(), out var day))
            return "Error: 'date' is missing or not in YYYY-MM-DD format.";

        // The day is a clinic-local day; the database stores UTC.
        var from = ClinicTime.ToUtc(day.ToDateTime(TimeOnly.MinValue));
        var to = ClinicTime.ToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue));

        // Same service your panel uses. It is already scoped to the logged-in clinic and therapist.
        var result = await appointments.GetAllAsync(page: 1, pageSize: 100, from, to);

        // Send the model a trimmed view, never the full DTO.
        var trimmed = result.Items.Select(a => new
        {
            time = ClinicTime.ToLocal(a.AppointmentTime).ToString("HH:mm", CultureInfo.InvariantCulture),
            patient = a.PatientName,
            title = a.Title,
            status = a.Status.ToString(),
        });

        // total tells the model when the list was cut off at pageSize.
        return JsonSerializer.Serialize(new { total = result.TotalRecordCount, appointments = trimmed });
    }
}