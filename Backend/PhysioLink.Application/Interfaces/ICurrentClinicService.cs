using PhysioLink.Domain.Entities;

namespace PhysioLink.Application.Interfaces
{
    // Who the current request is for, from the JWT. Everything is null when there is no
    // signed-in user (background jobs, the support endpoint).
    public interface ICurrentClinicService
    {
        public Guid? GetCurrentClinicId();

        // The unlocked profile. Null for patients.
        Guid? GetCurrentProfileId();

        // A ProfileRoles value, or UserRoles.Patient.
        string? GetCurrentRole();

        // Only for a Therapist profile.
        Guid? GetCurrentTherapistId();
    }

    public static class CurrentClinicServiceExtensions
    {
        // Whose patients and slots the current request may touch. Null means no limit
        // within the clinic. Guid.Empty matches nobody: a therapist token without its
        // therapist, or a role nobody has decided on yet, sees nothing instead of all.
        public static Guid? GetTherapistScope(this ICurrentClinicService current) =>
            current.GetCurrentRole() switch
            {
                null or ProfileRoles.Owner or UserRoles.Patient => null,
                ProfileRoles.Therapist => current.GetCurrentTherapistId() ?? Guid.Empty,
                _ => Guid.Empty
            };

        // For the things that hang off a therapist rather than a patient: their own row
        // and their schedule. Therapists has no therapist filter, so this must be asked.
        public static bool CanAccessTherapist(this ICurrentClinicService current, Guid therapistId) =>
            current.GetTherapistScope() is not { } scope || scope == therapistId;
    }
}
