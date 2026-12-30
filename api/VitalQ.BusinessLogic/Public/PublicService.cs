using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalQ.BusinessLogic.Common;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using VitalQ.BusinessLogic.Interfaces;
using VitalQ.DataAccess;
using VitalQ.Entities.DTOs;
using VitalQ.Entities.Models;

namespace VitalQ.BusinessLogic.Services;

/// <summary>
/// Handles public department lookups, doctor schedules, and paper slip tracking.
/// Uses multi-tier L1 (In-Memory) + L2 (Redis Distributed Cache) caching to eliminate redundant database hits during peak hours.
/// </summary>
public class PublicService : IPublicService
{
    private readonly VitalQDbContext _context;
    private readonly IMemoryCache _cache;
    private readonly IDistributedCache? _distributedCache;

    public PublicService(VitalQDbContext context, IMemoryCache cache, IDistributedCache? distributedCache = null)
    {
        _context = context;
        _cache = cache;
        _distributedCache = distributedCache;
    }

    /// <summary>
    /// Returns active clinical departments. Cached in L1 Memory (2 min) and L2 Redis (5 min).
    /// Excludes internal sequence counters.
    /// </summary>
    public async Task<IEnumerable<PublicDepartmentResponse>> GetActiveDepartmentsAsync()
    {
        const string cacheKey = "ActiveDepartments";

        // 1. Check L1 Memory Cache
        if (_cache.TryGetValue(cacheKey, out IEnumerable<PublicDepartmentResponse>? memCached) && memCached != null)
        {
            return memCached;
        }

        // 2. Check L2 Distributed Cache (Redis)
        if (_distributedCache != null)
        {
            try
            {
                var redisData = await _distributedCache.GetStringAsync(cacheKey);
                if (!string.IsNullOrEmpty(redisData))
                {
                    var distributedCached = JsonSerializer.Deserialize<List<PublicDepartmentResponse>>(redisData);
                    if (distributedCached != null)
                    {
                        _cache.Set(cacheKey, distributedCached, TimeSpan.FromMinutes(1));
                        return distributedCached;
                    }
                }
            }
            catch
            {
                // Non-blocking fallback to SQL if Redis connection transiently drops
            }
        }

        // 3. L3 Database Query
        var departments = await _context.Departments
            .AsNoTracking()
            .Where(d => d.IsActive)
            .OrderBy(d => d.Name)
            .Select(d => new PublicDepartmentResponse
            {
                Id = d.Id,
                Code = d.Code,
                Name = d.Name,
                LocationFloor = d.LocationFloor,
                IsActive = d.IsActive
            })
            .ToListAsync();

        // 4. Save to L1 & L2
        _cache.Set(cacheKey, departments, TimeSpan.FromMinutes(2));

        if (_distributedCache != null)
        {
            try
            {
                var serialized = JsonSerializer.Serialize(departments);
                await _distributedCache.SetStringAsync(cacheKey, serialized, new DistributedCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5)
                });
            }
            catch
            {
                // Non-blocking
            }
        }

        return departments;
    }

    /// <summary>
    /// Returns active on-duty doctors in an active department. Cached in L1 Memory (1 min) and L2 Redis (3 min).
    /// Excludes usernames, passwords, and personal phone numbers.
    /// </summary>
    public async Task<IEnumerable<PublicDoctorResponse>> GetAvailableDoctorsAsync(Guid departmentId)
    {
        var cacheKey = $"AvailableDoctors_{departmentId}";

        // 1. Check L1 Memory Cache
        if (_cache.TryGetValue(cacheKey, out IEnumerable<PublicDoctorResponse>? memCached) && memCached != null)
        {
            return memCached;
        }

        // 2. Check L2 Distributed Cache (Redis)
        if (_distributedCache != null)
        {
            try
            {
                var redisData = await _distributedCache.GetStringAsync(cacheKey);
                if (!string.IsNullOrEmpty(redisData))
                {
                    var distributedCached = JsonSerializer.Deserialize<List<PublicDoctorResponse>>(redisData);
                    if (distributedCached != null)
                    {
                        _cache.Set(cacheKey, distributedCached, TimeSpan.FromSeconds(30));
                        return distributedCached;
                    }
                }
            }
            catch
            {
                // Non-blocking fallback to SQL if Redis connection transiently drops
            }
        }

        // 3. L3 Database Query
        var doctors = await _context.Doctors
            .AsNoTracking()
            .Where(d => d.DepartmentId == departmentId
                     && d.Status == "Available"
                     && d.User.IsActive
                     && d.Department.IsActive)
            .OrderBy(d => d.User.FullName)
            .Select(d => new PublicDoctorResponse
            {
                Id = d.Id,
                DoctorName = d.User.FullName,
                DepartmentId = d.DepartmentId,
                DepartmentName = d.Department.Name,
                Specialization = d.Specialization,
                RoomNumber = d.RoomNumber,
                Status = d.Status,
                AvgConsultationMinutes = d.AvgConsultationMinutes
            })
            .ToListAsync();

        // 4. Save to L1 & L2
        _cache.Set(cacheKey, doctors, TimeSpan.FromMinutes(1));

        if (_distributedCache != null)
        {
            try
            {
                var serialized = JsonSerializer.Serialize(doctors);
                await _distributedCache.SetStringAsync(cacheKey, serialized, new DistributedCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(3)
                });
            }
            catch
            {
                // Non-blocking
            }
        }

        return doctors;
    }

    /// <summary>
    /// Public slip tracker: Returns privacy-safe wayfinding status only (no phone, full name, vitals, or clinical notes).
    /// </summary>
    public async Task<PublicTokenTrackerResponse?> TrackTokenAsync(string tokenNumber)
    {
        if (string.IsNullOrWhiteSpace(tokenNumber)) return null;

        var (today, tomorrow) = ClinicTime.GetTodayUtcRange();
        var token = await _context.QueueTokens
            .AsNoTracking()
            .Include(t => t.Patient)
            .Include(t => t.Doctor).ThenInclude(d => d.User)
            .Include(t => t.Department).ThenInclude(dept => dept.NursingStations)
            .Include(t => t.TriageAssessment).ThenInclude(ta => ta!.NursingStation)
            .FirstOrDefaultAsync(t => t.TokenNumber == tokenNumber.Trim() && t.BookedAtUtc >= today && t.BookedAtUtc < tomorrow);

        if (token == null) return null;

        var res = MapToPublicResponse(token, token.Patient!, token.Doctor!);

        // Compute dynamic queue wait metrics
        if (token.Status == "Waiting")
        {
            res.PatientsAhead = await _context.QueueTokens
                .AsNoTracking()
                .CountAsync(t => t.DoctorId == token.DoctorId
                              && t.BookedAtUtc >= today
                              && t.BookedAtUtc < tomorrow
                              && (t.Status == "Waiting" || t.Status == "Called")
                              && (t.PriorityScore > token.PriorityScore ||
                                 (t.PriorityScore == token.PriorityScore && t.BookedAtUtc < token.BookedAtUtc)));

            var avgMinutes = token.Doctor?.AvgConsultationMinutes ?? 10;
            res.EstimatedWaitMinutes = res.PatientsAhead * avgMinutes;
        }
        else if (token.Status == "Called")
        {
            res.PatientsAhead = 0;
            res.EstimatedWaitMinutes = 0;
        }

        return res;
    }

    private static PublicTokenTrackerResponse MapToPublicResponse(QueueToken t, Patient p, Doctor d)
    {
        var station = t.TriageAssessment?.NursingStation
            ?? t.Department?.NursingStations?.FirstOrDefault(s => s.IsActive);

        var stationName = station?.StationName ?? "Nursing Triage Desk";
        var stationFloor = station?.LocationFloor ?? t.Department?.LocationFloor ?? "Floor 1";
        var room = d.RoomNumber ?? string.Empty;
        var doctorName = d.User?.FullName ?? string.Empty;

        var formattedRoom = VitalQ.Entities.Common.ClinicalLabelFormatter.FormatRoomLabel(room);
        var formattedDoctor = VitalQ.Entities.Common.ClinicalLabelFormatter.FormatDoctorName(doctorName);

        var nextStepInstruction = t.Status switch
        {
            "Booked" => $"Please report to {stationName} ({stationFloor}) for Vital Signs Intake.",
            "Waiting" => $"Please wait in the lounge outside {formattedRoom} ({stationFloor}).",
            "Called" => $"Please enter {formattedRoom} for your consultation with {formattedDoctor}.",
            "Completed" => "Consultation completed. Thank you for visiting VitalQ.",
            "Cancelled" => "Appointment was cancelled.",
            "Skipped" => $"Missed call. Please report to {stationName} ({stationFloor}) or {formattedRoom} immediately to retain your place.",
            "Expired" => "Consultation slip has expired.",
            _ => $"Please proceed to {stationFloor}."
        };

        int skipCount = t.SkipCount;
        if (skipCount == 0 && !string.IsNullOrEmpty(t.ConsultationNotes))
        {
            if (t.ConsultationNotes.Contains("Call 3 of 3") || t.ConsultationNotes.Contains("Absent after 3 calls")) skipCount = 3;
            else if (t.ConsultationNotes.Contains("Call 2 of 3")) skipCount = 2;
            else if (t.ConsultationNotes.Contains("Call 1 of 3")) skipCount = 1;
        }

        return new PublicTokenTrackerResponse
        {
            Id = t.Id,
            TokenNumber = t.TokenNumber,
            PatientName = PublicTokenTrackerResponse.MaskName(p.FullName),
            DepartmentId = d.DepartmentId,
            DepartmentName = t.Department?.Name ?? string.Empty,
            DepartmentCode = t.Department?.Code ?? string.Empty,
            DoctorId = d.Id,
            DoctorName = doctorName,
            RoomNumber = room,
            Status = t.Status,
            SkipCount = skipCount,
            NursingStationName = stationName,
            LocationFloor = stationFloor,
            NextStepInstruction = nextStepInstruction,
            BookedAtUtc = t.BookedAtUtc,
            CalledAtUtc = t.CalledAtUtc,
            CompletedAtUtc = t.CompletedAtUtc
        };
    }
}
