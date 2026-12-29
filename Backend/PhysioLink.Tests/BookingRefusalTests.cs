using Microsoft.AspNetCore.Mvc;
using PhysioLink.API.Controllers.Admin;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Appointments;
using PhysioLink.Application.Exceptions;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.Tests;

// The panel shows staff the reason a booking was refused, and reads it from { message }.
public class BookingRefusalTests
{
    [Fact]
    public async Task The_reason_is_sent_as_a_message()
    {
        var controller = new AdminAppointmentsController(new RefusingService("That time was just taken."));

        var result = Assert.IsType<ConflictObjectResult>(await controller.Create(new CreateAppointmentDto { Title = "Follow-up" }));

        Assert.Equal("""{"message":"That time was just taken."}""", System.Text.Json.JsonSerializer.Serialize(result.Value));
    }

    private sealed class RefusingService(string reason) : IAdminAppointmentService
    {
        public Task<AdminAppointmentDto?> CreateAsync(CreateAppointmentDto dto) => throw new SlotConflictException(reason);

        public Task<PagedResult<AdminAppointmentDto>> GetAllAsync(int page, int pageSize, DateTime? from = null, DateTime? to = null, string? status = null, string? therapistName = null) =>
            throw new NotImplementedException();
        public Task<PagedResult<AdminAppointmentDto>> GetHistoryAsync(int page, int pageSize, string? status = null, string? therapistName = null) =>
            throw new NotImplementedException();
        public Task<AdminAppointmentDto?> GetByIdAsync(Guid id) => throw new NotImplementedException();
        public Task<AdminAppointmentDto?> UpdateAsync(Guid id, UpdateAppointmentDto dto) => throw new NotImplementedException();
        public Task<bool> DeleteAsync(Guid id) => throw new NotImplementedException();
        public Task<List<AppointmentRequestQueueDto>> GetRequestsAsync(Guid? therapistId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<AppointmentActionOutcome> AcceptAsync(Guid appointmentId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AppointmentActionOutcome> RejectAsync(Guid appointmentId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AppointmentActionOutcome> CancelAsync(Guid appointmentId, CancellationToken ct = default) => throw new NotImplementedException();
    }
}
