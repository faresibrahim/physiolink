using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs.Therapists;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Assistant.Tools;

// Whose schedule a tool works on. A therapist: themselves, and only themselves. The owner:
// one therapist by name, or the fallback (the patient's therapist, when booking).
internal static class TherapistLookup
{
    // More than any clinic has, so the list can be read in one go.
    private const int MaxTherapists = 200;

    public static string Name(TherapistDto t) => $"{t.FirstName} {t.LastName}";

    public static async Task<(TherapistDto? Therapist, string? Refusal)> FindAsync(
        IAdminTherapistService therapists,
        ICurrentClinicService current,
        string? query,
        string othersRefusal,
        Guid? fallback,
        string missingRefusal)
    {
        // Already scoped: a therapist's list is their own row.
        var all = (await therapists.GetAllAsync(1, MaxTherapists)).Items;

        if (current.GetCurrentRole() == ProfileRoles.Therapist)
        {
            var self = all.FirstOrDefault(x => x.TherapistId == current.GetCurrentTherapistId());
            if (self is null)
                return (null, "Error: this profile has no schedule.");
            if (query is not null && NameMatching.Find([self], Name, query).Kind == NameMatching.MatchKind.None)
                return (null, othersRefusal);
            return (self, null);
        }

        if (query is null)
        {
            var byId = fallback is Guid id ? all.FirstOrDefault(x => x.TherapistId == id) : null;
            return byId is null ? (null, missingRefusal) : (byId, null);
        }

        var found = NameMatching.Find(all, Name, query, max: 10);
        if (found.Kind == NameMatching.MatchKind.None)
            return (null, "Error: no therapist with that name. The clinic's therapists: " +
                          string.Join(", ", all.Select(Name)) + ".");
        if (found.Items.Count > 1)
            return (null, "Error: more than one therapist matches: " + string.Join(", ", found.Items.Select(Name)) +
                          ". Ask the user which one.");
        return (found.Items[0], null);
    }
}
