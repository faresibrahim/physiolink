using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.ClinicalNotes;
using PhysioLink.Domain.Enums;

namespace PhysioLink.Application.Interfaces
{
    // Clinical notes for the current clinic. Every id is resolved through the
    // clinic query filter, so anything from another clinic reads as not found.
    public interface IClinicalNoteService
    {
        // Null when the patient isn't in this clinic.
        Task<PagedResult<ClinicalNoteSummaryDto>?> GetForPatientAsync(
            Guid patientId, ClinicalNoteType? type, ClinicalNoteStatus? status, int page, int pageSize,
            CancellationToken ct = default);

        Task<ClinicalNoteResult<ClinicalNoteDto>> CreateAsync(
            Guid patientId, CreateClinicalNoteDto request, CancellationToken ct = default);

        // Null when the note isn't in this clinic (or was deleted).
        Task<ClinicalNoteDto?> GetByIdAsync(Guid id, CancellationToken ct = default);

        Task<ClinicalNoteResult<SaveClinicalNoteDraftResultDto>> SaveDraftAsync(
            Guid id, SaveClinicalNoteDraftDto request, CancellationToken ct = default);

        Task<ClinicalNoteResult<bool>> DeleteDraftAsync(Guid id, CancellationToken ct = default);
    }
}
