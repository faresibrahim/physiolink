using System.Text.Json.Serialization;

namespace PhysioLink.AdminPanel.Services;

// Mirrors the API's DashboardInsightsDto.
public class DashboardInsightsResponse
{
    [JsonPropertyName("activity")]              public List<DashboardActivityDay> Activity { get; set; } = [];
    [JsonPropertyName("patientsWithExercises")] public int PatientsWithExercises { get; set; }
    [JsonPropertyName("patientsExercising")]    public int PatientsExercising { get; set; }
    [JsonPropertyName("averageEffort")]         public double? AverageEffort { get; set; }
    [JsonPropertyName("week")]                  public List<DashboardWeekDay> Week { get; set; } = [];
    [JsonPropertyName("therapists")]            public List<DashboardTherapist> Therapists { get; set; } = [];
}

public class DashboardActivityDay
{
    [JsonPropertyName("day")]             public DateOnly Day { get; set; }
    [JsonPropertyName("exercisesLogged")] public int ExercisesLogged { get; set; }
}

public class DashboardWeekDay
{
    [JsonPropertyName("day")]    public DateOnly Day { get; set; }
    [JsonPropertyName("booked")] public int Booked { get; set; }
    [JsonPropertyName("open")]   public int Open { get; set; }
}

public class DashboardTherapist
{
    [JsonPropertyName("therapistId")]  public Guid TherapistId { get; set; }
    [JsonPropertyName("firstName")]    public string FirstName { get; set; } = string.Empty;
    [JsonPropertyName("lastName")]     public string LastName { get; set; } = string.Empty;
    [JsonPropertyName("speciality")]   public string Speciality { get; set; } = string.Empty;
    [JsonPropertyName("patientCount")] public int PatientCount { get; set; }
    [JsonPropertyName("booked")]       public int Booked { get; set; }
    [JsonPropertyName("open")]         public int Open { get; set; }
}

// Mirrors the API's DashboardActivityItemDto.
public class DashboardActivityItem
{
    [JsonPropertyName("type")]            public string Type { get; set; } = string.Empty;
    [JsonPropertyName("patientId")]       public Guid PatientId { get; set; }
    [JsonPropertyName("patientName")]     public string PatientName { get; set; } = string.Empty;
    [JsonPropertyName("exerciseName")]    public string? ExerciseName { get; set; }
    [JsonPropertyName("rating")]          public int? Rating { get; set; }
    [JsonPropertyName("appointmentTime")] public DateTime? AppointmentTime { get; set; }
    [JsonPropertyName("occurredAt")]      public DateTime OccurredAt { get; set; }
}
