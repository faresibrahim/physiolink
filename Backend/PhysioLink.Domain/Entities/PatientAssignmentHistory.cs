namespace PhysioLink.Domain.Entities
{
    // One change of a patient's therapist, made on the patient's edit form. Append-only:
    // rows are never edited. The names are snapshots, so a therapist who later leaves
    // doesn't rewrite the history. Scoped through the PATIENT's therapist like the
    // patient's other records.
    public class PatientAssignmentHistory : ClinicScopedEntity
    {
        public Guid PatientAssignmentHistoryId { get; set; }
        public Guid PatientId { get; set; }

        // Null when the patient had no therapist before, or has none now.
        public Guid? FromTherapistId { get; set; }
        public string? FromTherapistName { get; set; }
        public Guid? ToTherapistId { get; set; }
        public string? ToTherapistName { get; set; }

        // The profile that made the change. Null never happens for a new row; it is
        // nullable so the history survives if the table is ever backfilled.
        public Guid? ReassignedByProfileId { get; set; }
        public DateTime ReassignedAtUtc { get; set; }
    }
}
