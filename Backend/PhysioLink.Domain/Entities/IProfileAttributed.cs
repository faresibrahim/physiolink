namespace PhysioLink.Domain.Entities
{
    // Records that say which admin panel profile made or last changed them. The database
    // context fills both from the signed-in profile whenever it saves (never from a
    // request). Left alone when nobody is signed in or a patient did it, so existing rows
    // and patient actions stay null. Not a legal signature: it is who was unlocked.
    public interface IProfileAttributed
    {
        Guid? CreatedByProfileId { get; }
        Guid? UpdatedByProfileId { get; }
    }
}
