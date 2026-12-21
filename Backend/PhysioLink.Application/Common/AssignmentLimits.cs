namespace PhysioLink.Application.Common
{
    // The numbers an exercise assignment may have. The patient page's assign form uses the
    // same limits (min/max on its inputs, Views/Patients/Detail.cshtml), and so does Sina's
    // assignment card (wwwroot/js/assistant.js): change all three together.
    public static class AssignmentLimits
    {
        public const int MinSets = 1, MaxSets = 20;
        public const int MinReps = 1, MaxReps = 100;
        public const int MinDurationMinutes = 1, MaxDurationMinutes = 120;
        public const int MinPerWeek = 1, MaxPerWeek = 7;
        public const int MinPerDay = 1, MaxPerDay = 10;
        public const int MaxTherapistNameLength = 200;

        // What the assign form starts with.
        public const int DefaultSets = 3, DefaultReps = 10, DefaultDurationMinutes = 30, DefaultPerWeek = 3;
    }
}
