using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using VitalQ.BusinessLogic.Interfaces;
using VitalQ.BusinessLogic.Services;
using VitalQ.Entities.DTOs;

namespace VitalQ.API.Controllers;

/// <summary>
/// Exposes administrative endpoints for hospital managers:
/// - Real-time system KPI statistics
/// - Staff & administrative account management
/// - Doctor rosters and practice profiles
/// - Clinical department hierarchy
/// - Nursing triage desks
/// - Master patient directory lookup
/// All endpoints are restricted to authenticated users holding the "Admin" role.
/// </summary>
[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/admin")]
public class AdminController : ControllerBase
{
    private readonly IAdminService _adminService;
    private readonly IQueueNotificationService _notificationService;
    private readonly IDistributedCache? _distributedCache;
    private readonly ILogger<AdminController>? _logger;

    public AdminController(
        IAdminService adminService,
        IQueueNotificationService notificationService,
        IDistributedCache? distributedCache = null,
        ILogger<AdminController>? logger = null)
    {
        _adminService = adminService;
        _notificationService = notificationService;
        _distributedCache = distributedCache;
        _logger = logger;
    }

    #region 0. Dashboard Stats & Analytics

    /// <summary>
    /// Aggregated KPI counts for the Admin Dashboard overview (GET /api/admin/dashboard/stats).
    /// Executes fast SQL count aggregations in a single round-trip without serializing large entity lists.
    /// </summary>
    [HttpGet("dashboard/stats")]
    public async Task<IActionResult> GetDashboardStats()
    {
        try
        {
            var stats = await _adminService.GetDashboardStatsAsync();
            return Ok(stats);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while fetching admin dashboard statistics.");
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while fetching dashboard statistics." });
        }
    }

    #endregion

    #region 1. Staff & Admin Account Management

    /// <summary>
    /// List all staff and admin accounts with their credentials (GET /api/admin/users).
    /// </summary>
    [HttpGet("users")]
    public async Task<IActionResult> GetStaffUsers()
    {
        var users = await _adminService.GetAllStaffUsersAsync();
        return Ok(users);
    }

    /// <summary>
    /// Create an Admin or Nurse staff user account (POST /api/admin/users).
    /// Passwords are intentionally stored in plain text per hospital deployment requirements.
    /// </summary>
    [HttpPost("users")]
    public async Task<IActionResult> CreateAdminUser([FromBody] CreateUserRequest request)
    {
        try
        {
            var user = await _adminService.CreateAdminUserAsync(request);
            return Ok(user);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while creating staff user account.");
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while creating the user account." });
        }
    }

    /// <summary>
    /// Update a staff or admin user account (PUT /api/admin/users/{id}).
    /// </summary>
    [HttpPut("users/{id}")]
    public async Task<IActionResult> UpdateUser(Guid id, [FromBody] UpdateUserRequest request)
    {
        var userIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        Guid? callerUserId = Guid.TryParse(userIdStr, out var parsedCallerId) ? parsedCallerId : null;

        try
        {
            var user = await _adminService.UpdateUserAsync(id, request, callerUserId);
            var sessionRevoked = !request.IsActive;
            if (!sessionRevoked && _distributedCache != null)
            {
                try
                {
                    var marker = await _distributedCache.GetStringAsync(AuthService.GetActiveSessionCacheKey(user.Id));
                    sessionRevoked = string.Equals(marker, AuthService.RevokedSessionMarker, StringComparison.Ordinal);
                }
                catch { /* Non-blocking */ }
            }

            if (sessionRevoked)
            {
                try
                {
                    await _notificationService.NotifySessionReplacedAsync(user.Id, AuthService.RevokedSessionMarker);
                }
                catch { /* Non-blocking */ }
            }
            return Ok(user);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while updating staff user {UserId}.", id);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while updating the user account." });
        }
    }

    #endregion

    #region 2. Doctor Roster & Practice Profile

    /// <summary>
    /// List all doctors with their user and department details (GET /api/admin/doctors).
    /// </summary>
    [HttpGet("doctors")]
    public async Task<IActionResult> GetDoctors()
    {
        var doctors = await _adminService.GetAllDoctorsAsync();
        return Ok(doctors);
    }

    /// <summary>
    /// Add a new doctor with login credentials and clinical practice settings (POST /api/admin/doctors).
    /// </summary>
    [HttpPost("doctors")]
    public async Task<IActionResult> CreateDoctor([FromBody] CreateDoctorRequest request)
    {
        try
        {
            var doctor = await _adminService.CreateDoctorAsync(request);
            return CreatedAtAction(nameof(GetDoctors), new { id = doctor.Id }, doctor);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while creating doctor profile.");
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while creating the doctor profile." });
        }
    }

    /// <summary>
    /// Update doctor details and credentials (PUT /api/admin/doctors/{id}).
    /// </summary>
    [HttpPut("doctors/{id}")]
    public async Task<IActionResult> UpdateDoctor(Guid id, [FromBody] UpdateDoctorRequest request)
    {
        try
        {
            var doctor = await _adminService.UpdateDoctorAsync(id, request);
            if (!string.IsNullOrEmpty(request.Status))
            {
                try { await _notificationService.NotifyDoctorStatusChangedAsync(id, request.Status); } catch { /* Non-blocking */ }
            }
            var sessionRevoked = false;
            if (_distributedCache != null)
            {
                try
                {
                    var marker = await _distributedCache.GetStringAsync(AuthService.GetActiveSessionCacheKey(doctor.UserId));
                    sessionRevoked = string.Equals(marker, AuthService.RevokedSessionMarker, StringComparison.Ordinal);
                }
                catch { /* Non-blocking */ }
            }
            if (sessionRevoked)
            {
                try
                {
                    await _notificationService.NotifySessionReplacedAsync(doctor.UserId, AuthService.RevokedSessionMarker);
                }
                catch { /* Non-blocking */ }
            }
            return Ok(doctor);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while updating doctor profile {DoctorId}.", id);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while updating the doctor profile." });
        }
    }

    /// <summary>
    /// Quick toggle between Available and OnLeave (PATCH /api/admin/doctors/{id}/status).
    /// </summary>
    [HttpPatch("doctors/{id}/status")]
    public async Task<IActionResult> ToggleDoctorStatus(Guid id, [FromBody] UpdateDoctorStatusRequest request)
    {
        try
        {
            var doctor = await _adminService.UpdateDoctorStatusAsync(id, request);
            await _notificationService.NotifyDoctorStatusChangedAsync(id, request.Status);
            return Ok(doctor);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while updating status for doctor {DoctorId}.", id);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while updating doctor status." });
        }
    }

    #endregion

    #region 3. Clinical Department Management

    /// <summary>
    /// List all departments (GET /api/admin/departments).
    /// </summary>
    [HttpGet("departments")]
    public async Task<IActionResult> GetDepartments()
    {
        var departments = await _adminService.GetAllDepartmentsAsync();
        return Ok(departments);
    }

    /// <summary>
    /// Create a new department with unique code prefix (POST /api/admin/departments).
    /// </summary>
    [HttpPost("departments")]
    public async Task<IActionResult> CreateDepartment([FromBody] CreateDepartmentRequest request)
    {
        try
        {
            var department = await _adminService.CreateDepartmentAsync(request);
            return CreatedAtAction(nameof(GetDepartments), new { id = department.Id }, department);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while creating department.");
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while creating the department." });
        }
    }

    /// <summary>
    /// Update department details (PUT /api/admin/departments/{id}).
    /// </summary>
    [HttpPut("departments/{id}")]
    public async Task<IActionResult> UpdateDepartment(Guid id, [FromBody] UpdateDepartmentRequest request)
    {
        try
        {
            var department = await _adminService.UpdateDepartmentAsync(id, request);
            return Ok(department);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while updating department {DepartmentId}.", id);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while updating the department." });
        }
    }

    #endregion

    #region 4. Nursing Station Management

    /// <summary>
    /// List all nursing stations, optionally filtered by department (GET /api/admin/nursing-stations?departmentId=...).
    /// </summary>
    [HttpGet("nursing-stations")]
    public async Task<IActionResult> GetNursingStations([FromQuery] Guid? departmentId = null)
    {
        var stations = await _adminService.GetAllNursingStationsAsync(departmentId);
        return Ok(stations);
    }

    /// <summary>
    /// Create a new nursing desk (POST /api/admin/nursing-stations).
    /// </summary>
    [HttpPost("nursing-stations")]
    public async Task<IActionResult> CreateNursingStation([FromBody] CreateNursingStationRequest request)
    {
        try
        {
            var station = await _adminService.CreateNursingStationAsync(request);
            return CreatedAtAction(nameof(GetNursingStations), new { id = station.Id }, station);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while creating nursing station.");
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while creating the nursing station." });
        }
    }

    /// <summary>
    /// Update nursing desk details (PUT /api/admin/nursing-stations/{id}).
    /// </summary>
    [HttpPut("nursing-stations/{id}")]
    public async Task<IActionResult> UpdateNursingStation(Guid id, [FromBody] UpdateNursingStationRequest request)
    {
        try
        {
            var station = await _adminService.UpdateNursingStationAsync(id, request);
            return Ok(station);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while updating nursing station {StationId}.", id);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An internal error occurred while updating the nursing station." });
        }
    }

    #endregion

    #region 5. Patient Directory & Clinical Lookup

    /// <summary>
    /// Browse registered patients (up to 50), with indexed B-tree search (GET /api/admin/patients?search=...).
    /// </summary>
    [HttpGet("patients")]
    public async Task<IActionResult> GetPatients([FromQuery] string? search = null)
    {
        var patients = await _adminService.GetPatientDirectoryAsync(search);
        return Ok(patients);
    }

    /// <summary>
    /// Get a single patient's full profile and visit history (GET /api/admin/patients/{id}).
    /// </summary>
    [HttpGet("patients/{id}")]
    public async Task<IActionResult> GetPatientById(Guid id)
    {
        var patient = await _adminService.GetPatientDetailsByIdAsync(id);
        if (patient == null)
        {
            return NotFound(new { message = $"Patient with ID '{id}' not found." });
        }
        return Ok(patient);
    }

    #endregion
}
