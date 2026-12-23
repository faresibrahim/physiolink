namespace PhysioLink.Application.Interfaces
{
    public enum TherapistReminderResult
    {
        Sent,
        PatientNotFound,
        PatientInactive,
        NoActiveExercises,
        NoDevice,
        AlreadySentToday,
        SendFailed
    }

    // The "Send reminder" button on the patient page: a push from the therapist asking
    // the patient to do their exercises, at most once per patient per clinic day.
    public interface ITherapistReminderService
    {
        Task<TherapistReminderResult> SendAsync(Guid patientId);
    }
}
