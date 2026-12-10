namespace PhysioLink.Application.DTOs.ClinicalNotes
{
    public enum ClinicalNoteOutcome
    {
        Success,

        // The note, patient, therapist or appointment isn't in this clinic (404).
        NotFound,

        // Field-keyed problems in the request or the content (400).
        ValidationFailed,

        // The note is signed, so it can't be changed or deleted (409).
        NoteLocked,

        // Another tab or user saved first; the client's version is stale (409).
        VersionConflict,

        // The appointment already has a note (409, with ExistingNoteId).
        AppointmentHasNote,

        // Addenda are only for signed notes; this one is still a draft (409).
        NoteNotSigned
    }

    // What a clinical-note service call did. The controller turns it into a status
    // code. Errors and messages never contain note content.
    public sealed class ClinicalNoteResult<T>
    {
        public ClinicalNoteOutcome Outcome { get; private init; }
        public T? Value { get; private init; }
        public Dictionary<string, string[]>? Errors { get; private init; }
        public Guid? ExistingNoteId { get; private init; }

        public bool Succeeded => Outcome == ClinicalNoteOutcome.Success;

        public static ClinicalNoteResult<T> Ok(T value) => new() { Outcome = ClinicalNoteOutcome.Success, Value = value };
        public static ClinicalNoteResult<T> NotFound() => new() { Outcome = ClinicalNoteOutcome.NotFound };
        public static ClinicalNoteResult<T> Locked() => new() { Outcome = ClinicalNoteOutcome.NoteLocked };
        public static ClinicalNoteResult<T> Stale() => new() { Outcome = ClinicalNoteOutcome.VersionConflict };
        public static ClinicalNoteResult<T> NotSigned() => new() { Outcome = ClinicalNoteOutcome.NoteNotSigned };

        public static ClinicalNoteResult<T> Invalid(Dictionary<string, string[]> errors) =>
            new() { Outcome = ClinicalNoteOutcome.ValidationFailed, Errors = errors };

        public static ClinicalNoteResult<T> Invalid(string key, string message) =>
            Invalid(new Dictionary<string, string[]> { [key] = [message] });

        public static ClinicalNoteResult<T> DuplicateForAppointment(Guid existingNoteId) =>
            new() { Outcome = ClinicalNoteOutcome.AppointmentHasNote, ExistingNoteId = existingNoteId };
    }
}
