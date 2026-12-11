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

        // version: the draft's version the client last saw; a newer save wins (Stale).
        Task<ClinicalNoteResult<bool>> DeleteDraftAsync(Guid id, uint version, CancellationToken ct = default);

        // Validates the stored content with the sign-time rules, then locks the note.
        Task<ClinicalNoteResult<ClinicalNoteDto>> SignAsync(
            Guid id, SignClinicalNoteDto request, CancellationToken ct = default);

        Task<ClinicalNoteResult<ClinicalNoteAddendumDto>> AddAddendumAsync(
            Guid id, AddClinicalNoteAddendumDto request, CancellationToken ct = default);

        // The patient's most recent signed note (optionally of one type). NotFound when
        // the patient isn't in this clinic; Ok(null) when there's no signed note.
        Task<ClinicalNoteResult<ClinicalNoteSummaryDto?>> GetLatestSignedAsync(
            Guid patientId, ClinicalNoteType? type, CancellationToken ct = default);

        // The current clinic's name, address and phone, for printed notes. Null when
        // there is no clinic in context.
        Task<ClinicLetterheadDto?> GetLetterheadAsync(CancellationToken ct = default);
    }
}
