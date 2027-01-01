using System.Net;

namespace PhysioLink.AdminPanel.Tests;

// "Clinic details saved." and the like float over the page: they are drawn outside its
// content, which must not move when they come and go.
public class PageMessageTests
{
    [Theory]
    [InlineData(HttpStatusCode.NoContent, "pl-toast-success")]
    [InlineData(HttpStatusCode.InternalServerError, "pl-toast-error")]
    public async Task The_result_of_an_action_is_not_part_of_the_page_content(HttpStatusCode answer, string message)
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        var patient = Guid.NewGuid();
        panel.Api.Status[$"PUT /api/v1/admin/patients/{patient}/active"] = answer;

        await panel.PostAsync("/Patients", "/Patients/SetActive", ("id", patient.ToString()), ("isActive", "true"));
        var html = await panel.Browser.GetStringAsync("/Patients");

        var holder = html.IndexOf("class=\"page-toasts\"", StringComparison.Ordinal);
        var shown = html.IndexOf($"id=\"{message}\"", StringComparison.Ordinal);
        var content = html.IndexOf("class=\"screens\"", StringComparison.Ordinal);
        Assert.True(holder > 0 && holder < shown && shown < content, $"holder {holder}, message {shown}, content {content}");
    }
}
