using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using VitalQ.DataAccess;

namespace VitalQ.API.Hubs;

/// <summary>
/// Real-time SignalR WebSocket hub for PC and Mobile browser clients.
/// Route: /hubs/queue
/// Protects staff/user channels with role/identity checks while keeping public token tracking privacy-safe.
/// </summary>
public class QueueHub : Hub
{
    private readonly VitalQDbContext _context;

    public QueueHub(VitalQDbContext context)
    {
        _context = context;
    }

    // Staff room channel: contains patient names/phones, so locked to authenticated staff only
    [Authorize(Roles = "Doctor,Nurse,Admin")]
    public async Task JoinDoctorGroup(string doctorId)
    {
        if (Context.User?.IsInRole("Doctor") == true)
        {
            var userIdStr = Context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(userIdStr, out var callerUserId) || !Guid.TryParse(doctorId, out var targetDoctorId))
            {
                throw new HubException("Unauthorized doctor room request.");
            }

            var ownsRoom = await _context.Doctors
                .AsNoTracking()
                .AnyAsync(d => d.Id == targetDoctorId && d.UserId == callerUserId);

            if (!ownsRoom)
            {
                throw new HubException("Doctors may only subscribe to their own consultation room.");
            }
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, $"doctor-{doctorId.ToLowerInvariant()}");
    }

    public async Task LeaveDoctorGroup(string doctorId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"doctor-{doctorId.ToLowerInvariant()}");
    }

    // Privacy-safe public queue-movement ping channel (receives doctorId only, zero patient PII)
    public async Task JoinDoctorPublicGroup(string doctorId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"doctor-public-{doctorId.ToLowerInvariant()}");
    }

    public async Task LeaveDoctorPublicGroup(string doctorId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"doctor-public-{doctorId.ToLowerInvariant()}");
    }

    // Nurse triage station PC joins nurse group
    [Authorize(Roles = "Nurse,Admin")]
    public async Task JoinNurseStationGroup()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "nurse-station");
    }

    public async Task LeaveNurseStationGroup()
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, "nurse-station");
    }

    // Anonymous-friendly single-token channel (unguessable UUID) for live chime/call alerts on /track
    public async Task JoinTokenGroup(string tokenId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"patient-{tokenId.ToLowerInvariant()}");
    }

    public async Task LeaveTokenGroup(string tokenId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"patient-{tokenId.ToLowerInvariant()}");
    }

    // Clinical department wide broadcast group
    [Authorize(Roles = "Doctor,Nurse,Admin,Patient")]
    public async Task JoinDepartmentGroup(string deptId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"department-{deptId.ToLowerInvariant()}");
    }

    public async Task LeaveDepartmentGroup(string deptId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"department-{deptId.ToLowerInvariant()}");
    }

    // Hospital Administration real-time KPI overview group
    [Authorize(Roles = "Admin")]
    public async Task JoinAdminGroup()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "admin-dashboard");
    }

    public async Task LeaveAdminGroup()
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, "admin-dashboard");
    }

    // Per-user session channel used to sign out older devices on concurrent login
    [Authorize]
    public async Task JoinUserGroup(string userId)
    {
        var callerUserId = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(callerUserId) || !string.Equals(callerUserId, userId, StringComparison.OrdinalIgnoreCase))
        {
            throw new HubException("Cannot subscribe to another user's session channel.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, $"user-{userId.ToLowerInvariant()}");
    }

    public async Task LeaveUserGroup(string userId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"user-{userId.ToLowerInvariant()}");
    }
}
