namespace PhysioLink.Domain.Enums
{
    // The kinds of clinical note a therapist can write. Stored as a string (not an
    // int like the older enums) so rows read clearly in pgAdmin and a reorder here
    // can never change what an existing note is.
    public enum ClinicalNoteType
    {
        InitialAssessment,
        SoapNote
    }
}
