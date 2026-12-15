namespace PhysioLink.Application.DTOs.Therapists
{
    public enum DeleteTherapistOutcome
    {
        Removed,
        NotFound,
        // The therapist to hand the patients to isn't one of this clinic's (or is the one leaving).
        TargetNotFound
    }

    // Patients is how many patients were handed over or left unassigned.
    public record DeleteTherapistResult(DeleteTherapistOutcome Outcome, int Patients = 0);
}
