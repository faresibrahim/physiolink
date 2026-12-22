using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Appointments;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Assistant.Tools;

namespace PhysioLink.Tests.Assistant;

// Task 7a: appointment requests as cards. list_appointment_requests shows its page as a
// queue of cards, propose_request_decision prepares one Accept or Reject, and neither
// decides anything. Scoping by the real query filters is in AssistantScopingTests.
public class AssistantRequestTests
{
    private static readonly Guid Mayra = Guid.NewGuid();
    private static readonly Guid Basel = Guid.NewGuid();

    private static JsonElement Input(object value) => JsonSerializer.SerializeToElement(value);

    // Five a day from tomorrow, 10:00 to 14:00 clinic time; odd ones are Mayra's.
    private static List<AppointmentRequestQueueDto> Many(int count) =>
        Enumerable.Range(1, count).Select(i => new AppointmentRequestQueueDto
        {
            AppointmentId = Guid.NewGuid(),
            PatientId = Guid.NewGuid(),
            PatientName = $"Patient {i:00}",
            TherapistId = i % 2 == 1 ? Mayra : Basel,
            TherapistName = i % 2 == 1 ? "Mayra Handal" : "Basel Nasser",
            ScheduledAt = ClinicTime.ToUtc(ClinicTime.Today.AddDays(1 + (i - 1) / 5).AddHours(10 + (i - 1) % 5)),
            Type = "Session",
            Notes = "Please call me first",
            RequestedAt = DateTime.UtcNow
        }).ToList();

    private static string Tomorrow => ClinicTime.Today.AddDays(1).ToString("yyyy-MM-dd");

    // ── The queue as cards ──────────────────────────────────────────────────

    [Fact]
    public async Task Twenty_requests_give_the_total_and_five_cards_with_fifteen_left()
    {
        var requests = Many(20);
        var proposals = new AssistantProposals();
        var tool = new ListAppointmentRequestsTool(new FakeRequests(requests), proposals);

        using var json = JsonDocument.Parse(await tool.ExecuteAsync(Input(new { }), default));

        Assert.True(json.RootElement.GetProperty("shownAsCards").GetBoolean());
        var queue = Assert.IsType<RequestQueueProposal>(Assert.Single(proposals.Items));
        Assert.Equal(20, queue.Total);
        Assert.Equal(15, queue.Remaining);
        Assert.Equal(requests.Take(5).Select(r => r.AppointmentId), queue.Requests.Select(c => c.AppointmentId));
        Assert.Null(queue.Day);
        Assert.Null(queue.TherapistIds);
        Assert.Equal(DateTimeKind.Utc, queue.Requests[0].ScheduledAt.Kind);
    }

    [Fact]
    public async Task A_narrowed_queue_carries_its_filter_for_show_more()
    {
        var proposals = new AssistantProposals();
        var tool = new ListAppointmentRequestsTool(new FakeRequests(Many(20)), proposals);

        await tool.ExecuteAsync(Input(new { day = Tomorrow, therapist = "Mayra" }), default);

        var queue = Assert.IsType<RequestQueueProposal>(Assert.Single(proposals.Items));
        // Tomorrow has requests 1-5; Mayra's are 1, 3 and 5.
        Assert.Equal(3, queue.Total);
        Assert.Equal(0, queue.Remaining);
        Assert.Equal(Tomorrow, queue.Day);
        Assert.Equal([Mayra], queue.TherapistIds);
        Assert.All(queue.Requests, c => Assert.Equal("Mayra Handal", c.TherapistName));
    }

    [Fact]
    public async Task Listing_again_replaces_the_queue_instead_of_adding_a_second()
    {
        var proposals = new AssistantProposals();
        var tool = new ListAppointmentRequestsTool(new FakeRequests(Many(20)), proposals);

        await tool.ExecuteAsync(Input(new { }), default);
        await tool.ExecuteAsync(Input(new { therapist = "Basel" }), default);

        var queue = Assert.IsType<RequestQueueProposal>(Assert.Single(proposals.Items));
        Assert.Equal([Basel], queue.TherapistIds);
    }

