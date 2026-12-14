using System.ComponentModel.DataAnnotations;
using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel.ViewModels;

// The Settings page: clinic details, letterhead logo, the admin's password, language.
public class SettingsViewModel
{
    public ClinicSettingsForm Clinic { get; set; } = new();
    public ChangePasswordForm Password { get; set; } = new();

    // The Security tab's table. Null when it couldn't be loaded.
    public List<TherapistPinResponse>? TherapistPins { get; set; }

    // The signed-in admin's login email (read-only here).
    public string LoginEmail { get; set; } = string.Empty;

    public bool HasLogo { get; set; }

    // Cache-buster for the logo <img> (the logo's last change, in ticks).
    public long LogoVersion { get; set; }
}

// Lengths match the Clinics columns.
public class ClinicSettingsForm
{
    [Required(ErrorMessage = "Clinic name is required.")]
    [StringLength(200, ErrorMessage = "Clinic name cannot exceed 200 characters.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Address is required.")]
    [StringLength(500, ErrorMessage = "Address cannot exceed 500 characters.")]
    public string Address { get; set; } = string.Empty;

    [Required(ErrorMessage = "Phone number is required.")]
    [StringLength(20, ErrorMessage = "Phone number cannot exceed 20 characters.")]
    public string PhoneNumber { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email is required.")]
    [StringLength(200, ErrorMessage = "Email cannot exceed 200 characters.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    public string Email { get; set; } = string.Empty;
}

public class ChangePasswordForm
{
    public const int MinLength = 8;

    [Required(ErrorMessage = "Enter your current password.")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter a new password.")]
    [StringLength(128, MinimumLength = MinLength, ErrorMessage = "The new password must be at least 8 characters.")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Confirm the new password.")]
    [Compare(nameof(NewPassword), ErrorMessage = "The passwords don't match.")]
    public string ConfirmPassword { get; set; } = string.Empty;
}
