namespace PhysioLink.Application.DTOs.Patients
{
    // A patient found by name (NameMatching), for the assistant's search_patients tool.
    public class PatientNameMatchDto
    {
        public Guid PatientId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string? TherapistName { get; set; }
        public bool IsActive { get; set; }
    }

    // Kind is a NameMatching.MatchKind: how close the best matches are.
    public record PatientNameSearchResult(string Kind, int Total, IReadOnlyList<PatientNameMatchDto> Patients);
}
