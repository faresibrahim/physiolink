namespace PhysioLink.Application.DTOs.Therapists
{
    public enum DeleteTherapistOutcome
    {
        Removed,
        NotFound,
        HasPatients
    }

    // Patients is how many are still theirs, when that is why it was refused.
    public record DeleteTherapistResult(DeleteTherapistOutcome Outcome, int Patients = 0);
}
