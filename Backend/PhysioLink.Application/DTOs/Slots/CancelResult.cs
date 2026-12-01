using PhysioLink.Application.DTOs.Appointments;

namespace PhysioLink.Application.DTOs.Slots
{
    public enum CancelOutcome
    {
        Cancelled,      // appointment cancelled and its slot freed (200)
        NotFound,       // no such appointment for this patient (404)
        TooLate,        // inside the cutoff before the session starts (422)
        NotCancellable  // only a confirmed appointment can be cancelled (422)
    }

    public class CancelResult
    {
        // Same window as rescheduling: closer than this, patients call the clinic.
        public static readonly TimeSpan Cutoff = RescheduleResult.Cutoff;

        public CancelOutcome Outcome { get; set; }
        public PatientAppointmentDto? Appointment { get; set; }

        public static CancelResult Of(CancelOutcome outcome, PatientAppointmentDto? appt = null) =>
            new() { Outcome = outcome, Appointment = appt };
    }
}