    [Fact]
    public async Task No_requests_means_no_cards()
    {
        var proposals = new AssistantProposals();
        var tool = new ListAppointmentRequestsTool(new FakeRequests([]), proposals);

        using var json = JsonDocument.Parse(await tool.ExecuteAsync(Input(new { }), default));

        Assert.False(json.RootElement.GetProperty("shownAsCards").GetBoolean());
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task With_five_cards_already_the_list_still_answers_but_adds_none()
    {
        var proposals = new AssistantProposals();
        var requests = Many(10);
        foreach (var r in requests.Take(AssistantProposals.Max))
            proposals.Add(new RequestDecisionProposal(ListAppointmentRequestsTool.Card(r), RequestDecisionProposal.Accept));
        var tool = new ListAppointmentRequestsTool(new FakeRequests(requests), proposals);

        using var json = JsonDocument.Parse(await tool.ExecuteAsync(Input(new { }), default));

        Assert.Equal(10, json.RootElement.GetProperty("total").GetInt32());
        Assert.False(json.RootElement.GetProperty("shownAsCards").GetBoolean());
        Assert.All(proposals.Items, p => Assert.IsType<RequestDecisionProposal>(p));
    }

    [Fact]
    public async Task Cards_never_carry_the_patients_note()
    {
        var proposals = new AssistantProposals();
        var tool = new ListAppointmentRequestsTool(new FakeRequests(Many(3)), proposals);

        await tool.ExecuteAsync(Input(new { }), default);

        var json = JsonSerializer.Serialize(proposals.Items, JsonSerializerOptions.Web);
        Assert.DoesNotContain("Please call me first", json);
        Assert.DoesNotContain("notes", json, StringComparison.OrdinalIgnoreCase);
    }

    // ── propose_request_decision ────────────────────────────────────────────

    [Theory]
    [InlineData("accept")]
    [InlineData("decline")]
    public async Task A_named_request_gets_a_card_with_that_action_and_nothing_is_decided(string decision)
    {
        var requests = Many(3);
        var service = new FakeRequests(requests);
        var proposals = new AssistantProposals();
        var tool = new ProposeRequestDecisionTool(service, proposals);

        using var json = JsonDocument.Parse(await tool.ExecuteAsync(
            Input(new { appointmentId = requests[1].AppointmentId, decision }), default));

        Assert.False(json.RootElement.GetProperty("saved").GetBoolean());
        Assert.Equal("Patient 02", json.RootElement.GetProperty("patient").GetString());
        var card = Assert.IsType<RequestDecisionProposal>(Assert.Single(proposals.Items));
        Assert.Equal(decision, card.Decision);
        Assert.Equal(requests[1].AppointmentId, card.Request.AppointmentId);
        Assert.Equal("Basel Nasser", card.Request.TherapistName);
        Assert.Equal(0, service.Decisions);
    }

    [Fact]
    public async Task A_request_not_in_the_queue_is_refused_and_gets_no_card()
    {
        // Out of scope, another clinic's, already decided or expired: the scoped queue
        // simply does not have it.
        var proposals = new AssistantProposals();
        var tool = new ProposeRequestDecisionTool(new FakeRequests(Many(3)), proposals);

        var result = await tool.ExecuteAsync(Input(new { appointmentId = Guid.NewGuid(), decision = "accept" }), default);

        Assert.StartsWith("Error: no pending request with that id.", result);
        Assert.Empty(proposals.Items);
    }

    [Theory]
    [InlineData("{}", "Error: 'appointmentId'")]
    [InlineData("""{"appointmentId":"not-an-id","decision":"accept"}""", "Error: 'appointmentId'")]
    [InlineData("""{"appointmentId":7,"decision":"accept"}""", "Error: 'appointmentId'")]
    [InlineData("""{"appointmentId":"8c4b4ad5-8ea8-4c43-9f4e-8a8a3f2b1d11"}""", "Error: 'decision'")]
    [InlineData("""{"appointmentId":"8c4b4ad5-8ea8-4c43-9f4e-8a8a3f2b1d11","decision":"Accept"}""", "Error: 'decision'")]
    [InlineData("""{"appointmentId":"8c4b4ad5-8ea8-4c43-9f4e-8a8a3f2b1d11","decision":"cancel"}""", "Error: 'decision'")]
    public async Task Bad_input_is_an_error_for_the_model(string input, string expected)
    {
        var proposals = new AssistantProposals();
        var tool = new ProposeRequestDecisionTool(new FakeRequests(Many(3)), proposals);

        using var doc = JsonDocument.Parse(input);
        Assert.StartsWith(expected, await tool.ExecuteAsync(doc.RootElement, default));
        Assert.Empty(proposals.Items);
    }

    [Fact]
    public async Task Changing_the_decision_on_one_request_is_one_card()
    {
        var requests = Many(3);
        var proposals = new AssistantProposals();
        var tool = new ProposeRequestDecisionTool(new FakeRequests(requests), proposals);

        await tool.ExecuteAsync(Input(new { appointmentId = requests[0].AppointmentId, decision = "accept" }), default);
        await tool.ExecuteAsync(Input(new { appointmentId = requests[0].AppointmentId, decision = "decline" }), default);

        Assert.Equal("decline", Assert.IsType<RequestDecisionProposal>(Assert.Single(proposals.Items)).Decision);
    }

    [Fact]
    public async Task One_answer_holds_at_most_five_cards()
    {
        var requests = Many(7);
        var proposals = new AssistantProposals();
        var tool = new ProposeRequestDecisionTool(new FakeRequests(requests), proposals);

        foreach (var r in requests.Take(5))
            await tool.ExecuteAsync(Input(new { appointmentId = r.AppointmentId, decision = "accept" }), default);
        var sixth = await tool.ExecuteAsync(Input(new { appointmentId = requests[5].AppointmentId, decision = "accept" }), default);

        Assert.StartsWith("Error: at most 5 cards per answer.", sixth);
        Assert.Equal(5, proposals.Items.Count);
    }

    // ── Back with the reply ─────────────────────────────────────────────────

    private static AssistantService Loop(FakeLlmClient llm, AssistantProposals proposals, FakeRequests requests)
    {
        IAssistantTool[] tools =
        [
            new ListAppointmentRequestsTool(requests, proposals),
            new ProposeRequestDecisionTool(requests, proposals)
        ];
        return new AssistantService(llm, tools, new FakeClinicService(Guid.NewGuid(), role: ProfileRoles.Therapist),
            proposals, NullLogger<AssistantService>.Instance);
    }

    private static ChatTurn Asks(string tool, object input) =>
        new(ChatRole.Assistant, ToolCalls: [new ToolCall("call-" + Guid.NewGuid().ToString("N")[..6], tool, Input(input))]);

    [Fact]
    public async Task The_reply_carries_the_queue_and_the_named_request_as_json()
    {
        var requests = Many(20);
        var service = new FakeRequests(requests);
        var proposals = new AssistantProposals();
        var llm = new FakeLlmClient(
            Asks("list_appointment_requests", new { }),
            Asks("propose_request_decision", new { appointmentId = requests[0].AppointmentId, decision = "accept" }),
            new ChatTurn(ChatRole.Assistant, Text: "20 requests. The card for Patient 01 is ready."));

        var reply = await Loop(llm, proposals, service).AskAsync("show requests and accept the first", "system", default);

        Assert.Contains("propose_request_decision", llm.ToolsOffered[0]);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(reply, JsonSerializerOptions.Web));
        var cards = json.RootElement.GetProperty("proposals").EnumerateArray().ToList();
        Assert.Equal(2, cards.Count);
        Assert.Equal("requestQueue", cards[0].GetProperty("kind").GetString());
        Assert.Equal(15, cards[0].GetProperty("remaining").GetInt32());
        Assert.Equal(5, cards[0].GetProperty("requests").GetArrayLength());
        Assert.Equal("Patient 01", cards[0].GetProperty("requests")[0].GetProperty("patientName").GetString());
        Assert.Equal("requestDecision", cards[1].GetProperty("kind").GetString());
        Assert.Equal("accept", cards[1].GetProperty("decision").GetString());
        Assert.Equal(requests[0].AppointmentId, cards[1].GetProperty("request").GetProperty("appointmentId").GetGuid());
        Assert.EndsWith("Z", cards[1].GetProperty("request").GetProperty("scheduledAt").GetString());
        Assert.Equal(0, service.Decisions);
    }

