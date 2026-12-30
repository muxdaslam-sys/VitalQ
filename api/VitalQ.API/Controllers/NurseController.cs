using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VitalQ.BusinessLogic.Interfaces;
using VitalQ.Entities.DTOs;

namespace VitalQ.API.Controllers;

/// <summary>
/// Exposes nurse station endpoints: patient lookup, walk-in registration, token issuance, and clinical triage.
/// </summary>
[Authorize(Roles = "Nurse,Admin")]
[ApiController]
[Route("api/nurse")]
public class NurseController : ControllerBase
{
    private readonly INurseService _nurseService;
    private readonly IDoctorService _doctorService;
    private readonly IQueueNotificationService _notificationService;
    private readonly ILogger<NurseController>? _logger;

    public NurseController(
        INurseService nurseService,
        IDoctorService doctorService,
        IQueueNotificationService notificationService,
        ILogger<NurseController>? logger = null)
    {
        _nurseService = nurseService;
        _doctorService = doctorService;
        _notificationService = notificationService;
        _logger = logger;
    }

    #region 1. Patient Lookup & Identification

    /// <summary>
    /// Search patients by Token Number, MRN, Phone, or Name for intake at the clinic desk (GET /api/nurse/patients/search?query=...).
    /// </summary>
    [HttpGet("patients/search")]
    public async Task<IActionResult> SearchPatients([FromQuery] string query)
    {
        var (allowed, _, _) = await ResolveCallerStationScopeAsync(null);
        if (!allowed)
        {
            return Forbid();
        }

        var result = await _nurseService.SearchPatientsAsync(query);
        return Ok(result);
    }

    #endregion

    #region 2. Clinical Triage & Vital Signs Intake

    /// <summary>
    /// List patients booked today awaiting vital signs intake (GET /api/nurse/triage/pending?departmentId=...&nursingStationId=...).
    /// </summary>
    [HttpGet("triage/pending")]
    public async Task<IActionResult> GetPendingTriage([FromQuery] Guid? departmentId = null, [FromQuery] Guid? nursingStationId = null)
    {
        var (allowed, stationId, scopedDeptId) = await ResolveCallerStationScopeAsync(nursingStationId);
        if (!allowed)
        {
            return Forbid();
        }

        if (scopedDeptId.HasValue && departmentId.HasValue && departmentId.Value != scopedDeptId.Value)
        {
            return Forbid();
        }

        var result = await _nurseService.GetPendingTriageQueueAsync(scopedDeptId ?? departmentId, stationId);
        return Ok(result);
    }

