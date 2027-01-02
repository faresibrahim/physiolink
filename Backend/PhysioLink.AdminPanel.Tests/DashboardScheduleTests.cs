using System.Net;
using System.Text.RegularExpressions;
using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels;

namespace PhysioLink.AdminPanel.Tests;

// The dashboard's main card: one clinic day of confirmed appointments.
public class DashboardScheduleTests
{
    // Asia/Hebron is UTC+2 in January, so the clinic's 5 January starts at 22:00 UTC on the 4th.
    private static DateTime Utc(int day, int hour, int minute = 0) => new(2027, 1, day, hour, minute, 0, DateTimeKind.Utc);

    private static AppointmentSummaryResponse At(DateTime utc, string patient, string therapist = "Tala Therapist") =>
        new() { AppointmentId = Guid.NewGuid(), PatientId = Guid.NewGuid(), AppointmentTime = utc, PatientName = patient, TherapistName = therapist };

    private static string[] Shown(DateTime now, params AppointmentSummaryResponse[] all) =>
        DashboardViewModel.ScheduleOf(all, now).Select(a => a.PatientName).ToArray();

    [Fact]
    public void Today_is_shown_whole_including_the_sessions_already_over()
    {
        var shown = Shown(Utc(5, 10),
            At(Utc(5, 12), "Afternoon"), At(Utc(5, 7), "Morning"), At(Utc(6, 7), "Tomorrow"));

        Assert.Equal(["Morning", "Afternoon"], shown);
    }

    [Fact]
    public void Sessions_at_the_same_time_are_ordered_by_therapist()
    {
        var shown = Shown(Utc(5, 6), At(Utc(5, 7), "B", "Zain"), At(Utc(5, 7), "A", "Amal"));

        Assert.Equal(["A", "B"], shown);
    }

    [Theory]
    [InlineData(30, "Last today")]   // still running
    [InlineData(60, "Sunday")]       // over
    public void The_next_booked_day_follows_once_the_last_session_is_over(int minutesAfterStart, string expected)
    {
        var last = Utc(5, 14);

        Assert.Equal([expected], Shown(last.AddMinutes(minutesAfterStart), At(last, "Last today"), At(Utc(10, 7), "Sunday")));
    }

    [Fact]
    public void Today_stays_when_nothing_is_booked_after_it() =>
        Assert.Equal(["Morning"], Shown(Utc(5, 15), At(Utc(5, 7), "Morning")));

    [Fact]
    public void The_day_is_the_clinics_and_not_utcs() =>
        Assert.Equal(["Just after midnight"], Shown(Utc(4, 21), At(Utc(4, 22, 30), "Just after midnight"), At(Utc(5, 22, 30), "The day after")));

    [Fact]
    public void Nothing_booked_is_an_empty_schedule() => Assert.Empty(Shown(Utc(5, 10)));

    [Fact]
    public async Task The_dashboard_lists_the_day_and_has_no_exercise_chart()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        var patientId = Guid.NewGuid();
        panel.Api.Bodies["GET /api/v1/admin/appointments"] = new
        {
            items = new[] { new { appointmentId = Guid.NewGuid(), patientId, patientName = "Huda Patient", therapistName = "Tala Therapist", appointmentTime = DateTime.UtcNow.AddMinutes(5), status = "Confirmed" } }
        };

        var html = await panel.Browser.GetStringAsync("/Dashboard");

        Assert.Contains("Huda Patient", html);
        Assert.Contains("/Patients/Detail/" + patientId, html);
        Assert.DoesNotContain("Home exercise activity", html);
        var call = Assert.Single(panel.Api.Calls("admin/appointments"));
        Assert.Contains("status=Confirmed", call.Query);
    }

    [Fact]
    public async Task The_dashboard_still_opens_when_the_appointments_cannot_be_loaded()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Status["GET /api/v1/admin/appointments"] = HttpStatusCode.InternalServerError;

        var html = await panel.Browser.GetStringAsync("/Dashboard");

        Assert.Contains("No upcoming appointments.", html);
    }

    [Fact]
    public async Task The_open_slots_left_today_are_counted_at_the_top()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies["GET /api/v1/admin/dashboard/insights"] = new
        {
            week = new[] { new { day = "2027-01-05", booked = 11, open = 6 }, new { day = "2027-01-06", booked = 20, open = 30 } }
        };

        var html = await panel.Browser.GetStringAsync("/Dashboard");

        Assert.Equal("6", OpenSlotsToday(html));
        Assert.Contains("<b>36</b> in the next 7 days", html);
        Assert.Contains("<b>31</b> booked in the next 7 days", html);
        Assert.DoesNotContain("Active Assignments", html);
    }

    [Fact]
    public async Task Open_slots_that_cannot_be_loaded_are_not_shown_as_none()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Status["GET /api/v1/admin/dashboard/insights"] = HttpStatusCode.InternalServerError;

        Assert.Equal("–", OpenSlotsToday(await panel.Browser.GetStringAsync("/Dashboard")));
    }

    private static string OpenSlotsToday(string html) =>
        WebUtility.HtmlDecode(Regex.Match(html, "Open Slots Today</span>\\s*<span class=\"dm-kpi-value\">([^<]*)<").Groups[1].Value);
}
