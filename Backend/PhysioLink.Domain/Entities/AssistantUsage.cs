namespace PhysioLink.Domain.Entities
{
    // How much one clinic used Sina (the assistant) on one day, clinic local time. One row
    // per clinic and day.
    //
    // A counter, not a record of anything a person did: not clinic-scoped or soft-deleted.
    // AssistantUsageService writes it with upserts, always for the signed-in clinic, and
    // anything that reads it must filter by ClinicId itself.
    public class AssistantUsage
    {
        public Guid AssistantUsageId { get; set; }

        public Guid ClinicId { get; set; }

        public DateOnly Day { get; set; }

        // Questions the API accepted (and sent on to the model) that day.
        public int MessageCount { get; set; }

        // Every model call's tokens, tool rounds included. Input counts what the model
        // read, cached or not.
        public long InputTokens { get; set; }
        public long OutputTokens { get; set; }

        // Characters of answers read aloud (Sina's voice).
        public long SpeechCharacters { get; set; }
    }
}
