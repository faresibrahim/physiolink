using System.Globalization;

namespace PhysioLink.AdminPanel.Helpers;

// Date of birth and gender as the panel accepts and shows them. Personal data: never log it.
public static class PatientDemographics
{
    public static readonly DateOnly EarliestBirthDate = new(1900, 1, 1);

    // English resource key; the same words the API's validator uses.
    public const string BirthDateError = "Date of birth must be between 1900 and today.";

    public static bool IsPlausibleBirthDate(DateOnly? date) =>
        date is not { } value
        || (value >= EarliestBirthDate && value <= DateOnly.FromDateTime(ClinicTime.Today));

    // Whole years on the given day; null for a day before the birth.
    public static int? AgeOn(DateOnly dateOfBirth, DateOnly day)
    {
        if (day < dateOfBirth) return null;
        var years = day.Year - dateOfBirth.Year;
        return dateOfBirth.AddYears(years) > day ? years - 1 : years;
    }

    public static string Format(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
