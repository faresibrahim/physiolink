using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.API.Controllers.Admin;
using PhysioLink.Application.ClinicalNotes.Templates;
using PhysioLink.Application.DTOs.ClinicalNotes;
using PhysioLink.Application.Validators.ClinicalNotes;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// Task 9 of clinical notes: pilot feedback on the forms, against a real Postgres
// (TestDb). Each test brings its own two clinics and removes its rows afterwards.
public class TemplateFeedbackTests : IAsyncLifetime
{
    private readonly Guid _clinicA = Guid.NewGuid();
    private readonly Guid _clinicB = Guid.NewGuid();

    private static PhysioLinkDbContext Context(Guid clinicId)
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(clinicId));
    }

    private static TemplateFeedbackService Service(PhysioLinkDbContext db, Guid clinicId) =>
        new(db, new FakeClinicService(clinicId), ClinicalNoteTemplateRegistry.CreateDefault(),
            NullLogger<TemplateFeedbackService>.Instance);

    public async Task InitializeAsync()
    {
        await using var db = Context(_clinicA);
        var clinicA = new Clinic("Feedback Test A", "Addr", "+970599100011", $"fa.{Guid.NewGuid():N}@example.test", true);
        var clinicB = new Clinic("Feedback Test B", "Addr", "+970599100012", $"fb.{Guid.NewGuid():N}@example.test", true);
        typeof(Clinic).GetProperty(nameof(Clinic.ClinicId))!.SetValue(clinicA, _clinicA);
        typeof(Clinic).GetProperty(nameof(Clinic.ClinicId))!.SetValue(clinicB, _clinicB);
        db.Clinics.AddRange(clinicA, clinicB);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = Context(_clinicA);
        var ids = new object[] { _clinicA, _clinicB };
        await db.Database.ExecuteSqlRawAsync("DELETE FROM \"TemplateFeedback\" WHERE \"ClinicId\" IN ({0}, {1})", ids);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Clinics\" WHERE \"ClinicId\" IN ({0}, {1})", ids);
    }

    [Fact]
    public async Task Submit_Stores_The_Form_Version_And_Section_For_The_Current_Clinic()
    {
        Guid id;
        await using (var db = Context(_clinicA))
        {
            var result = await Service(db, _clinicA).SubmitAsync(new CreateTemplateFeedbackDto
            {
                TemplateKey = SoapNoteV1.Key,
                TemplateVersion = 1,
                SectionKey = "subjective",
                Message = "  Add a field for sleep quality.  "
            });

            Assert.True(result.Succeeded);
            id = result.Value!.TemplateFeedbackId;
            Assert.Equal("subjective", result.Value.SectionKey);
        }

        await using (var db = Context(_clinicA))
        {
            var row = await db.TemplateFeedback.AsNoTracking().SingleAsync(f => f.TemplateFeedbackId == id);
            Assert.Equal(_clinicA, row.ClinicId);
            Assert.Equal(SoapNoteV1.Key, row.TemplateKey);
            Assert.Equal(1, row.TemplateVersion);
            Assert.Equal("subjective", row.SectionKey);
            Assert.Equal("Add a field for sleep quality.", row.Message);
            Assert.True(row.CreatedAt > DateTime.UtcNow.AddMinutes(-5));
        }

        // Another clinic doesn't see it.
        await using (var db = Context(_clinicB))
        {
            Assert.False(await db.TemplateFeedback.AnyAsync(f => f.TemplateFeedbackId == id));
        }
    }

    [Fact]
    public async Task Submit_Without_A_Section_Is_About_The_Whole_Form()
    {
        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).SubmitAsync(new CreateTemplateFeedbackDto
        {
            TemplateKey = InitialAssessmentV1.Key, TemplateVersion = 1, SectionKey = " ", Message = "Too long overall."
        });

        Assert.True(result.Succeeded);
        Assert.Null(result.Value!.SectionKey);
    }

    [Fact]
    public async Task Submit_Rejects_Unknown_Forms_And_Sections_Without_Storing_Anything()
    {
        await using (var db = Context(_clinicA))
        {
            var service = Service(db, _clinicA);

            var unknownForm = await service.SubmitAsync(new CreateTemplateFeedbackDto
            {
                TemplateKey = "no_such_form", TemplateVersion = 1, Message = "x"
            });
            Assert.Equal(ClinicalNoteOutcome.ValidationFailed, unknownForm.Outcome);
            Assert.Contains("templateKey", unknownForm.Errors!.Keys);

            var unknownVersion = await service.SubmitAsync(new CreateTemplateFeedbackDto
            {
                TemplateKey = SoapNoteV1.Key, TemplateVersion = 99, Message = "x"
            });
            Assert.Contains("templateKey", unknownVersion.Errors!.Keys);

            var unknownSection = await service.SubmitAsync(new CreateTemplateFeedbackDto
            {
                TemplateKey = SoapNoteV1.Key, TemplateVersion = 1, SectionKey = "no_such_section", Message = "x"
            });
            Assert.Contains("sectionKey", unknownSection.Errors!.Keys);

            var blank = await service.SubmitAsync(new CreateTemplateFeedbackDto
            {
                TemplateKey = SoapNoteV1.Key, TemplateVersion = 1, Message = "   "
            });
            Assert.Contains("message", blank.Errors!.Keys);

            // The 400 is a ValidationProblemDetails that never echoes the message.
            var http = Assert.IsType<BadRequestObjectResult>(ClinicalNotesController.ToErrorResult(unknownSection));
            Assert.IsType<ValidationProblemDetails>(http.Value);
        }

        await using (var db = Context(_clinicA))
        {
            Assert.False(await db.TemplateFeedback.AnyAsync());
        }
    }
}

// The request and entity rules, without a database.
public class TemplateFeedbackRulesTests
{
    [Fact]
    public void Request_Rules()
    {
        var validator = new CreateTemplateFeedbackValidator();

        Assert.True(validator.Validate(new CreateTemplateFeedbackDto
        {
            TemplateKey = SoapNoteV1.Key, TemplateVersion = 1, Message = "ok"
        }).IsValid);

        var failed = validator.Validate(new CreateTemplateFeedbackDto()).Errors.Select(e => e.PropertyName).ToHashSet();
        Assert.Contains("TemplateKey", failed);
        Assert.Contains("TemplateVersion", failed);
        Assert.Contains("Message", failed);

        Assert.False(validator.Validate(new CreateTemplateFeedbackDto
        {
            TemplateKey = SoapNoteV1.Key, TemplateVersion = 1, Message = new string('a', TemplateFeedback.MaxMessageLength + 1)
        }).IsValid);
        Assert.True(validator.Validate(new CreateTemplateFeedbackDto
        {
            TemplateKey = SoapNoteV1.Key, TemplateVersion = 1, Message = new string('a', TemplateFeedback.MaxMessageLength)
        }).IsValid);
    }

    [Fact]
    public void Entity_Rejects_A_Blank_Or_Too_Long_Message()
    {
        Assert.Throws<ArgumentException>(() => new TemplateFeedback(Guid.NewGuid(), SoapNoteV1.Key, 1, null, " "));
        Assert.Throws<ArgumentException>(() =>
            new TemplateFeedback(Guid.NewGuid(), SoapNoteV1.Key, 1, null, new string('a', TemplateFeedback.MaxMessageLength + 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TemplateFeedback(Guid.NewGuid(), SoapNoteV1.Key, 0, null, "x"));
    }
}
