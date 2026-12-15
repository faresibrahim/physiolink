namespace PhysioLink.Application.Exceptions
{
    /// <summary>
    /// Thrown when the clinic's working hours cannot be narrowed because upcoming
    /// requested or booked slots fall outside the new window. The API maps this to a
    /// 409 carrying only the count: no patient or appointment detail.
    /// </summary>
    public class WorkingHoursConflictException : Exception
    {
        public int Slots { get; }

        public WorkingHoursConflictException(int slots)
            : base("Upcoming requested or booked slots fall outside the new working hours.")
        {
            Slots = slots;
        }
    }
}