    // ── Fakes ───────────────────────────────────────────────────────────────

    // The scoped queue. Accepting or rejecting is never the tools' job: it counts if they try.
    private sealed class FakeRequests(List<AppointmentRequestQueueDto> requests) : IAdminAppointmentService
    {
        public int Decisions { get; private set; }

        public Task<List<AppointmentRequestQueueDto>> GetRequestsAsync(Guid? therapistId, CancellationToken ct = default) =>
            Task.FromResult(requests.OrderBy(r => r.ScheduledAt).ToList());

        public Task<AppointmentActionOutcome> AcceptAsync(Guid appointmentId, CancellationToken ct = default)
        {
            Decisions++;
            return Task.FromResult(AppointmentActionOutcome.Ok);
        }

        public Task<AppointmentActionOutcome> RejectAsync(Guid appointmentId, CancellationToken ct = default)
        {
            Decisions++;
            return Task.FromResult(AppointmentActionOutcome.Ok);
        }

        public Task<PagedResult<AdminAppointmentDto>> GetAllAsync(int page, int pageSize, DateTime? from = null, DateTime? to = null, string? status = null, string? therapistName = null) => throw new NotSupportedException();
        public Task<PagedResult<AdminAppointmentDto>> GetHistoryAsync(int page, int pageSize, string? status = null, string? therapistName = null) => throw new NotSupportedException();
        public Task<AdminAppointmentDto?> GetByIdAsync(Guid id) => throw new NotSupportedException();
        public Task<AdminAppointmentDto?> CreateAsync(CreateAppointmentDto dto) => throw new NotSupportedException();
        public Task<AdminAppointmentDto?> UpdateAsync(Guid id, UpdateAppointmentDto dto) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id) => throw new NotSupportedException();
        public Task<AppointmentActionOutcome> CancelAsync(Guid appointmentId, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
