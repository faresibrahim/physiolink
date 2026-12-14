using PhysioLink.Application.Profiles;
using PhysioLink.Application.Services;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Tests;

// The rules and hashing behind a profile's PIN or password. No database.
public class ProfileSecretTests
{
    private readonly SecretHasher _hasher = new();

    private static Therapist NewTherapist(string firstName = "Dana", string lastName = "Saleh") =>
        new(Guid.NewGuid(), firstName, lastName, "dana@example.test", "+970599300001", "Test", isActive: true);

    // ── choosing a PIN ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("000000", true)]
    [InlineData("777777", true)]
    [InlineData("123456", true)]
    [InlineData("012345", true)]
    [InlineData("987654", true)]
    [InlineData("123457", false)]
    [InlineData("112233", false)]
    [InlineData("246802", false)]
    [InlineData("890123", false)]
    public void APinEverybodyTriesFirst_IsWeak(string pin, bool weak) =>
        Assert.Equal(weak, ProfileSecretRules.IsWeakPin(pin));

    // ── hashing ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("482915")]
    [InlineData("a longer owner password")]
    public void Hasher_AcceptsTheRightSecret_AndOnlyThat(string secret)
    {
        var profile = ClinicProfile.ForTherapist(NewTherapist());
        var hash = _hasher.Hash(profile, secret);
        profile.SetSecret(hash, mustChange: false);

        Assert.DoesNotContain(secret, hash);
        Assert.True(hash.Length <= ClinicProfile.MaxSecretHashLength);
        Assert.True(_hasher.Verify(profile, secret));
        Assert.False(_hasher.Verify(profile, secret + "1"));
        Assert.False(_hasher.Verify(profile, ""));
    }

    [Fact]
    public void Hasher_SaltsEachHash()
    {
        var profile = ClinicProfile.ForTherapist(NewTherapist());
        Assert.NotEqual(_hasher.Hash(profile, "482915"), _hasher.Hash(profile, "482915"));
    }

    [Fact]
    public void Hasher_RejectsEverything_WhenNoSecretIsSet()
    {
        var profile = ClinicProfile.ForTherapist(NewTherapist());
        Assert.Null(profile.SecretHash);
        Assert.False(_hasher.Verify(profile, "482915"));
        Assert.False(_hasher.Verify(profile, ""));
    }

    // ── rules ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("482915", true)]
    [InlineData("000000", true)]
    [InlineData("48291", false)]
    [InlineData("4829150", false)]
    [InlineData("48291a", false)]
    [InlineData("48 915", false)]
    [InlineData(" 482915", false)]
    [InlineData("482915\n", false)]
    [InlineData("٤٨٢٩١٥", false)] // Arabic-Indic digits would hash differently
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Pin_IsExactlySixDigits(string? pin, bool valid) =>
        Assert.Equal(valid, ProfileSecretRules.IsValidPin(pin));

    [Theory]
    [InlineData("eightchr", true)]
    [InlineData("كلمة سر طويلة", true)]
    [InlineData("seven77", false)]
    [InlineData("          ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OwnerPassword_HasAtLeastEightCharacters(string? password, bool valid) =>
        Assert.Equal(valid, ProfileSecretRules.IsValidOwnerPassword(password));

    [Fact]
    public void OwnerPassword_HasAMaximumLength()
    {
        Assert.True(ProfileSecretRules.IsValidOwnerPassword(new string('a', 128)));
        Assert.False(ProfileSecretRules.IsValidOwnerPassword(new string('a', 129)));
    }

    // ── the profile ──────────────────────────────────────────────────────────

    [Fact]
    public void NewProfiles_AreActive_WithNoSecret()
    {
        var therapist = NewTherapist();
        var forTherapist = ClinicProfile.ForTherapist(therapist);
        var forOwner = ClinicProfile.ForOwner(therapist.ClinicId, "  Clinic Owner ");

        Assert.Equal(ProfileRoles.Therapist, forTherapist.Role);
        Assert.Equal(therapist.TherapistId, forTherapist.TherapistId);
        Assert.Equal(therapist.ClinicId, forTherapist.ClinicId);
        Assert.Equal("Dana Saleh", forTherapist.DisplayName);

        Assert.Equal(ProfileRoles.Owner, forOwner.Role);
        Assert.Null(forOwner.TherapistId);
        Assert.Equal("Clinic Owner", forOwner.DisplayName);

        Assert.All(new[] { forTherapist, forOwner }, p =>
        {
            Assert.True(p.IsActive);
            Assert.Null(p.SecretHash);
            Assert.Equal(1, p.SecretVersion);
        });
    }

    [Fact]
    public void SpacesAroundATherapistsNames_AreDropped() =>
        Assert.Equal("Dana Saleh", ClinicProfile.ForTherapist(NewTherapist("Dana ", " Saleh ")).DisplayName);

    [Fact]
    public void ALongestPossibleTherapistName_Fits()
    {
        var profile = ClinicProfile.ForTherapist(NewTherapist(new string('a', 100), new string('b', 100)));
        Assert.Equal(ClinicProfile.MaxDisplayNameLength, profile.DisplayName.Length);
    }

    [Fact]
    public void EverySecretChange_AndDeactivation_RaisesTheSecretVersion()
    {
        var profile = ClinicProfile.ForTherapist(NewTherapist());

        profile.SetSecret("hash-1", mustChange: true);
        Assert.Equal(2, profile.SecretVersion);
        Assert.True(profile.MustChangeSecret);

        profile.SetSecret("hash-2", mustChange: false);
        Assert.Equal(3, profile.SecretVersion);
        Assert.False(profile.MustChangeSecret);

        profile.Rename("Dana Nasser");
        Assert.Equal(3, profile.SecretVersion);

        profile.Deactivate();
        profile.Deactivate(); // already inactive: nothing more to end
        Assert.False(profile.IsActive);
        Assert.Equal(4, profile.SecretVersion);
    }
}
