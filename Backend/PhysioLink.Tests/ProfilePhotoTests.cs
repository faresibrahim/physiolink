using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// A profile's picture: set in Settings by the profile itself, shown to the clinic login on
// the picker, never across clinics.
public class ProfilePhotoTests
{
    // Just enough of each format for the type check, which reads the file's own bytes.
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 4, 5, 6];

    [Fact]
    public async Task APhoto_ShowsOnThePickerAndIsServedToTheClinicLogin()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var therapist = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var picker = clinic.Client((await clinic.LoginClinicAsync()).AccessToken);

        Assert.All(await ListAsync(picker), p => Assert.Null(p.PhotoUpdatedAt));
        Assert.Equal(HttpStatusCode.NotFound, (await picker.GetAsync(PhotoUrl(clinic.TherapistProfile))).StatusCode);

        var upload = await UploadAsync(clinic.Client(therapist.AccessToken), Png);
        Assert.Equal(HttpStatusCode.NoContent, upload.StatusCode);

        var listed = await ListAsync(picker);
        Assert.NotNull(listed.Single(p => p.ProfileId == clinic.TherapistProfile.ClinicProfileId).PhotoUpdatedAt);
        Assert.Null(listed.Single(p => p.ProfileId == clinic.Owner.ClinicProfileId).PhotoUpdatedAt);

        var photo = await picker.GetAsync(PhotoUrl(clinic.TherapistProfile));
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/png", photo.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await photo.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task ANewPhoto_ReplacesTheOldOne_AndRemovingItGoesBackToNone()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var therapist = clinic.Client((await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).AccessToken);
        var picker = clinic.Client((await clinic.LoginClinicAsync()).AccessToken);

        await UploadAsync(therapist, Png);
        var first = (await ListAsync(picker)).Single(p => p.ProfileId == clinic.TherapistProfile.ClinicProfileId).PhotoUpdatedAt;

        await Task.Delay(20);
        await UploadAsync(therapist, Jpeg);
        var second = (await ListAsync(picker)).Single(p => p.ProfileId == clinic.TherapistProfile.ClinicProfileId).PhotoUpdatedAt;
        Assert.True(second > first, "the version in the URL must change with the photo");
        Assert.Equal(Jpeg, await picker.GetByteArrayAsync(PhotoUrl(clinic.TherapistProfile)));

        await using (var db = clinic.Db())
            Assert.Equal(1, await db.ProfilePhotos.CountAsync(p => p.ClinicProfileId == clinic.TherapistProfile.ClinicProfileId));

        Assert.Equal(HttpStatusCode.NoContent, (await therapist.DeleteAsync("api/v1/profiles/me/photo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await therapist.DeleteAsync("api/v1/profiles/me/photo")).StatusCode);
        Assert.All(await ListAsync(picker), p => Assert.Null(p.PhotoUpdatedAt));
        Assert.Equal(HttpStatusCode.NotFound, (await picker.GetAsync(PhotoUrl(clinic.TherapistProfile))).StatusCode);

        // And a new one can be added again after a removal.
        Assert.Equal(HttpStatusCode.NoContent, (await UploadAsync(therapist, Png)).StatusCode);
    }

    [Fact]
    public async Task AProfile_SetsOnlyItsOwnPhoto()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var owner = clinic.Client((await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword)).AccessToken);
        var picker = clinic.Client((await clinic.LoginClinicAsync()).AccessToken);

        await UploadAsync(owner, Png);

        var listed = await ListAsync(picker);
        Assert.NotNull(listed.Single(p => p.ProfileId == clinic.Owner.ClinicProfileId).PhotoUpdatedAt);
        Assert.Null(listed.Single(p => p.ProfileId == clinic.TherapistProfile.ClinicProfileId).PhotoUpdatedAt);

        var me = await owner.GetFromJsonAsync<ProfileSummaryDto>("api/v1/profiles/me");
        Assert.Equal(clinic.Owner.ClinicProfileId, me!.ProfileId);
        Assert.NotNull(me.PhotoUpdatedAt);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("svg")]
    [InlineData("text")]
    [InlineData("toobig")]
    public async Task APhotoThatIsNotAnImageUnderTheLimit_IsRefused_AndNothingIsStored(string kind)
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var therapist = clinic.Client((await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).AccessToken);

        var bytes = kind switch
        {
            "empty" => [],
            // Refused on purpose: it can carry script.
            "svg" => "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray(),
            "text" => "not a picture"u8.ToArray(),
            _ => new byte[ProfilePhotoService.MaxPhotoBytes + 1]
        };
        if (kind == "toobig") Png.CopyTo(bytes, 0);

        var response = await UploadAsync(therapist, bytes);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = clinic.Db();
        Assert.Empty(await db.ProfilePhotos.AsNoTracking().Where(p => p.ClinicId == clinic.ClinicId).ToListAsync());
    }

    [Fact]
    public async Task APhoto_IsNeverShownToAnotherClinic()
    {
        await using var clinicA = await SignInFixture.CreateAsync();
        await using var clinicB = await SignInFixture.CreateAsync();
        var therapist = clinicA.Client((await clinicA.UnlockAsync(clinicA.TherapistProfile, SignInFixture.Pin)).AccessToken);
        await UploadAsync(therapist, Png);

        var otherPicker = clinicB.Client((await clinicB.LoginClinicAsync()).AccessToken);

        Assert.Equal(HttpStatusCode.NotFound, (await otherPicker.GetAsync(PhotoUrl(clinicA.TherapistProfile))).StatusCode);
        Assert.DoesNotContain(await ListAsync(otherPicker), p => p.ProfileId == clinicA.TherapistProfile.ClinicProfileId);
    }

    [Fact]
    public async Task APatientToken_CannotReadOrSetPhotos()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var therapist = clinic.Client((await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).AccessToken);
        await UploadAsync(therapist, Png);
        var patient = clinic.Client((await clinic.LoginPatientAsync()).AccessToken);

        Assert.Equal(HttpStatusCode.Forbidden, (await patient.GetAsync(PhotoUrl(clinic.TherapistProfile))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(patient, Png)).StatusCode);
    }

    private static string PhotoUrl(ClinicProfile profile) => $"api/v1/profiles/{profile.ClinicProfileId}/photo";

    private static async Task<List<ProfileSummaryDto>> ListAsync(HttpClient picker) =>
        (await picker.GetFromJsonAsync<List<ProfileSummaryDto>>("api/v1/profiles"))!;

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] bytes)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", "photo" } };
        return client.PutAsync("api/v1/profiles/me/photo", form);
    }
}
