using System.Net;
using System.Text.Json;

namespace PhysioLink.AdminPanel.Tests;

// The appointments page: a calendar whose appointments come from Appointments/Calendar.
public class AppointmentsCalendarTests
{
    private const string List = "GET /api/v1/admin/appointments";
    private const string December = "/Appointments/Calendar?from=2026-11-30&to=2027-01-04";

    private static object Appointment(string time, string status = "Confirmed", string patient = "Sam Rivera") => new
    {
        appointmentId = Guid.NewGuid(), title = "Follow-up", appointmentTime = time, status, notes = "Private note",
        patientId = Guid.NewGuid(), patientName = patient, therapistId = FakeApi.TherapistId, therapistName = "Tala Therapist"
    };

    private static object Page(int totalPages, params object[] items) =>
        new { items, totalRecordCount = items.Length, page = 1, pageSize = 500, totalPages };

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    [Fact]
    public async Task Appointments_come_in_clinic_time()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        // 22:30 UTC is already the next day in Hebron (UTC+2 in winter).
        panel.Api.Bodies[List] = Page(1, Appointment("2026-12-23T22:30:00Z"));

        var item = Assert.Single((await JsonAsync(await panel.FetchAsync(December))).EnumerateArray());

        Assert.Equal("2026-12-24", item.GetProperty("date").GetString());
        Assert.Equal("00:30", item.GetProperty("time").GetString());
        Assert.Equal("Sam Rivera", item.GetProperty("patient").GetString());
        Assert.Equal(FakeApi.TherapistId, item.GetProperty("therapistId").GetGuid());
    }

    [Fact]
    public async Task The_calendar_asks_for_the_whole_range_past_days_included()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        await panel.FetchAsync(December);

        var query = Assert.Single(panel.Api.Calls("admin/appointments")).Query;
        Assert.Contains("from=2026-11-29T22:00:00", query);
        Assert.Contains("to=2027-01-03T22:00:00", query);
    }

    [Fact]
    public async Task Every_page_of_a_busy_month_is_read()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[List] = Page(3, Appointment("2026-12-23T08:00:00Z"));

        var items = await JsonAsync(await panel.FetchAsync(December));

        Assert.Equal(3, items.GetArrayLength());
        Assert.Equal(3, panel.Api.Calls("admin/appointments").Count);
    }

    [Fact]
    public async Task Appointment_notes_are_not_sent_to_the_calendar()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[List] = Page(1, Appointment("2026-12-23T08:00:00Z"));

        Assert.DoesNotContain("Private note", await (await panel.FetchAsync(December)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_failed_load_is_an_error_not_an_empty_calendar()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Status[List] = HttpStatusCode.InternalServerError;

        Assert.Equal(HttpStatusCode.BadGateway, (await panel.FetchAsync(December)).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?from=2026-12-01&to=2026-12-01")]
    [InlineData("?from=2026-01-01&to=2027-01-01")]
    public async Task Only_a_months_worth_can_be_asked_for(string query)
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        Assert.Equal(HttpStatusCode.BadRequest, (await panel.FetchAsync("/Appointments/Calendar" + query)).StatusCode);
        Assert.Empty(panel.Api.Calls("admin/appointments"));
    }

    [Fact]
    public async Task The_owner_filters_by_therapist_in_their_colours_and_a_therapist_does_not()
    {
        var therapists = new
        {
            items = new[] { new { therapistId = FakeApi.TherapistId, firstName = "Tala", lastName = "Therapist", isActive = true, colorIndex = 12 } },
            totalRecordCount = 1, totalPages = 1
        };

        using var owner = await Panel.UnlockedAsync("Owner");
        owner.Api.Bodies["GET /api/v1/admin/therapists"] = therapists;
        var html = await owner.Browser.GetStringAsync("/Appointments");
        Assert.Contains($"data-cal-therapist=\"{FakeApi.TherapistId}\"", html);
        Assert.Contains("tc-2", html); // ten colours, then around again

        using var therapist = await Panel.UnlockedAsync("Therapist");
        therapist.Api.Bodies["GET /api/v1/admin/therapists"] = therapists;
        Assert.DoesNotContain("data-cal-therapist", await therapist.Browser.GetStringAsync("/Appointments"));
    }

    [Fact]
    public async Task Deciding_an_appointment_returns_to_the_same_place()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        var response = await panel.PostAsync("/Appointments", "/Appointments/Confirm",
            ("id", Guid.NewGuid().ToString()), ("view", "week"), ("date", "2026-12-28"));

        Assert.Equal("/Appointments?view=week&date=2026-12-28", response.Headers.Location!.OriginalString);
    }

    private static Task<HttpResponseMessage> BookAsync(Panel panel) =>
        panel.PostAsync("/Appointments", "/Appointments/Create",
            ("PatientId", Guid.NewGuid().ToString()), ("TherapistName", "Tala Therapist"), ("Title", "Follow-up"),
            ("AppointmentTime", "2026-12-28T10:00"), ("SlotId", Guid.NewGuid().ToString()));

    [Theory]
    [InlineData("en", "Failed to create a new appointment. That time was just taken. Please pick another open slot.")]
    [InlineData("ar-PS", "تعذّر إنشاء موعد جديد. تم حجز هذا الوقت للتو. يرجى اختيار وقت متاح آخر.")]
    public async Task A_refused_booking_says_why_in_the_panels_language(string culture, string expected)
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        await panel.PostAsync("/Settings/Language", "/Language/Set", ("culture", culture));
        panel.Api.Replies["POST /api/v1/admin/appointments"] =
            (HttpStatusCode.Conflict, new { message = "That time was just taken. Please pick another open slot." });

        await BookAsync(panel);

        var html = WebUtility.HtmlDecode(await panel.Browser.GetStringAsync("/Appointments"));
        Assert.Contains(expected, html);
        Assert.DoesNotContain("409", html);
    }

    [Fact]
    public async Task A_booking_the_api_breaks_on_shows_nothing_technical()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Replies["POST /api/v1/admin/appointments"] =
            (HttpStatusCode.InternalServerError, new { title = "Npgsql.PostgresException" });

        await BookAsync(panel);

        var html = await panel.Browser.GetStringAsync("/Appointments");
        Assert.Contains("Failed to create a new appointment.", html);
        Assert.DoesNotContain("Internal Server Error", html);
        Assert.DoesNotContain("Npgsql", html);
    }
}
