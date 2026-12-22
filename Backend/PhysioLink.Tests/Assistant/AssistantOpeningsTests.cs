using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Slots;
using PhysioLink.Application.DTOs.Therapists;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Assistant.Tools;

namespace PhysioLink.Tests.Assistant;

// Task 7b: Sina prepares opening and closing hours and never changes a schedule.
// propose_openings and propose_close_openings against fake services. Scoping by the real
// services is in AssistantScopingTests.
public class AssistantOpeningsTests
{
    private static readonly Guid Mayra = Guid.NewGuid();
    private static readonly Guid Basel = Guid.NewGuid();
    private static readonly Guid Maya = Guid.NewGuid();

    private static readonly TherapistDto MayraHandal = Therapist(Mayra, "Mayra", "Handal");
    private static readonly TherapistDto BaselNasser = Therapist(Basel, "Basel", "Nasser");
    private static readonly TherapistDto MayaHaddad = Therapist(Maya, "Maya", "Haddad");

    private static TherapistDto Therapist(Guid id, string first, string last) => new()
    {
        TherapistId = id, FirstName = first, LastName = last, Email = "t@example.test",
        PhoneNumber = "+970599000000", Speciality = "Sports", IsActive = true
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

    // A therapist's list is their own row (the real service scopes it); the owner's is everyone.
    private static (OpeningsTool Open, OpeningsTool Close, AssistantProposals Proposals, FakeSlots Slots) Tools(
        ICurrentClinicService current, FakeSlots? slots = null)
    {
        slots ??= new FakeSlots();
        var therapists = current.GetCurrentRole() == ProfileRoles.Owner
            ? new FakeTherapists(MayraHandal, BaselNasser, MayaHaddad)
            : new FakeTherapists(new[] { MayraHandal, BaselNasser, MayaHaddad }.Where(t => t.TherapistId == current.GetCurrentTherapistId()).ToArray());
        if (current.GetCurrentRole() != ProfileRoles.Owner) slots.Only = current.GetCurrentTherapistId();
        var proposals = new AssistantProposals();
        return (new ProposeOpeningsTool(slots, therapists, current, proposals),
                new ProposeCloseOpeningsTool(slots, therapists, current, proposals),
                proposals, slots);
    }

    // ── Opening ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task An_opening_on_thursday_at_12_is_one_card_for_that_hour_and_changes_nothing()
    {
        var (open, _, proposals, slots) = Tools(AsTherapist(Mayra));

        using var json = JsonDocument.Parse(await open.ExecuteAsync(Input(new { day = Iso(Thursday), hours = new[] { 12 } }), default));

        Assert.False(json.RootElement.GetProperty("saved").GetBoolean());
        var card = Assert.IsType<OpeningsProposal>(Assert.Single(proposals.Items));
        Assert.Equal(Mayra, card.TherapistId);
        Assert.Equal("Mayra Handal", card.TherapistName);
        Assert.Equal("open", card.Action);
        Assert.Equal(Iso(Thursday), card.Day);
        var hour = Assert.Single(card.Hours);
        Assert.Equal(12, hour.Hour);
        Assert.Equal(At(Thursday, 12), hour.ScheduledAt);
        Assert.Equal(DateTimeKind.Utc, hour.ScheduledAt.Kind);
        // The week the schedule page would show: from that Monday.
        Assert.Equal(Thursday.AddDays(-3).ToDateTime(TimeOnly.MinValue), Assert.Single(slots.WeeksAsked));
        Assert.Equal(0, slots.Writes);
    }

    [Fact]
    public async Task Nine_to_one_is_one_card_with_four_hours_leaving_out_one_already_open()
    {
        var slots = new FakeSlots();
        slots.States[At(Thursday, 10)] = "Available";
        var (open, _, proposals, _) = Tools(AsTherapist(Mayra), slots);

        using var json = JsonDocument.Parse(await open.ExecuteAsync(
            Input(new { day = Iso(Thursday), hours = new[] { 12, 9, 10, 11, 9 } }), default));

        var card = Assert.IsType<OpeningsProposal>(Assert.Single(proposals.Items));
        Assert.Equal([9, 11, 12], card.Hours.Select(h => h.Hour));
        Assert.Equal(["10:00"], json.RootElement.GetProperty("alreadyOpen").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Hours_outside_the_clinics_hours_are_refused_with_those_hours()
    {
        var (open, _, proposals, _) = Tools(AsTherapist(Mayra), new FakeSlots { OpenHour = 9, CloseHour = 17 });

        var result = await open.ExecuteAsync(Input(new { day = Iso(Thursday), hours = new[] { 16, 17, 8 } }), default);

        Assert.StartsWith("Error: 08:00, 17:00 are outside the clinic's hours, 09:00 to 17:00.", result);
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task A_day_or_hour_in_the_past_is_refused()
    {
        var (open, _, proposals, _) = Tools(AsTherapist(Mayra), new FakeSlots { OpenHour = 0, CloseHour = 24 });
        var today = DateOnly.FromDateTime(ClinicTime.Today);

        Assert.StartsWith("Error: " + Iso(today.AddDays(-1)) + " is in the past.",
            await open.ExecuteAsync(Input(new { day = Iso(today.AddDays(-1)), hours = new[] { 12 } }), default));
        Assert.StartsWith("Error: 00:00 today has already passed.",
            await open.ExecuteAsync(Input(new { day = Iso(today), hours = new[] { 0 } }), default));
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task Hours_all_open_already_get_no_card()
    {
        var slots = new FakeSlots();
        slots.States[At(Thursday, 12)] = "Booked";
        var (open, _, proposals, _) = Tools(AsTherapist(Mayra), slots);

        var result = await open.ExecuteAsync(Input(new { day = Iso(Thursday), hours = new[] { 12 } }), default);

        Assert.StartsWith("Error: 12:00 is already open", result);
        Assert.Empty(proposals.Items);
    }

    // ── Closing ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Closing_takes_only_free_open_hours_and_says_which_stay()
    {
        var slots = new FakeSlots();
        slots.States[At(Thursday, 9)] = "Available";
        slots.States[At(Thursday, 10)] = "Booked";
        slots.States[At(Thursday, 11)] = "Requested";
        var (_, close, proposals, _) = Tools(AsTherapist(Mayra), slots);

        using var json = JsonDocument.Parse(await close.ExecuteAsync(
            Input(new { day = Iso(Thursday), hours = new[] { 9, 10, 11, 12 } }), default));

        var card = Assert.IsType<OpeningsProposal>(Assert.Single(proposals.Items));
        Assert.Equal("close", card.Action);
        Assert.Equal([9], card.Hours.Select(h => h.Hour));
        Assert.Equal(["10:00", "11:00"], json.RootElement.GetProperty("hasRequestOrBooking").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["12:00"], json.RootElement.GetProperty("notOpen").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Closing_a_booked_slot_is_refused()
    {
        var slots = new FakeSlots();
        slots.States[At(Thursday, 10)] = "Booked";
        var (_, close, proposals, _) = Tools(AsTherapist(Mayra), slots);

        var result = await close.ExecuteAsync(Input(new { day = Iso(Thursday), hours = new[] { 10 } }), default);

        Assert.StartsWith("Error: 10:00 on " + Iso(Thursday) + " has a patient's request or booking", result);
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task Closing_hours_that_are_not_open_is_refused()
    {
        var (_, close, proposals, _) = Tools(AsTherapist(Mayra));

        Assert.StartsWith("Error: 12:00 is not open",
            await close.ExecuteAsync(Input(new { day = Iso(Thursday), hours = new[] { 12 } }), default));
        Assert.Empty(proposals.Items);
    }

    // ── Whose schedule ──────────────────────────────────────────────────────

    [Fact]
    public async Task A_therapist_cannot_name_another_therapist_but_may_name_themselves()
    {
        var (open, _, proposals, slots) = Tools(AsTherapist(Mayra));

        var refused = await open.ExecuteAsync(Input(new { day = Iso(Thursday), hours = new[] { 12 }, therapist = "Basel" }), default);
        Assert.StartsWith("Error: a therapist can open and close only their own hours.", refused);
        Assert.Empty(slots.WeeksAsked);

        await open.ExecuteAsync(Input(new { day = Iso(Thursday), hours = new[] { 12 }, therapist = "Mayra" }), default);
        Assert.Equal(Mayra, Assert.IsType<OpeningsProposal>(Assert.Single(proposals.Items)).TherapistId);
    }

    [Fact]
    public async Task The_owner_opens_hours_for_a_named_therapist()
    {
        var (open, _, proposals, _) = Tools(AsOwner());

        await open.ExecuteAsync(Input(new { day = Iso(Thursday), hours = new[] { 12 }, therapist = "basel nasser" }), default);

        var card = Assert.IsType<OpeningsProposal>(Assert.Single(proposals.Items));
        Assert.Equal(Basel, card.TherapistId);
        Assert.Equal("Basel Nasser", card.TherapistName);
    }

    [Theory]
    [InlineData(null, "Error: name the therapist")]
    [InlineData("Ahmad", "Error: no therapist with that name. The clinic's therapists: Mayra Handal, Basel Nasser, Maya Haddad.")]
    [InlineData("Ma", "Error: more than one therapist matches")]
    public async Task The_owner_must_name_exactly_one_therapist(string? therapist, string expected)
    {
        var (open, _, proposals, _) = Tools(AsOwner());

        var result = await open.ExecuteAsync(Input(new { day = Iso(Thursday), hours = new[] { 12 }, therapist }), default);

        Assert.StartsWith(expected, result);
        Assert.Empty(proposals.Items);
    }

    // ── Input ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("""{"hours":[12]}""", "Error: 'day'")]
    [InlineData("""{"day":"Thursday","hours":[12]}""", "Error: 'day'")]
    [InlineData("""{"day":"2030-01-03"}""", "Error: 'hours'")]
    [InlineData("""{"day":"2030-01-03","hours":[]}""", "Error: 'hours'")]
    [InlineData("""{"day":"2030-01-03","hours":12}""", "Error: 'hours'")]
    [InlineData("""{"day":"2030-01-03","hours":[12.5]}""", "Error: each hour")]
    [InlineData("""{"day":"2030-01-03","hours":[24]}""", "Error: each hour")]
    [InlineData("""{"day":"2030-01-03","hours":["12"]}""", "Error: each hour")]
    public async Task Bad_input_is_an_error_for_the_model(string input, string expected)
    {
        var (open, _, proposals, _) = Tools(AsTherapist(Mayra));

        using var doc = JsonDocument.Parse(input);
        Assert.StartsWith(expected, await open.ExecuteAsync(doc.RootElement, default));
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task The_same_day_asked_twice_is_one_card_with_the_latest_hours()
    {
        var (open, _, proposals, _) = Tools(AsTherapist(Mayra));

        await open.ExecuteAsync(Input(new { day = Iso(Thursday), hours = new[] { 12 } }), default);
        await open.ExecuteAsync(Input(new { day = Iso(Thursday), hours = new[] { 12, 13 } }), default);

        Assert.Equal([12, 13], Assert.IsType<OpeningsProposal>(Assert.Single(proposals.Items)).Hours.Select(h => h.Hour));
    }

    // ── Back with the reply ─────────────────────────────────────────────────

    [Fact]
    public async Task The_card_reaches_the_panel_as_json_and_both_tools_are_offered_to_a_therapist()
    {
        var (open, close, proposals, _) = Tools(AsTherapist(Mayra));
        var llm = new FakeLlmClient(
            new ChatTurn(ChatRole.Assistant, ToolCalls:
                [new ToolCall("call-1", "propose_openings", Input(new { day = Iso(Thursday), hours = new[] { 12 } }))]),
            new ChatTurn(ChatRole.Assistant, Text: "The card is ready."));
        var loop = new AssistantService(llm, [open, close], AsTherapist(Mayra), proposals, NullLogger<AssistantService>.Instance);

        var reply = await loop.AskAsync("Sina, add an opening on Thursday at 12 pm", "system", default);

        Assert.Contains("propose_openings", llm.ToolsOffered[0]);
        Assert.Contains("propose_close_openings", llm.ToolsOffered[0]);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(reply, JsonSerializerOptions.Web));
        var card = Assert.Single(json.RootElement.GetProperty("proposals").EnumerateArray().ToList());
        Assert.Equal("openings", card.GetProperty("kind").GetString());
        Assert.Equal("open", card.GetProperty("action").GetString());
        Assert.Equal(12, card.GetProperty("hours")[0].GetProperty("hour").GetInt32());
        Assert.EndsWith("Z", card.GetProperty("hours")[0].GetProperty("scheduledAt").GetString());
    }

    // ── Fakes ───────────────────────────────────────────────────────────────

    // A therapist's week as the schedule page sees it. Only (when set) plays the real
    // service's check that a therapist asks only about their own schedule.
    private sealed class FakeSlots : IAdminSlotService
    {
        public int OpenHour { get; init; } = 8;
        public int CloseHour { get; init; } = 18;
        public Guid? Only { get; set; }
        public Dictionary<DateTime, string> States { get; } = [];
        public List<DateTime> WeeksAsked { get; } = [];
        public int Writes { get; private set; }

        public Task<SlotGridDto?> GetWeekGridAsync(Guid therapistId, DateTime weekStart)
        {
            WeeksAsked.Add(weekStart);
            if (Only is { } only && only != therapistId) return Task.FromResult<SlotGridDto?>(null);
            var cells = new List<SlotCellDto>();
            for (var day = 0; day < 7; day++)
                for (var hour = OpenHour; hour < CloseHour; hour++)
                {
                    var at = ClinicTime.ToUtc(weekStart.AddDays(day).AddHours(hour));
                    cells.Add(new SlotCellDto { ScheduledAt = at, DayIndex = day, Hour = hour, State = States.GetValueOrDefault(at, "Empty") });
                }
            return Task.FromResult<SlotGridDto?>(new SlotGridDto
            {
                TherapistId = therapistId, WeekStart = weekStart, OpenHour = OpenHour, CloseHour = CloseHour, Cells = cells
            });
        }

        public Task<SlotWriteOutcome> CreateSlotAsync(Guid therapistId, DateTime scheduledAt)
        {
            Writes++;
            return Task.FromResult(SlotWriteOutcome.Ok);
        }

        public Task<SlotWriteOutcome> DeleteSlotAsync(Guid therapistId, DateTime scheduledAt)
        {
            Writes++;
            return Task.FromResult(SlotWriteOutcome.Ok);
        }

        public Task<List<TherapistSlotOptionDto>?> GetAvailableSlotsAsync(Guid therapistId, DateTime? from, DateTime? to) => throw new NotSupportedException();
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
}
