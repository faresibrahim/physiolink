using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Domain.Exceptions;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Tests;

// Task 2 of clinical notes: the status rules on the entity. No database.
public class ClinicalNoteEntityTests
{
    private static readonly Guid PatientId = Guid.NewGuid();
    private static readonly Guid TherapistId = Guid.NewGuid();
    private static readonly Guid OtherTherapistId = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 10);

    private static ClinicalNote NewDraft() =>
        new(PatientId, TherapistId, "Dana Saleh", appointmentId: null, ClinicalNoteType.SoapNote, "soap_note", 1, Today)
        {
            ClinicId = Guid.NewGuid()
        };

    private static ClinicalNote NewSigned()
    {
        var note = NewDraft();
        note.Sign(TherapistId, "Dana Saleh", DateTime.UtcNow);
        return note;
    }

    [Fact]
    public void New_Note_Is_An_Empty_Draft()
    {
        var note = NewDraft();

        Assert.Equal(ClinicalNoteStatus.Draft, note.Status);
        Assert.Equal("{}", note.Content);
        Assert.NotEqual(Guid.Empty, note.ClinicalNoteId);
        Assert.Null(note.SignedAtUtc);
        Assert.Empty(note.Addenda);
    }

    [Fact]
    public void Draft_Can_Be_Updated()
    {
        var note = NewDraft();

        note.UpdateDraft(OtherTherapistId, "Omar Nasser", Today.AddDays(-1), "{\"pain_today\":4}", painScore: 4);

        Assert.Equal(OtherTherapistId, note.TherapistId);
        Assert.Equal("Omar Nasser", note.TherapistName);
        Assert.Equal(Today.AddDays(-1), note.VisitDate);
        Assert.Equal("{\"pain_today\":4}", note.Content);
        Assert.Equal(4, note.PainScore);
    }

    [Fact]
    public void Signing_Locks_The_Note_And_Records_Who_And_When()
    {
        var note = NewDraft();
        var now = new DateTime(2026, 12, 10, 12, 30, 0, DateTimeKind.Unspecified);

        note.Sign(OtherTherapistId, "Omar Nasser", now);

        Assert.True(note.IsSigned);
        Assert.Equal(OtherTherapistId, note.SignedByTherapistId);
        Assert.Equal("Omar Nasser", note.SignedByTherapistName);
        Assert.Equal(now, note.SignedAtUtc);
        Assert.Equal(DateTimeKind.Utc, note.SignedAtUtc!.Value.Kind);
    }

    [Fact]
    public void Cannot_Update_A_Signed_Note()
    {
        var note = NewSigned();

        Assert.Throws<ClinicalNoteStateException>(() =>
            note.UpdateDraft(TherapistId, "Dana Saleh", Today, "{}", painScore: null));
    }

    [Fact]
    public void Cannot_Sign_Twice()
    {
        var note = NewSigned();
        var firstSignedAt = note.SignedAtUtc;

        Assert.Throws<ClinicalNoteStateException>(() => note.Sign(OtherTherapistId, "Omar Nasser", DateTime.UtcNow));
        Assert.Equal(firstSignedAt, note.SignedAtUtc);
        Assert.Equal(TherapistId, note.SignedByTherapistId);
    }

    [Fact]
    public void Cannot_Delete_A_Signed_Note()
    {
        var note = NewSigned();

        Assert.Throws<ClinicalNoteStateException>(note.DeleteDraft);
        Assert.False(note.IsDeleted);
    }

    [Fact]
    public void Draft_Can_Be_Soft_Deleted()
    {
        var note = NewDraft();

        note.DeleteDraft();

        Assert.True(note.IsDeleted);
    }

    [Fact]
    public void Cannot_Add_An_Addendum_To_A_Draft()
    {
        var note = NewDraft();

        Assert.Throws<ClinicalNoteStateException>(() => note.AddAddendum(TherapistId, "Dana Saleh", "Correction"));
        Assert.Empty(note.Addenda);
    }

    [Fact]
    public void Addendum_On_A_Signed_Note_Is_Added_In_The_Same_Clinic()
    {
        var note = NewSigned();

        var addendum = note.AddAddendum(OtherTherapistId, "Omar Nasser", "Pain was 5/10, not 4/10.");

        Assert.Single(note.Addenda);
        Assert.Equal(note.ClinicalNoteId, addendum.ClinicalNoteId);
        Assert.Equal(note.ClinicId, addendum.ClinicId);
        Assert.Equal(OtherTherapistId, addendum.TherapistId);
        Assert.Equal("Omar Nasser", addendum.TherapistName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Addendum_Needs_Text(string text)
    {
        var note = NewSigned();

        Assert.Throws<ArgumentException>(() => note.AddAddendum(TherapistId, "Dana Saleh", text));
    }

    [Fact]
    public void Addendum_Text_Is_Capped_At_4000_Characters()
    {
        var note = NewSigned();

        note.AddAddendum(TherapistId, "Dana Saleh", new string('a', 4000));
        Assert.Throws<ArgumentException>(() => note.AddAddendum(TherapistId, "Dana Saleh", new string('a', 4001)));
    }
}

// The EF mapping for clinical notes, read from the design-time model. Builds the
// model only; never connects to a database.
public class ClinicalNoteModelTests
{
    private static IModel Model()
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql("Host=localhost;Database=model_only")
            .EnableServiceProviderCaching(false)
            .Options;
        using var context = new PhysioLinkDbContext(options, new FakeClinicService(Guid.NewGuid()));
        return context.GetService<IDesignTimeModel>().Model;
    }

    private static IEntityType Note => Model().FindEntityType(typeof(ClinicalNote))!;
    private static IEntityType Addendum => Model().FindEntityType(typeof(ClinicalNoteAddendum))!;

    [Fact]
    public void Both_Tables_Have_The_Clinic_Query_Filter()
    {
        Assert.NotNull(Note.GetQueryFilter());
        Assert.NotNull(Addendum.GetQueryFilter());
        Assert.Contains("ClinicId", Note.GetQueryFilter()!.ToString());
        Assert.Contains("ClinicId", Addendum.GetQueryFilter()!.ToString());
    }

    [Fact]
    public void Content_Is_Jsonb_And_VisitDate_Is_Date()
    {
        Assert.Equal("jsonb", Note.FindProperty(nameof(ClinicalNote.Content))!.GetColumnType());
        Assert.Equal("date", Note.FindProperty(nameof(ClinicalNote.VisitDate))!.GetColumnType());
    }

    [Fact]
    public void Version_Is_The_Xmin_Concurrency_Token()
    {
        var version = Note.FindProperty(nameof(ClinicalNote.Version))!;

        Assert.True(version.IsConcurrencyToken);
        Assert.Equal("xmin", version.GetColumnName());
        Assert.Equal("xid", version.GetColumnType());
    }

    [Fact]
    public void Enums_Are_Stored_As_Strings()
    {
        Assert.Equal(typeof(string), Note.FindProperty(nameof(ClinicalNote.NoteType))!.GetProviderClrType());
        Assert.Equal(typeof(string), Note.FindProperty(nameof(ClinicalNote.Status))!.GetProviderClrType());
    }

    [Fact]
    public void Keys_Are_Never_Generated_By_EF()
    {
        Assert.Equal(ValueGenerated.Never, Note.FindProperty(nameof(ClinicalNote.ClinicalNoteId))!.ValueGenerated);
        Assert.Equal(ValueGenerated.Never, Addendum.FindProperty(nameof(ClinicalNoteAddendum.ClinicalNoteAddendumId))!.ValueGenerated);
    }

    [Fact]
    public void One_Live_Note_Per_Appointment()
    {
        var index = Note.GetIndexes().Single(i =>
            i.Properties.Select(p => p.Name).SequenceEqual([nameof(ClinicalNote.AppointmentId)]));

        Assert.True(index.IsUnique);
        Assert.Equal("\"AppointmentId\" IS NOT NULL AND \"IsDeleted\" = false", index.GetFilter());
    }

    [Fact]
    public void Patient_Notes_Index_Sorts_Newest_Visit_First()
    {
        var index = Note.GetIndexes().Single(i => i.GetDatabaseName() == "IX_ClinicalNotes_ClinicId_PatientId_VisitDate");

        Assert.Equal(["ClinicId", "PatientId", "VisitDate"], index.Properties.Select(p => p.Name));
        Assert.Equal([false, false, true], index.IsDescending!);
    }

    [Fact]
    public void Foreign_Keys_Restrict_Deletes()
    {
        Assert.All(Note.GetForeignKeys().Concat(Addendum.GetForeignKeys()),
            fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));

        var targets = Note.GetForeignKeys().Select(fk => fk.PrincipalEntityType.ClrType).ToList();
        Assert.Contains(typeof(Patient), targets);
        Assert.Contains(typeof(Appointment), targets);
        Assert.Contains(typeof(Clinic), targets);
        Assert.Equal(2, targets.Count(t => t == typeof(Therapist))); // author + signer
    }

    [Fact]
    public void Lengths_And_Pain_Score_Range_Are_Enforced_In_The_Database()
    {
        Assert.Equal(50, Note.FindProperty(nameof(ClinicalNote.TemplateKey))!.GetMaxLength());
        Assert.Equal(4000, Addendum.FindProperty(nameof(ClinicalNoteAddendum.Text))!.GetMaxLength());
        Assert.Contains(Note.GetCheckConstraints(), c => c.Name == "CK_ClinicalNotes_PainScore");
    }
}
