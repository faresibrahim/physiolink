using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PhysioLink.Application.DTOs.Patients;
using PhysioLink.Application.DTOs.Profile;
using PhysioLink.Application.Validators.Patients;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Repositories;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// The optional date of birth and gender on a patient record. The DB tests run against
// a real Postgres (TestDb), in their own clinic.
public class PatientDemographicsTests : IAsyncLifetime
{
    private static readonly DateOnly Born = new(1985, 6, 15);

    private readonly Guid _clinic = Guid.NewGuid();

    [Fact]
    public async Task AreSaved_Changed_AndCleared()
    {
        await using var db = Context();
        var service = Service(db);

        var created = await service.CreateAsync(new CreatePatientDto
        {
            FirstName = "Test", LastName = "Patient", Diagnosis = "Test fixture", PhoneNumber = "+970599200009",
            Username = $"demographics.{Guid.NewGuid().ToString("N")[..12]}", DateOfBirth = Born, Gender = Gender.Female
        });
        var read = await service.GetByIdAsync(created.PatientId);
        Assert.Equal(Born, read!.DateOfBirth);
        Assert.Equal(Gender.Female, read.Gender);

        await service.UpdateAsync(created.PatientId, Edit(read, Born.AddDays(1), Gender.Male));
        read = await service.GetByIdAsync(created.PatientId);
        Assert.Equal(Born.AddDays(1), read!.DateOfBirth);
        Assert.Equal(Gender.Male, read.Gender);

        // The patient app's own profile update knows neither field and keeps them.
        Assert.True(await new PatientRepository(db).UpdatePatientProfileAsync(created.PatientId, new UpdatePatientProfileDto
        {
            FirstName = "Renamed", LastName = "Patient", PhoneNumber = "+970599200009", Diagnosis = "Test fixture"
        }));
        read = await service.GetByIdAsync(created.PatientId);
        Assert.Equal(Born.AddDays(1), read!.DateOfBirth);
        Assert.Equal(Gender.Male, read.Gender);

        await service.UpdateAsync(created.PatientId, Edit(read, null, null));
        read = await service.GetByIdAsync(created.PatientId);
        Assert.Null(read!.DateOfBirth);
        Assert.Null(read.Gender);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("1900-01-01", true)]
    [InlineData("1985-06-15", true)]
    [InlineData("1899-12-31", false)]
    [InlineData("2999-01-01", false)]
    public void DateOfBirth_IsValidated(string? date, bool valid)
    {
        var dto = new CreatePatientDto
        {
            FirstName = "Test", LastName = "Patient", Diagnosis = "Test fixture", PhoneNumber = "1", Username = "t",
            DateOfBirth = date is null ? null : DateOnly.Parse(date)
        };

        Assert.Equal(valid, new CreatePatientValidator().Validate(dto).IsValid);
    }

    [Fact]
    public void Gender_OutsideTheEnum_IsRejected()
    {
        var dto = new UpdatePatientDto
        {
            FirstName = "Test", LastName = "Patient", Diagnosis = "Test fixture", PhoneNumber = "1", Username = "t",
            Gender = (Gender)7
        };

        Assert.False(new UpdatePatientValidator().Validate(dto).IsValid);
    }

    public async Task InitializeAsync()
    {
        await using var db = Context();
        db.Clinics.Add(TestClinic.New(_clinic, "Demographics Test"));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = Context();
        await TestClinic.RemoveAsync(db, _clinic);
    }

    private static UpdatePatientDto Edit(PatientDetailDto patient, DateOnly? born, Gender? gender) => new()
    {
        FirstName = patient.FirstName, LastName = patient.LastName, Username = patient.Username,
        PhoneNumber = patient.PhoneNumber, Diagnosis = patient.Diagnosis, IsActive = true,
        DateOfBirth = born, Gender = gender
    };

    private AdminPatientService Service(PhysioLinkDbContext db) =>
        new(db, new FakeClinicService(_clinic), new PasswordHasher<ApplicationUser>());

    private PhysioLinkDbContext Context()
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(_clinic));
    }
}
