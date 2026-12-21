using System.Text.Json;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Patients;
using PhysioLink.Application.DTOs.Slots;
using PhysioLink.Application.DTOs.Therapists;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Assistant.Tools;

namespace PhysioLink.Tests.Assistant;

// Task 8: Sina prepares a booking in an open slot and never books. propose_appointment
// against fake services; scoping by the real services is in AssistantScopingTests.
public class AssistantBookingTests
{
    private static readonly Guid Mayra = Guid.NewGuid();
    private static readonly Guid Basel = Guid.NewGuid();
    private static readonly Guid Ahmad = Guid.NewGuid();

    private static readonly TherapistDto MayraHandal = Therapist(Mayra, "Mayra", "Handal");
    private static readonly TherapistDto BaselNasser = Therapist(Basel, "Basel", "Nasser");

    private static TherapistDto Therapist(Guid id, string first, string last, bool active = true) => new()
    {
        TherapistId = id, FirstName = first, LastName = last, Email = "t@example.test",
        PhoneNumber = "+970599000000", Speciality = "Sports", IsActive = active
    };

    private static PatientDetailDto Patient(Guid? therapist = null, bool active = true) => new()
    {
        PatientId = Ahmad, FirstName = "Ahmad", LastName = "Saleh", Username = "ahmad", PhoneNumber = "+970599000000",
        Diagnosis = "Knee", TherapistId = therapist, TherapistName = null, IsActive = active, Exercises = [], Appointments = []
    };

    // A Thursday at least a week away, so no hour of it has passed.
    private static readonly DateOnly Thursday = NextThursday();

