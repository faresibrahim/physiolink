namespace PhysioLink.Domain.Exceptions
{
    // Thrown when a clinical note is asked to do something its status doesn't allow
    // (edit or delete a signed note, sign twice, add an addendum to a draft). The
    // service maps it to 409. Messages never contain note content.
    public class ClinicalNoteStateException : InvalidOperationException
    {
        public ClinicalNoteStateException(string message) : base(message) { }
    }
}
