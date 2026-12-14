using System.Globalization;
using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel.Helpers;

// When an appointment offers "Write note" / "View note" and the "No note" badge.
// Shared by the board, History and the appointment dialog so they always agree.
public static class AppointmentNoteRules
{
    // Only visits that take place get a note.
    public static bool TakesNote(AppointmentSummaryResponse a) =>
        a.Status is "Confirmed" or "Completed";

    public static bool HasNote(AppointmentSummaryResponse a) => a.ClinicalNoteId != null;

    // A note can't be dated in the future, so writing opens on the appointment's day.
    // Whether this user may write at all is PanelUser.CanWriteNotes.
    public static bool CanWrite(AppointmentSummaryResponse a) =>
        TakesNote(a) && !HasNote(a) && !IsTooEarly(a);

    public static bool IsTooEarly(AppointmentSummaryResponse a) =>
        ClinicTime.ToLocal(a.AppointmentTime).Date > ClinicTime.Today;

    // A visit that has happened and still has no note.
    public static bool IsMissing(AppointmentSummaryResponse a) =>
        TakesNote(a) && !HasNote(a) && a.AppointmentTime < DateTime.UtcNow;

    public static bool IsDraft(AppointmentSummaryResponse a) =>
        a.ClinicalNoteStatus == ClinicalNoteStatuses.Draft;

    // The note's visit date: the appointment's clinic-local date, yyyy-MM-dd.
    public static string VisitDate(AppointmentSummaryResponse a) =>
        ClinicTime.ToLocal(a.AppointmentTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