    /// <summary>
    /// Record vitals (BP, SpO2, HR, Temp, Pain) and assign CTAS urgency level (POST /api/nurse/triage/{id}).
    /// </summary>
    [HttpPost("triage/{id:guid}")]
    public async Task<IActionResult> SubmitTriage(Guid id, [FromBody] TriageRequest request)
    {
        var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdStr, out var nurseUserId))
        {
            return Unauthorized();
        }

        var (allowed, stationId, scopedDeptId) = await ResolveCallerStationScopeAsync(request.NursingStationId);
        if (!allowed)
        {
            return Forbid();
        }

        if (stationId.HasValue && !User.IsInRole("Admin"))
        {
            request.NursingStationId = stationId.Value;
        }

        var tokenDeptId = await _nurseService.GetTokenDepartmentIdAsync(id);
        if (tokenDeptId.HasValue && scopedDeptId.HasValue && tokenDeptId.Value != scopedDeptId.Value)
        {
            return Forbid();
        }

        try
        {
            var token = await _nurseService.RecordVitalsAndTriageAsync(id, nurseUserId, request);
            await _notificationService.NotifyTriageCompletedAsync(token);
            return Ok(token);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "This token was updated by another user. Please refresh and try again." });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while recording vital signs for token {TokenId}", id);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while recording vital signs." });
        }
    }

    /// <summary>
    /// View recorded vitals and clinical assessment for a token (GET /api/nurse/triage/{id}).
    /// </summary>
    [Authorize(Roles = "Nurse,Doctor,Admin")]
    [HttpGet("triage/{id:guid}")]
    public async Task<IActionResult> GetTriageAssessment(Guid id)
    {
        if (!User.IsInRole("Admin"))
        {
            if (User.IsInRole("Doctor"))
            {
                var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!Guid.TryParse(userIdStr, out var callerUserId))
                {
                    return Unauthorized();
                }

                var ownerDoctorUserId = await _nurseService.GetTokenDoctorUserIdAsync(id);
                if (ownerDoctorUserId.HasValue && ownerDoctorUserId.Value != callerUserId)
                {
                    return Forbid();
                }
            }
            else if (User.IsInRole("Nurse"))
            {
                var (allowed, _, scopedDeptId) = await ResolveCallerStationScopeAsync(null);
                if (!allowed) return Forbid();

                var tokenDeptId = await _nurseService.GetTokenDepartmentIdAsync(id);
                if (tokenDeptId.HasValue && scopedDeptId.HasValue && tokenDeptId.Value != scopedDeptId.Value)
                {
                    return Forbid();
                }
            }
        }

        var result = await _nurseService.GetTriageAssessmentAsync(id);
        if (result == null)
        {
            return NotFound(new { message = "No triage assessment found for this token." });
        }
        return Ok(result);
    }

    #endregion

    #region 3. Dashboard KPIs & Live Doctor Queues

    /// <summary>
    /// Aggregates today's clinic metrics and doctor live queue roster (GET /api/nurse/dashboard/stats).
    /// </summary>
    [HttpGet("dashboard/stats")]
    public async Task<IActionResult> GetDashboardStats()
    {
        var (allowed, stationId, _) = await ResolveCallerStationScopeAsync(null);
        if (!allowed)
        {
            return Forbid();
        }

        var result = await _nurseService.GetDashboardStatsAsync(stationId);
        return Ok(result);
    }

    /// <summary>
    /// Detailed live queue for a specific doctor with priority scores and full triage vitals (GET /api/nurse/doctors/{doctorId}/queue).
    /// </summary>
    [HttpGet("doctors/{doctorId:guid}/queue")]
    public async Task<IActionResult> GetDoctorQueue(Guid doctorId)
    {
        var (allowed, _, scopedDeptId) = await ResolveCallerStationScopeAsync(null);
        if (!allowed) return Forbid();

        var docDeptId = await _nurseService.GetDoctorDepartmentIdAsync(doctorId);
        if (docDeptId.HasValue && scopedDeptId.HasValue && docDeptId.Value != scopedDeptId.Value)
        {
            return Forbid();
        }

        try
        {
            var result = await _nurseService.GetDoctorQueueAsync(doctorId);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Retrieves active booked tokens today for a patient selected in search (GET /api/nurse/patients/{patientId}/tokens/today).
    /// </summary>
    [HttpGet("patients/{patientId:guid}/tokens/today")]
    public async Task<IActionResult> GetPatientActiveTokens(Guid patientId)
    {
        var (allowed, _, _) = await ResolveCallerStationScopeAsync(null);
        if (!allowed)
        {
            return Forbid();
        }

        var result = await _nurseService.GetPatientActiveTokensAsync(patientId);
        return Ok(result);
    }

    /// <summary>
    /// Complete patient profile and historical visits for the Full Details modal (GET /api/nurse/patients/{patientId}/details).
    /// </summary>
    [HttpGet("patients/{patientId:guid}/details")]
    public async Task<IActionResult> GetPatientDetails(Guid patientId)
    {
        var (allowed, _, _) = await ResolveCallerStationScopeAsync(null);
        if (!allowed)
        {
            return Forbid();
        }

        try
        {
            var result = await _nurseService.GetPatientDetailsAsync(patientId);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Computes real-time line position, wait estimates, and doctor queue visualizer for a token (GET /api/nurse/tokens/{tokenId}/queue-position).
    /// </summary>
    [HttpGet("tokens/{tokenId:guid}/queue-position")]
    public async Task<IActionResult> GetPatientQueuePosition(Guid tokenId)
    {
        var (allowed, _, scopedDeptId) = await ResolveCallerStationScopeAsync(null);
        if (!allowed) return Forbid();

        var tokenDeptId = await _nurseService.GetTokenDepartmentIdAsync(tokenId);
        if (tokenDeptId.HasValue && scopedDeptId.HasValue && tokenDeptId.Value != scopedDeptId.Value)
        {
            return Forbid();
        }

        try
        {
            var result = await _nurseService.GetPatientQueuePositionAsync(tokenId);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    #endregion

    #region 4. Emergency Walk-In & Fast-Track Intake

    /// <summary>
    /// Enhanced walk-in intake with automatic patient deduplication and Code-Red bypass option (POST /api/nurse/tokens/walk-in-emergency).
    /// </summary>
    [HttpPost("tokens/walk-in-emergency")]
    public async Task<IActionResult> ProcessEmergencyWalkIn([FromBody] EmergencyWalkInBookingRequest request)
    {
        var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdStr, out var nurseUserId))
        {
            return Unauthorized();
        }

        var (allowed, stationId, scopedDeptId) = await ResolveCallerStationScopeAsync(null);
        if (!allowed) return Forbid();

        var docDeptId = await _nurseService.GetDoctorDepartmentIdAsync(request.DoctorId);
        if (docDeptId.HasValue && scopedDeptId.HasValue && docDeptId.Value != scopedDeptId.Value)
        {
            return Forbid();
        }

        try
        {
            var token = await _nurseService.ProcessEmergencyWalkInAsync(request, nurseUserId, stationId);
            await _notificationService.NotifyTokenBookedAsync(token);

            if (request.IsEmergencyCodeRed)
            {
                await _notificationService.NotifyTriageCompletedAsync(token);
            }

            return Ok(token);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while processing emergency walk-in token.");
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while issuing the walk-in token." });
        }
    }

    /// <summary>
    /// Issues a token for an existing registered patient with optional Code-Red emergency bypass (POST /api/nurse/patients/{patientId}/book-token).
    /// </summary>
    [HttpPost("patients/{patientId:guid}/book-token")]
    public async Task<IActionResult> BookTokenForExistingPatient(Guid patientId, [FromBody] ExistingPatientTokenBookingRequest request)
    {
        var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdStr, out var nurseUserId))
        {
            return Unauthorized();
        }

        var (allowed, stationId, scopedDeptId) = await ResolveCallerStationScopeAsync(null);
        if (!allowed) return Forbid();

        var docDeptId = await _nurseService.GetDoctorDepartmentIdAsync(request.DoctorId);
        if (docDeptId.HasValue && scopedDeptId.HasValue && docDeptId.Value != scopedDeptId.Value)
        {
            return Forbid();
        }

        try
        {
            var token = await _nurseService.BookTokenForExistingPatientAsync(patientId, request, nurseUserId, stationId);
            await _notificationService.NotifyTokenBookedAsync(token);

            if (request.IsEmergencyCodeRed)
            {
                await _notificationService.NotifyTriageCompletedAsync(token);
            }

            return Ok(token);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while issuing token for patient {PatientId}.", patientId);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while issuing the patient token." });
        }
    }

    /// <summary>
    /// Restores a skipped patient back into the doctor's active waiting queue from the Nurse Desk (POST /api/nurse/tokens/{id}/requeue).
    /// </summary>
    [HttpPost("tokens/{id:guid}/requeue")]
    public async Task<IActionResult> RequeuePatient(Guid id)
    {
        var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdStr, out var nurseUserId))
        {
            return Unauthorized();
        }

        var (allowed, _, scopedDeptId) = await ResolveCallerStationScopeAsync(null);
        if (!allowed) return Forbid();

        var tokenDeptId = await _nurseService.GetTokenDepartmentIdAsync(id);
        if (tokenDeptId.HasValue && scopedDeptId.HasValue && tokenDeptId.Value != scopedDeptId.Value)
        {
            return Forbid();
        }

        try
        {
            var token = await _doctorService.RequeuePatientAsync(id, nurseUserId);
            await _notificationService.NotifyQueueUpdatedAsync(token.DoctorId, token);
            return Ok(token);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "This token was updated by another user. Please refresh and try again." });
        }
    }

    /// <summary>
    /// Cancels an active token from the nurse desk with optional clinical reason (POST /api/nurse/tokens/{id}/cancel).
    /// </summary>
    [HttpPost("tokens/{id:guid}/cancel")]
    public async Task<IActionResult> CancelToken(Guid id, [FromBody] CancelTokenRequest? request = null)
    {
        var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdStr, out var nurseUserId))
        {
            return Unauthorized();
        }

        var (allowed, _, scopedDeptId) = await ResolveCallerStationScopeAsync(null);
        if (!allowed) return Forbid();

        var tokenDeptId = await _nurseService.GetTokenDepartmentIdAsync(id);
        if (tokenDeptId.HasValue && scopedDeptId.HasValue && tokenDeptId.Value != scopedDeptId.Value)
        {
            return Forbid();
        }

        try
        {
            var token = await _nurseService.CancelTokenAsync(id, nurseUserId, request?.Notes);
            await _notificationService.NotifyQueueUpdatedAsync(token.DoctorId, token);
            return Ok(token);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "This token was updated by another user. Please refresh and try again." });
        }
    }

    #endregion

    #region Internal SBAC Helper

    /// <summary>
    /// Resolves caller station scope:
    /// - Admin: full hospital access.
    /// - Nurse assigned to a specific department station: locked to that department.
    /// - Nurse assigned to an active General Reception station (DepartmentId == null): allowed across departments.
    /// - Nurse with missing, deleted, or inactive station: denied (403).
    /// </summary>
    private async Task<(bool Allowed, Guid? StationId, Guid? DepartmentId)> ResolveCallerStationScopeAsync(Guid? requestedStationId)
    {
        if (User.IsInRole("Admin"))
        {
            var (allowed, deptId) = await _nurseService.ResolveStationScopeAsync(requestedStationId);
            return (allowed, requestedStationId, deptId);
        }

        var stationClaim = User.FindFirst("nursingStationId")?.Value;
        if (!Guid.TryParse(stationClaim, out var assignedStationId) || assignedStationId == Guid.Empty)
        {
            return (false, null, null);
        }

        var (stationAllowed, stationDeptId) = await _nurseService.ResolveStationScopeAsync(assignedStationId);
        return (stationAllowed, assignedStationId, stationDeptId);
    }

    #endregion
}

