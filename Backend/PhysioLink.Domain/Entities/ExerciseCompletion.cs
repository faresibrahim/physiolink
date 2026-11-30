namespace PhysioLink.Domain.Entities
{
    // One row per assignment per clinic day the patient logged it. Assignments
    // repeat daily until the therapist removes them, so this is the history the
    // app's weekly progress and streak read. ExerciseAssignment.Feedback and
    // CompletedAt still hold the latest log, for the admin panel and reminders.
    //
    // Deliberately not Auditable/ClinicScoped: it has no query filter, so a
    // patient's history survives the therapist soft-deleting the assignment.
    // Every read is scoped by PatientId instead.
    public class ExerciseCompletion
    {
        public Guid ExerciseCompletionId { get; set; }
        public Guid ExerciseAssignmentId { get; set; }
        public ExerciseAssignment? ExerciseAssignment { get; set; }
        public Guid PatientId { get; set; }

        // Clinic-local calendar day (see ClinicTime). Rating again on the same
        // day updates this row rather than adding another.
        public DateOnly Day { get; set; }
        public int Rating { get; set; }

        // UTC instant of the latest log on this day.
        public DateTime CompletedAt { get; set; }

        public ExerciseCompletion() { }

        public ExerciseCompletion(Guid exerciseAssignmentId, Guid patientId, DateOnly day, int rating, DateTime completedAt)
        {
            ExerciseCompletionId = Guid.NewGuid();
            ExerciseAssignmentId = exerciseAssignmentId;
            PatientId = patientId;
            Day = day;
            Rating = rating;
            CompletedAt = completedAt;
        }
    }
}
