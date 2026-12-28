using System.Text.Json.Serialization;



namespace PhysioLink.AdminPanel.Services;

    public class PatientResponse
    {
        [JsonPropertyName("patientId")]
        public Guid PatientId { get; set; }
        [JsonPropertyName("firstName")]
        public string FirstName { get; set; } = string.Empty;
        [JsonPropertyName("lastName")]
        public string LastName { get; set; } = string.Empty;
        [JsonPropertyName("phoneNumber")]
        public string PhoneNumber { get; set; } = string.Empty;
        [JsonPropertyName("diagnosis")]
        public string Diagnosis { get; set; } = string.Empty;
        [JsonPropertyName("username")]
        public string Username { get; set; } = string.Empty;
        [JsonPropertyName("email")]
        public string? Email { get; set; }
        [JsonPropertyName("temporaryPassword")]
        public string? TemporaryPassword { get; set; }
        [JsonPropertyName("dateOfBirth")]
        public DateOnly? DateOfBirth { get; set; }
        [JsonPropertyName("gender")]
        public string? Gender { get; set; }
        [JsonPropertyName("isActive")]
        public bool IsActive { get; set; }
        [JsonPropertyName("therapistName")]
        public string? TherapistName { get; set; }
    }

public class CreatePatientRequest
    {
    //Only response classes require JsonPropertyName attribute because they are mapped by the API's json response.
    //the properties names need to exactly match the API's deserialized response
    //Request models are serialized outbound by System.Text.Json using JsonNamingPolicy.
    //CamelCase configured on the HttpClient,
    //which automatically converts PascalCase property names to camelCase
        public required string FirstName { get; set; }
        public required string LastName { get; set; }
        public required string PhoneNumber { get; set; }
        public string? Address { get; set; }
        public required string Diagnosis { get; set; }
        public required string Username { get; set; }
        public string? Email { get; set; }
        public Guid? TherapistId { get; set; }
        public DateOnly? DateOfBirth { get; set; }
        public string? Gender { get; set; }
    }

    public class UpdatePatientRequest
    {
        public required string FirstName { get; set; }
        public required string LastName { get; set; }
        public required string Username { get; set; }
        public string? Email { get; set; }
        public required string PhoneNumber { get; set; }
        public string? Address { get; set; }
        public required string Diagnosis { get; set; }
        public Guid? TherapistId { get; set; }
        public bool IsActive { get; set; }
        public DateOnly? DateOfBirth { get; set; }
        public string? Gender { get; set; }
    }

    // Shape of the API's `{ "message": "..." }` error bodies (BadRequest/Conflict).
    public class ErrorMessageResponse
    {
        [JsonPropertyName("message")]
        public string? Message { get; set; }

        // Which refusal it was, where the panel has to tell them apart.
        [JsonPropertyName("code")]
        public string? Code { get; set; }
    }

    public class PatientAttachmentResponse
    {
        [JsonPropertyName("patientAttachmentId")]
        public Guid PatientAttachmentId { get; set; }
        [JsonPropertyName("fileName")]
        public string FileName { get; set; } = string.Empty;
        [JsonPropertyName("contentType")]
        public string ContentType { get; set; } = string.Empty;
        [JsonPropertyName("sizeBytes")]
        public long SizeBytes { get; set; }
        [JsonPropertyName("uploadedByEmail")]
        public string? UploadedByEmail { get; set; }
        [JsonPropertyName("createdAt")]
        public DateTime CreatedAt { get; set; }
    }

    public class PatientDetailResponse
    {
        [JsonPropertyName("patientId")]
        public Guid PatientId { get; set; }
        [JsonPropertyName("firstName")]
        public string FirstName { get; set; } = string.Empty;
        [JsonPropertyName("lastName")]
        public string LastName { get; set; } = string.Empty;
        [JsonPropertyName("username")]
        public string Username { get; set; } = string.Empty;
        [JsonPropertyName("email")]
        public string? Email { get; set; }
        [JsonPropertyName("phoneNumber")]
        public string PhoneNumber { get; set; } = string.Empty;
        [JsonPropertyName("address")]
        public string? Address { get; set; }
        [JsonPropertyName("therapistId")]
        public Guid? TherapistId { get; set; }
        [JsonPropertyName("therapistName")]
        public string? TherapistName { get; set; }
        [JsonPropertyName("clinicName")]
        public string ClinicName { get; set; } = string.Empty;
        [JsonPropertyName("diagnosis")]
        public string Diagnosis { get; set; } = string.Empty;
        [JsonPropertyName("dateOfBirth")]
        public DateOnly? DateOfBirth { get; set; }
        [JsonPropertyName("gender")]
        public string? Gender { get; set; }
        [JsonPropertyName("exercises")]
        public List<AssignmentSummaryResponse> Exercises { get; set; } = [];
        [JsonPropertyName("appointments")]
        public List<AppointmentSummaryResponse> Appointments { get; set; } = [];
        [JsonPropertyName("therapistHistory")]
        public List<TherapistChangeResponse> TherapistHistory { get; set; } = [];
        // Clinic date of the last reminder their therapist sent (one a day).
        [JsonPropertyName("therapistReminderSentOn")]
        public DateOnly? TherapistReminderSentOn { get; set; }
        [JsonPropertyName("isActive")]
        public bool IsActive { get; set; }
    }

public class AssignmentSummaryResponse
{
    [JsonPropertyName("exerciseAssignmentId")]
    public Guid ExerciseAssignmentId { get; set; }
    [JsonPropertyName("exerciseId")]
    public Guid ExerciseId { get; set; }
    [JsonPropertyName("exerciseName")]
    public string ExerciseName { get; set; } = string.Empty;
    [JsonPropertyName("sets")]
    public int Sets { get; set; }
    [JsonPropertyName("reps")]
    public int Reps { get; set; }
    [JsonPropertyName("durationMinutes")]
    public int DurationMinutes { get; set; }
    [JsonPropertyName("feedback")]
    public int? Feedback { get; set; }
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;
    [JsonPropertyName("assignedByName")]
    public string? AssignedByName { get; set; }
}

// One change of a patient's therapist.
public class TherapistChangeResponse
{
    [JsonPropertyName("fromTherapistName")]
    public string? FromTherapistName { get; set; }
    [JsonPropertyName("toTherapistName")]
    public string? ToTherapistName { get; set; }
    [JsonPropertyName("changedByName")]
    public string? ChangedByName { get; set; }
    [JsonPropertyName("changedAtUtc")]
    public DateTime ChangedAtUtc { get; set; }
}

