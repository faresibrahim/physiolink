namespace PhysioLink.Application.DTOs.Support
{
    public class SupportClinicDto
    {
        public Guid ClinicId { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public List<SupportOwnerDto> Owners { get; set; } = [];
    }

    public class SupportOwnerDto
    {
        public Guid ProfileId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public bool IsLocked { get; set; }

        // Still on the temporary password support gave them.
        public bool MustChangePassword { get; set; }
    }

    public class CreateOwnerDto
    {
        public required string DisplayName { get; set; }
        public required string TemporaryPassword { get; set; }
    }

    public class ResetOwnerPasswordDto
    {
        public required string TemporaryPassword { get; set; }
    }

    public enum SupportOutcome
    {
        Ok,
        NotFound,
        Conflict
    }

    // Owner is set only when Outcome is Ok.
    public record SupportResult(SupportOutcome Outcome, SupportOwnerDto? Owner = null);
}
