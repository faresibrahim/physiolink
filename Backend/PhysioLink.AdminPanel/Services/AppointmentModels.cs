using System.Text.Json.Serialization;

namespace PhysioLink.AdminPanel.Services;

public class CreateAppointmentRequest
{
    public required string Title { get; set; }
    public string? Notes { get; set; }
    public Guid PatientId { get; set; }
    public string? TherapistName { get; set; }
    public DateTime AppointmentTime { get; set; }
    // The open slot the admin picked; the API claims it and books against it.
    public Guid? SlotId { get; set; }
}

public class UpdateAppointmentRequest
{
    public required string Title { get; set; }
    public string? Notes { get; set; }
    public string? TherapistName { get; set; }
    public DateTime? AppointmentTime { get; set; }   // null = unchanged
    public string Status { get; set; } = string.Empty;
}

public class AppointmentSummaryResponse
{
    [JsonPropertyName("appointmentId")]   public Guid AppointmentId { get; set; }
    [JsonPropertyName("title")]           public string Title { get; set; } = string.Empty;
    [JsonPropertyName("appointmentTime")] public DateTime AppointmentTime { get; set; }
    [JsonPropertyName("status")]          public string Status { get; set; } = string.Empty;
    [JsonPropertyName("notes")]           public string? Notes { get; set; }
    [JsonPropertyName("patientName")]     public string PatientName { get; set; } = string.Empty;
    [JsonPropertyName("therapistName")]   public string TherapistName { get; set; } = string.Empty;
    [JsonPropertyName("patientId")]       public Guid PatientId { get; set; }
    [JsonPropertyName("therapistId")]     public Guid? TherapistId { get; set; }

    // The appointment's clinical note, if it has one ("Draft" / "Signed").
    [JsonPropertyName("clinicalNoteId")]     public Guid? ClinicalNoteId { get; set; }
    [JsonPropertyName("clinicalNoteStatus")] public string? ClinicalNoteStatus { get; set; }

    // Who accepted, declined or cancelled it, when a profile did.
    [JsonPropertyName("decidedByName")] public string? DecidedByName { get; set; }
}
