namespace PhysioLink.Application.Exceptions
{
    /// <summary>
    /// Thrown when a request assigns a therapist who doesn't exist in the current
    /// clinic. Another clinic's therapist reads exactly the same as a made-up id.
    /// </summary>
    public class TherapistNotFoundException : Exception
    {
        public TherapistNotFoundException() : base("Therapist not found.") { }
    }
}
