namespace PhysioLink.Domain.Entities
{
    // ApplicationUser.Role: who a login belongs to. What staff may do comes from their
    // profile (ProfileRoles), not from this.
    public static class UserRoles
    {
        // The clinic's shared login. No token carries this as a role.
        public const string ClinicAdmin = "ClinicAdmin";
        public const string Patient = "Patient";
    }
}
