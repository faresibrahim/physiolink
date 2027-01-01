namespace PhysioLink.AdminPanel.Services;

// The appointment requests waiting for an answer, fetched once per page however many parts
// of it ask: the sidebar counts them on every page and the dashboard lists them.
public class PendingRequests
{
    private readonly ApiClient _apiClient;
    private Task<List<AppointmentRequestResponse>?>? _list;

    public PendingRequests(ApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public Task<List<AppointmentRequestResponse>?> GetAsync() =>
        _list ??= _apiClient.GetAppointmentRequestsAsync(null);
}
