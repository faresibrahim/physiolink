using System.Globalization;
using System.Text.Json;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.Infrastructure.Assistant.Tools;

// Prepares accepting or declining one pending appointment request. It writes nothing: it
// finds the request in the queue the current profile sees (a therapist only their own
// patients') and adds a proposal, which the panel shows as a card. Only the user's tap
// calls PUT admin/appointments/{id}/accept or /reject, as the Requests page does, so the
// patient gets the same notification.
public class ProposeRequestDecisionTool(IAdminAppointmentService appointments, AssistantProposals proposals) : IAssistantTool
{
    public ToolDefinition Definition { get; } = new(
        Name: "propose_request_decision",
        Description:
            "Prepares accepting or declining one pending appointment request, when the user asks for that request " +
            "by name ('accept Rania's request'). Nothing is saved: the user sees a card and presses the button. Get " +
            "appointmentId from list_appointment_requests first; if several requests could be meant, ask which one. " +
            "Call it once per request the user named, never for requests they did not name. Afterwards tell the user " +
            "the card is ready. Never say the request was accepted or declined.",
        InputSchemaJson: """
        {
          "type": "object",
          "properties": {
            "appointmentId": { "type": "string", "description": "The request's appointmentId from list_appointment_requests." },
            "decision": { "type": "string", "enum": ["accept", "decline"] }
          },
          "required": ["appointmentId", "decision"]
        }
        """);

    public async Task<string> ExecuteAsync(JsonElement input, CancellationToken ct)
    {
        // The model's input is untrusted: validate it.
        if (input.ValueKind != JsonValueKind.Object
            || !input.TryGetProperty("appointmentId", out var idValue)
            || idValue.ValueKind != JsonValueKind.String
            || !Guid.TryParse(idValue.GetString(), out var appointmentId))
            return "Error: 'appointmentId' is missing or not an id. Find the request with list_appointment_requests first.";

        var decision = input.TryGetProperty("decision", out var d) && d.ValueKind == JsonValueKind.String
            ? d.GetString()
            : null;
        if (decision is not (RequestDecisionProposal.Accept or RequestDecisionProposal.Decline))
            return "Error: 'decision' must be \"accept\" or \"decline\".";

        // The live queue, through the query filters: another clinic's request, another
        // therapist's patient's, or one already decided or expired is simply not in it.
        var request = (await appointments.GetRequestsAsync(null, ct))
            .FirstOrDefault(r => r.AppointmentId == appointmentId);
        if (request is null)
            return "Error: no pending request with that id. It may already be decided or expired. " +
                   "Use list_appointment_requests to see the queue.";

        if (!proposals.TryAdd(new RequestDecisionProposal(ListAppointmentRequestsTool.Card(request), decision)))
            return $"Error: at most {AssistantProposals.Max} cards per answer. Ask the user to decide these first.";

        var local = ClinicTime.ToLocal(request.ScheduledAt);
        return JsonSerializer.Serialize(new
        {
            proposed = true,
            saved = false,
            decision,
            patient = request.PatientName,
            therapist = request.TherapistName,
            day = local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            time = local.ToString("HH:mm", CultureInfo.InvariantCulture),
            note = "Nothing is saved until the user presses the button on the card."
        });
    }
}
