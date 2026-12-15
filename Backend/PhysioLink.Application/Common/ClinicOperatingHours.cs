namespace PhysioLink.Application.Common
{
    // A clinic's operating window, in clinic-local hours: appointments can start at
    // each whole hour in [Open, Close). Close is when the clinic shuts, so with 8-18
    // the last appointment starts at 17:00. The slot grid, slot creation and the
    // Settings page all read it through here so they cannot drift apart.
    public static class ClinicOperatingHours
    {
        public const int DefaultOpenHour = 8;
        public const int DefaultCloseHour = 18;

        // Close may be 24 (midnight) so a clinic can run to the end of the day.
        public const int MinOpenHour = 0;
        public const int MaxCloseHour = 24;

        public static bool IsValid(int openHour, int closeHour) =>
            openHour >= MinOpenHour && closeHour <= MaxCloseHour && openHour < closeHour;

        // What was stored, or the default when the row was never set (or is nonsense).
        public static (int Open, int Close) Normalize(int openHour, int closeHour) =>
            IsValid(openHour, closeHour) ? (openHour, closeHour) : (DefaultOpenHour, DefaultCloseHour);

        // Whether a slot starting at this clinic-local hour is inside the window.
        public static bool Contains(int openHour, int closeHour, int localHour) =>
            localHour >= openHour && localHour < closeHour;
    }
}
