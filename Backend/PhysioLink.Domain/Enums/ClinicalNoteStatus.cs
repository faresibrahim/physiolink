namespace PhysioLink.Domain.Enums
{
    // Draft notes can be edited and deleted. Signed notes are locked; corrections
    // go in as addenda. Stored as a string (see ClinicalNoteType).
    public enum ClinicalNoteStatus
    {
        Draft,
        Signed
    }
}