    private static DateOnly NextThursday()
    {
        var day = DateOnly.FromDateTime(ClinicTime.Today).AddDays(7);
        while (day.DayOfWeek != DayOfWeek.Thursday) day = day.AddDays(1);
        return day;
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd");

    private static DateTime At(DateOnly day, int hour) => ClinicTime.ToUtc(day.ToDateTime(new TimeOnly(hour, 0)));

    private static JsonElement Input(object value) => JsonSerializer.SerializeToElement(value);

    private static ICurrentClinicService AsTherapist(Guid id) => new FakeClinicService(Guid.NewGuid(), therapistId: id);
    private static ICurrentClinicService AsOwner() => new FakeClinicService(Guid.NewGuid(), role: ProfileRoles.Owner);

    // A therapist's lists are their own (the real services scope them); the owner's are everyone's.
    private static (ProposeAppointmentTool Tool, AssistantProposals Proposals, FakeSlots Slots) Tool(
        ICurrentClinicService current, PatientDetailDto? patient, FakeSlots slots, params TherapistDto[] staff)
    {
        if (staff.Length == 0) staff = [MayraHandal, BaselNasser];
        var owner = current.GetCurrentRole() == ProfileRoles.Owner;
        if (!owner)
        {
            staff = staff.Where(t => t.TherapistId == current.GetCurrentTherapistId()).ToArray();
            slots.Only = current.GetCurrentTherapistId();
        }
        var proposals = new AssistantProposals();
        return (new ProposeAppointmentTool(new FakePatients(patient), new FakeTherapists(staff), slots, current, proposals),
            proposals, slots);
    }

    [Fact]
    public async Task Book_ahmad_on_thursday_at_10_is_one_card_for_that_slot_and_books_nothing()
    {
        var slots = new FakeSlots().Open(Mayra, At(Thursday, 10), At(Thursday, 11));
        var (tool, proposals, _) = Tool(AsTherapist(Mayra), Patient(Mayra), slots);

        using var json = JsonDocument.Parse(await tool.ExecuteAsync(
            Input(new { patientId = Ahmad, day = Iso(Thursday), hour = 10 }), default));

        Assert.False(json.RootElement.GetProperty("saved").GetBoolean());
        var card = Assert.IsType<AppointmentProposal>(Assert.Single(proposals.Items));
        Assert.Equal(Ahmad, card.PatientId);
        Assert.Equal("Ahmad Saleh", card.PatientName);
        Assert.Equal(Mayra, card.TherapistId);
        Assert.Equal(slots.IdOf(Mayra, At(Thursday, 10)), card.SlotId);
        Assert.Equal(At(Thursday, 10), card.ScheduledAt);
        Assert.Equal(DateTimeKind.Utc, card.ScheduledAt.Kind);
        Assert.Equal(AppointmentProposal.DefaultTitle, card.Title);
    }

    [Fact]
    public async Task The_visit_type_goes_on_the_card()
    {
        var (tool, proposals, _) = Tool(AsTherapist(Mayra), Patient(Mayra), new FakeSlots().Open(Mayra, At(Thursday, 10)));

        await tool.ExecuteAsync(Input(new { patientId = Ahmad, day = Iso(Thursday), hour = 10, title = "  Follow-up " }), default);

        Assert.Equal("Follow-up", Assert.IsType<AppointmentProposal>(Assert.Single(proposals.Items)).Title);
    }

    [Fact]
    public async Task An_hour_that_is_not_open_lists_that_days_open_hours()
    {
        var (tool, proposals, _) = Tool(AsTherapist(Mayra), Patient(Mayra),
            new FakeSlots().Open(Mayra, At(Thursday, 11), At(Thursday, 14)));

        var result = await tool.ExecuteAsync(Input(new { patientId = Ahmad, day = Iso(Thursday), hour = 10 }), default);

        Assert.StartsWith("Error: 10:00 on", result);
        Assert.Contains("Open that day: 11:00, 14:00.", result);
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task A_day_with_no_open_hours_offers_the_next_ones()
    {
        var friday = Thursday.AddDays(1);
        var (tool, proposals, _) = Tool(AsTherapist(Mayra), Patient(Mayra), new FakeSlots().Open(Mayra, At(friday, 9)));

        var result = await tool.ExecuteAsync(Input(new { patientId = Ahmad, day = Iso(Thursday), hour = 10 }), default);

        Assert.StartsWith("Error: Mayra Handal has no open hours on", result);
        Assert.Contains($"Fri {Iso(friday)} 09:00", result);
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task Nothing_open_at_all_says_hours_must_be_opened_first()
    {
        var (tool, _, _) = Tool(AsTherapist(Mayra), Patient(Mayra), new FakeSlots());

        var result = await tool.ExecuteAsync(Input(new { patientId = Ahmad, day = Iso(Thursday), hour = 10 }), default);

        Assert.Contains("no open hours in the next 14 days", result);
    }

    [Fact]
    public async Task A_patient_out_of_scope_or_inactive_is_refused()
    {
        var slots = new FakeSlots().Open(Mayra, At(Thursday, 10));
        var (hidden, hiddenProposals, _) = Tool(AsTherapist(Mayra), null, slots);
        var (inactive, inactiveProposals, _) = Tool(AsTherapist(Mayra), Patient(Mayra, active: false), slots);
        var input = Input(new { patientId = Ahmad, day = Iso(Thursday), hour = 10 });

        Assert.StartsWith("Error: no patient with that id.", await hidden.ExecuteAsync(input, default));
        Assert.StartsWith("Error: Ahmad Saleh is inactive", await inactive.ExecuteAsync(input, default));
        Assert.Empty(hiddenProposals.Items);
        Assert.Empty(inactiveProposals.Items);
    }

    [Fact]
    public async Task A_therapist_cannot_book_into_another_therapists_schedule()
    {
        var (tool, proposals, _) = Tool(AsTherapist(Mayra), Patient(Mayra), new FakeSlots().Open(Basel, At(Thursday, 10)));

        var result = await tool.ExecuteAsync(
            Input(new { patientId = Ahmad, day = Iso(Thursday), hour = 10, therapist = "Basel" }), default);

        Assert.StartsWith("Error: a therapist can book only into their own schedule.", result);
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task The_owner_books_with_the_patients_therapist_unless_naming_another()
    {
        var slots = new FakeSlots().Open(Mayra, At(Thursday, 10)).Open(Basel, At(Thursday, 10));

        var (byDefault, defaultProposals, _) = Tool(AsOwner(), Patient(Mayra), slots);
        using (var json = JsonDocument.Parse(await byDefault.ExecuteAsync(
                   Input(new { patientId = Ahmad, day = Iso(Thursday), hour = 10 }), default)))
            Assert.False(json.RootElement.GetProperty("notThePatientsTherapist").GetBoolean());
        Assert.Equal(Mayra, Assert.IsType<AppointmentProposal>(Assert.Single(defaultProposals.Items)).TherapistId);

        var (named, namedProposals, _) = Tool(AsOwner(), Patient(Mayra), slots);
        using (var json = JsonDocument.Parse(await named.ExecuteAsync(
                   Input(new { patientId = Ahmad, day = Iso(Thursday), hour = 10, therapist = "Basel Nasser" }), default)))
            Assert.True(json.RootElement.GetProperty("notThePatientsTherapist").GetBoolean());
        var card = Assert.IsType<AppointmentProposal>(Assert.Single(namedProposals.Items));
        Assert.Equal(Basel, card.TherapistId);
        Assert.Equal(slots.IdOf(Basel, At(Thursday, 10)), card.SlotId);
    }

    [Fact]
    public async Task The_owner_must_name_a_therapist_for_a_patient_without_one()
    {
        var (tool, proposals, _) = Tool(AsOwner(), Patient(therapist: null), new FakeSlots().Open(Mayra, At(Thursday, 10)));

        var result = await tool.ExecuteAsync(Input(new { patientId = Ahmad, day = Iso(Thursday), hour = 10 }), default);

        Assert.StartsWith("Error: Ahmad Saleh has no therapist.", result);
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task A_therapist_on_leave_and_a_past_hour_are_refused()
    {
        var slots = new FakeSlots().Open(Mayra, At(Thursday, 10));
        var (leave, _, _) = Tool(AsOwner(), Patient(Mayra), slots, Therapist(Mayra, "Mayra", "Handal", active: false));
        Assert.StartsWith("Error: Mayra Handal is on leave",
            await leave.ExecuteAsync(Input(new { patientId = Ahmad, day = Iso(Thursday), hour = 10 }), default));

        var (past, _, _) = Tool(AsTherapist(Mayra), Patient(Mayra), slots);
        var yesterday = DateOnly.FromDateTime(ClinicTime.Today).AddDays(-1);
        Assert.EndsWith("has already passed.",
            await past.ExecuteAsync(Input(new { patientId = Ahmad, day = Iso(yesterday), hour = 10 }), default));
    }

    [Theory]
    [InlineData("""{"day":"2030-01-03","hour":10}""", "Error: 'patientId'")]
    [InlineData("""{"patientId":"PID","day":"Thursday","hour":10}""", "Error: 'day'")]
    [InlineData("""{"patientId":"PID","day":"2030-01-03","hour":24}""", "Error: 'hour'")]
    [InlineData("""{"patientId":"PID","day":"2030-01-03","hour":"10"}""", "Error: 'hour'")]
    public async Task Bad_input_is_refused(string json, string expected)
    {
        var (tool, proposals, _) = Tool(AsTherapist(Mayra), Patient(Mayra), new FakeSlots());

        using var input = JsonDocument.Parse(json.Replace("PID", Ahmad.ToString()));
        Assert.StartsWith(expected, await tool.ExecuteAsync(input.RootElement, default));
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public void The_card_travels_as_kind_appointment_and_is_named_in_the_history()
    {
        var card = new AppointmentProposal(Ahmad, "Ahmad Saleh", Mayra, "Mayra Handal", Guid.NewGuid(), At(Thursday, 10), "Follow-up");

        var json = JsonSerializer.Serialize<AssistantProposal>(card, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"kind\":\"appointment\"", json);
        Assert.Contains("\"slotId\"", json);
        Assert.Contains($"book Ahmad Saleh with Mayra Handal on Thu {Iso(Thursday)} 10:00 (Follow-up)",
            AssistantHistory.ForHistory("Ready.", [card]));
    }

    // ── Fakes ───────────────────────────────────────────────────────────────

    // Open slots per therapist, as GetAvailableSlotsAsync returns them. Every write throws:
    // the tool must not write.
    private sealed class FakeSlots : IAdminSlotService
    {
        private readonly List<(Guid Therapist, Guid Id, DateTime At)> _open = [];
        public Guid? Only { get; set; }

        public FakeSlots Open(Guid therapist, params DateTime[] times)
        {
            foreach (var at in times) _open.Add((therapist, Guid.NewGuid(), at));
            return this;
        }

        public Guid IdOf(Guid therapist, DateTime at) => _open.Single(s => s.Therapist == therapist && s.At == at).Id;

        public Task<List<TherapistSlotOptionDto>?> GetAvailableSlotsAsync(Guid therapistId, DateTime? from, DateTime? to)
        {
            if (Only is { } only && only != therapistId) return Task.FromResult<List<TherapistSlotOptionDto>?>(null);
            var now = DateTime.UtcNow;
            return Task.FromResult<List<TherapistSlotOptionDto>?>(_open
                .Where(s => s.Therapist == therapistId && s.At > now && (from is null || s.At >= from) && (to is null || s.At <= to))
                .OrderBy(s => s.At)
                // Unspecified, as EF hands it back.
                .Select(s => new TherapistSlotOptionDto { SlotId = s.Id, ScheduledAt = DateTime.SpecifyKind(s.At, DateTimeKind.Unspecified) })
                .ToList());
        }

        public Task<SlotGridDto?> GetWeekGridAsync(Guid therapistId, DateTime weekStart) => throw new NotSupportedException();
        public Task<SlotWriteOutcome> CreateSlotAsync(Guid therapistId, DateTime scheduledAt) => throw new NotSupportedException();
        public Task<SlotWriteOutcome> DeleteSlotAsync(Guid therapistId, DateTime scheduledAt) => throw new NotSupportedException();
    }

    private sealed class FakeTherapists(params TherapistDto[] therapists) : IAdminTherapistService
    {
        public Task<PagedResult<TherapistDto>> GetAllAsync(int page, int pageSize) =>
            Task.FromResult(new PagedResult<TherapistDto> { Items = therapists.ToList(), TotalRecordCount = therapists.Length, CurrentPage = page, PageSize = pageSize });

        public Task<TherapistDto?> GetByIdAsync(Guid id) => throw new NotSupportedException();
        public Task<TherapistDto> CreateAsync(CreateTherapistDto createTherapistDto) => throw new NotSupportedException();
        public Task<TherapistDto?> UpdateAsync(Guid id, UpdateTherapistDto updateTherapistDto) => throw new NotSupportedException();
        public Task<DeleteTherapistResult> DeleteAsync(Guid id, Guid? moveToTherapistId = null) => throw new NotSupportedException();
    }

    // Null plays a patient the query filters hide: another clinic's, or another therapist's.
    private sealed class FakePatients(PatientDetailDto? patient) : IAdminPatientService
    {
        public Task<PatientDetailDto?> GetByIdAsync(Guid id) =>
            Task.FromResult(patient is not null && patient.PatientId == id ? patient : null);

        public Task<PagedResult<PatientDto>> GetAllAsync(int page, int pageSize, Guid? therapistId, string? search = null) => throw new NotSupportedException();
        public Task<PatientNameSearchResult> SearchByNameAsync(string query, int max, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PatientDto> CreateAsync(CreatePatientDto createPatientDto) => throw new NotSupportedException();
        public Task<PatientDto?> UpdateAsync(Guid id, UpdatePatientDto updatePatientDto) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id) => throw new NotSupportedException();
        public Task<bool> SetActiveAsync(Guid id, bool isActive) => throw new NotSupportedException();
    }
}
