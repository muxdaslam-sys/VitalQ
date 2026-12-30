using VitalQ.Entities.DTOs;

namespace VitalQ.BusinessLogic.Interfaces;

/// <summary>
/// Dedicated service for the Doctor Consultation Room on PC.
/// Handles doctor queue management, calling next patient, skipping, requeueing, and consultation completion.
/// </summary>
public interface IDoctorService
{
    #region 1. Doctor Profile, Identity & Shift KPIs

    /// <summary>
    /// Retrieves the doctor clinical profile linked to an authenticated user ID.
    /// </summary>
    Task<DoctorResponse?> GetDoctorByUserIdAsync(Guid userId);

    /// <summary>
    /// Computes real-time shift performance metrics for the doctor consultation desk.
    /// </summary>
    Task<DoctorDashboardStatsDto> GetDashboardStatsAsync(Guid doctorId);

    /// <summary>
    /// Updates physician availability status (Available, Busy, OnLeave).
    /// </summary>
    Task<DoctorResponse> UpdateDoctorStatusAsync(Guid doctorId, string status);

    #endregion

    #region 2. Live Consultation Queue & Summoning

    /// <summary>
    /// Retrieves the live priority-sorted queue for a doctor's consultation room.
    /// </summary>
    Task<IEnumerable<QueueTokenResponse>> GetMyQueueAsync(Guid doctorId);

    /// <summary>
    /// Retrieves the patient currently called into the doctor's consultation room.
    /// </summary>
    Task<QueueTokenResponse?> GetCurrentCalledPatientAsync(Guid doctorId);

    /// <summary>
    /// Calls the next highest-priority patient into the consultation room.
    /// </summary>
    Task<QueueTokenResponse?> CallNextPatientAsync(Guid doctorId);

    /// <summary>
    /// Re-broadcasts the melodic summon chime and room assignment to an already-called patient.
    /// </summary>
    Task<QueueTokenResponse?> ResummonPatientAsync(Guid tokenId, Guid doctorId, bool isAdmin = false);

    #endregion

    #region 3. Queue Advancement & State Transitions

    /// <summary>
    /// Marks a called patient as skipped if they are absent.
    /// </summary>
    Task<QueueTokenResponse> SkipPatientAsync(Guid tokenId, Guid doctorUserId);

    /// <summary>
    /// Returns a skipped patient back to the active waiting queue.
    /// </summary>
    Task<QueueTokenResponse> RequeuePatientAsync(Guid tokenId, Guid doctorUserId);

    /// <summary>
    /// Completes the consultation with clinical diagnosis and prescription notes.
    /// </summary>
    Task<QueueTokenResponse> CompleteConsultationAsync(Guid tokenId, Guid doctorUserId, CompleteConsultationRequest request);

    #endregion

    #region 4. Encounter History & Patient Dossier

    /// <summary>
    /// Retrieves consultations completed today by the specified doctor in chronological order.
    /// </summary>
    Task<IEnumerable<QueueTokenResponse>> GetCompletedHistoryTodayAsync(Guid doctorId);

    /// <summary>
    /// Checks whether the specified doctor has at least one active or past token with the given patient.
    /// </summary>
    Task<bool> HasDoctorSeenPatientAsync(Guid doctorId, Guid patientId);

    /// <summary>
    /// Retrieves previous hospital encounters and consultation notes for a patient.
    /// </summary>
    Task<IEnumerable<PatientVisitHistoryDto>> GetPatientPastEncountersAsync(Guid patientId);

    #endregion

    #region 5. Background Engine & SLA Maintenance

    /// <summary>
    /// Recalculates dynamic wait-time priority scores across all waiting tokens.
    /// </summary>
    Task<bool> RecalculateQueueScoresAsync();

    /// <summary>
    /// Recalculates dynamic wait-time priority scores and returns distinct DoctorIds whose queues changed.
    /// </summary>
    Task<IReadOnlyList<Guid>> RecalculateQueueScoresWithDoctorsAsync();

    /// <summary>
    /// Sweeps and marks unvisited stale tokens from past days as expired.
    /// </summary>
    Task<int> ExpireStaleTokensAsync();

    /// <summary>
    /// Sweeps stale unvisited tokens and 60-minute abandoned holds, returning distinct affected DoctorIds.
    /// </summary>
    Task<IReadOnlyList<Guid>> ExpireStaleTokensWithDoctorsAsync();

    #endregion
}
