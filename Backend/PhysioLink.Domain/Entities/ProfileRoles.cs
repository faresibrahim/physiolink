namespace PhysioLink.Domain.Entities
{
    // What a profile may do. Strings, not an enum or a bool, so a role such as "Staff"
    // can be added later. They are also the values of the JWT role claim.
    public static class ProfileRoles
    {
        public const string Owner = "Owner";
        public const string Therapist = "Therapist";
    }
}
