using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VitalQ.BusinessLogic.Interfaces;
using VitalQ.DataAccess;
using VitalQ.Entities.DTOs;
using VitalQ.Entities.Models;

namespace VitalQ.BusinessLogic.Services;

/// <summary>
/// Implements administrative workflows: staff accounts, doctors, departments, nursing stations, and patient directory.
/// </summary>
public class AdminService : IAdminService
{
    private readonly VitalQDbContext _context;
    private readonly IMemoryCache? _cache;
    private readonly IDistributedCache? _distributedCache;

    public AdminService(VitalQDbContext context, IMemoryCache? cache = null, IDistributedCache? distributedCache = null)
    {
        _context = context;
        _cache = cache;
        _distributedCache = distributedCache;
    }

    private async Task RevokeActiveSessionSafeAsync(Guid userId)
    {
        if (_distributedCache == null) return;
        try
        {
            await _distributedCache.SetStringAsync(
                AuthService.GetActiveSessionCacheKey(userId),
                AuthService.RevokedSessionMarker,
                new DistributedCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1)
                });
        }
        catch
        {
            // Non-blocking cleanup
        }
    }

    private async Task InvalidateDoctorCacheAsync(params Guid[] departmentIds)
    {
        foreach (var deptId in departmentIds.Distinct())
        {
            var key = $"AvailableDoctors_{deptId}";
            _cache?.Remove(key);
            if (_distributedCache != null)
            {
                try { await _distributedCache.RemoveAsync(key); } catch { /* Non-blocking */ }
            }
        }
    }

    #region 0. Dashboard Stats & Analytics

    /// <summary>
    /// Computes aggregated KPI metrics for the Admin Dashboard overview in a single fast database round-trip.
    /// Executes sequential EF Core CountAsync queries without materializing any entity models into memory.
    /// </summary>
    public async Task<AdminDashboardStatsResponse> GetDashboardStatsAsync()
    {
        var totalDoctors = await _context.Doctors.CountAsync();
        var availableDoctors = await _context.Doctors.CountAsync(d => d.Status == "Available");
        var totalStaff = await _context.Users.CountAsync(u => u.Role == "Admin" || u.Role == "Nurse");
        var totalPatients = await _context.Patients.CountAsync();
        var totalDepartments = await _context.Departments.CountAsync();
        var totalNursingStations = await _context.NursingStations.CountAsync();

        return new AdminDashboardStatsResponse
        {
            TotalDoctors = totalDoctors,
            AvailableDoctors = availableDoctors,
            TotalStaff = totalStaff,
            TotalPatients = totalPatients,
            TotalDepartments = totalDepartments,
            TotalNursingStations = totalNursingStations
        };
    }

    #endregion

    #region 1. Staff & Admin Account Management

    /// <summary>
    /// Creates an Admin or Nurse staff user account with plain text password as requested.
    /// </summary>
    public async Task<StaffUserResponse> CreateAdminUserAsync(CreateUserRequest request)
    {
        var usernameExists = await _context.Users.AnyAsync(u => u.Username == request.Username);
        if (usernameExists)
        {
            throw new InvalidOperationException($"Username '{request.Username}' is already in use.");
        }

        var phoneExists = await _context.Users.AnyAsync(u => u.PhoneNumber == request.PhoneNumber);
        if (phoneExists)
        {
            throw new InvalidOperationException($"Phone number '{request.PhoneNumber}' is already in use.");
        }

        var assignedRole = string.IsNullOrWhiteSpace(request.Role) ? "Admin" : request.Role.Trim();
        if (assignedRole != "Admin" && assignedRole != "Nurse")
        {
            throw new ArgumentException("Staff role must be either 'Admin' or 'Nurse'.");
        }
        string? stationName = null;

        if (assignedRole == "Nurse")
        {
            if (!request.NursingStationId.HasValue || request.NursingStationId.Value == Guid.Empty)
            {
                throw new ArgumentException("A clinical Nursing Station must be assigned when registering a Nurse.");
            }

            var station = await _context.NursingStations
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == request.NursingStationId.Value && s.IsActive);

            if (station == null)
            {
                throw new ArgumentException("The selected Nursing Station does not exist or is inactive.");
            }
            stationName = station.StationName;
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = request.Username,
            Password = request.Password, // Plain password as requested
            FullName = request.FullName,
            PhoneNumber = request.PhoneNumber,
            Role = assignedRole,
            NursingStationId = assignedRole == "Nurse" ? request.NursingStationId : null,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

        await _context.Users.AddAsync(user);
        await _context.SaveChangesAsync();

        return new StaffUserResponse
        {
            Id = user.Id,
            Username = user.Username,
            Password = user.Password,
            FullName = user.FullName,
            PhoneNumber = user.PhoneNumber,
            Role = user.Role,
            NursingStationId = user.NursingStationId,
            NursingStationName = stationName,
            IsActive = user.IsActive,
            CreatedAtUtc = user.CreatedAtUtc
        };
    }

    public async Task<IEnumerable<StaffUserResponse>> GetAllStaffUsersAsync()
    {
        return await _context.Users
            .AsNoTracking()
            .Include(u => u.NursingStation)
            .Where(u => u.Role == "Admin" || u.Role == "Nurse")
            .OrderBy(u => u.FullName)
            .Select(u => new StaffUserResponse
            {
                Id = u.Id,
                Username = u.Username,
                Password = u.Password,
                FullName = u.FullName,
                PhoneNumber = u.PhoneNumber,
                Role = u.Role,
                NursingStationId = u.NursingStationId,
                NursingStationName = u.NursingStation != null ? u.NursingStation.StationName : null,
                IsActive = u.IsActive,
                CreatedAtUtc = u.CreatedAtUtc
            })
            .ToListAsync();
    }

    public async Task<StaffUserResponse> UpdateUserAsync(Guid id, UpdateUserRequest request, Guid? callerUserId = null)
    {
        var user = await _context.Users
            .Include(u => u.NursingStation)
            .FirstOrDefaultAsync(u => u.Id == id);

        if (user == null)
        {
            throw new KeyNotFoundException($"User with ID '{id}' not found.");
        }

        if (user.Role != "Admin" && user.Role != "Nurse")
        {
            throw new ArgumentException("Only Admin and Nurse staff accounts can be managed from this endpoint.");
        }

        var effectiveRole = !string.IsNullOrWhiteSpace(request.Role) ? request.Role.Trim() : user.Role;
        if (effectiveRole != "Admin" && effectiveRole != "Nurse")
        {
            throw new ArgumentException("Staff role must be either 'Admin' or 'Nurse'.");
        }

        if (callerUserId.HasValue && callerUserId.Value == id)
        {
            if (!request.IsActive)
            {
                throw new InvalidOperationException("You cannot suspend your own administrator account.");
            }
            if (effectiveRole != "Admin")
            {
                throw new InvalidOperationException("You cannot demote your own administrator account.");
            }
        }

        var removingActiveAdmin = user.Role == "Admin" && user.IsActive && (!request.IsActive || effectiveRole != "Admin");
        if (removingActiveAdmin)
        {
            var activeAdminCount = await _context.Users.CountAsync(u => u.Role == "Admin" && u.IsActive);
            if (activeAdminCount <= 1)
            {
                throw new InvalidOperationException("Cannot disable or demote the last active Administrator account.");
            }
        }

        var roleChanged = !string.Equals(user.Role, effectiveRole, StringComparison.Ordinal);
        var deactivated = user.IsActive && !request.IsActive;
        var passwordChanged = false;

        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            var trimmedPassword = request.Password.Trim();
            if (trimmedPassword.Length < 6)
            {
                throw new ArgumentException("Password must be at least 6 characters long.");
            }
            passwordChanged = !string.Equals(user.Password, trimmedPassword, StringComparison.Ordinal);
            user.Password = trimmedPassword;
        }

        user.FullName = request.FullName.Trim();
        user.PhoneNumber = request.PhoneNumber.Trim();
        user.Role = effectiveRole;
        user.IsActive = request.IsActive;

        string? stationName = user.NursingStation?.StationName;
        if (effectiveRole == "Nurse")
        {
            var targetStationId = (request.NursingStationId.HasValue && request.NursingStationId.Value != Guid.Empty)
                ? request.NursingStationId
                : user.NursingStationId;

            if (!targetStationId.HasValue || targetStationId.Value == Guid.Empty)
            {
                throw new ArgumentException("A clinical Nursing Station must be assigned to a Nurse.");
            }

            var station = await _context.NursingStations
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == targetStationId.Value && s.IsActive);

            if (station == null)
            {
                throw new ArgumentException("The selected Nursing Station does not exist or is inactive.");
            }
            user.NursingStationId = station.Id;
            stationName = station.StationName;
        }
        else
        {
            user.NursingStationId = null;
            stationName = null;
        }

        if (deactivated || roleChanged || passwordChanged)
        {
            user.RefreshToken = null;
            user.RefreshTokenExpiryTime = null;
        }

        await _context.SaveChangesAsync();

        if (deactivated || roleChanged || passwordChanged)
        {
            await RevokeActiveSessionSafeAsync(user.Id);
        }

        return new StaffUserResponse
        {
            Id = user.Id,
            Username = user.Username,
            Password = user.Password,
            FullName = user.FullName,
            PhoneNumber = user.PhoneNumber,
            Role = user.Role,
            NursingStationId = user.NursingStationId,
            NursingStationName = stationName,
            IsActive = user.IsActive,
            CreatedAtUtc = user.CreatedAtUtc
        };
    }

    #endregion

    #region 2. Doctor Roster & Practice Profile

    /// <summary>
    /// Creates both a User account and a Doctor profile row.
    /// Stores the password in plain text as requested.
    /// Uses zero-tracking Department check for optimal memory management.
    /// </summary>
    public async Task<DoctorResponse> CreateDoctorAsync(CreateDoctorRequest request)
    {
        // 1. Zero-tracking check that the requested Department exists
        var department = await _context.Departments
            .AsNoTracking()
            .Select(d => new { d.Id, d.Name })
            .FirstOrDefaultAsync(d => d.Id == request.DepartmentId);

        if (department == null)
        {
            throw new ArgumentException($"Department with ID '{request.DepartmentId}' does not exist.");
        }

        // 2. Ensure Username is not already taken
        var usernameExists = await _context.Users.AnyAsync(u => u.Username == request.Username);
        if (usernameExists)
        {
            throw new InvalidOperationException($"Username '{request.Username}' is already in use.");
        }

        // 3. Ensure Phone Number is not already taken
        var phoneExists = await _context.Users.AnyAsync(u => u.PhoneNumber == request.PhoneNumber);
        if (phoneExists)
        {
            throw new InvalidOperationException($"Phone number '{request.PhoneNumber}' is already in use.");
        }

        // 4. Create the User account (Role = 'Doctor', plain text password)
        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = request.Username,
            Password = request.Password, // Plain password directly as requested
            FullName = request.FullName,
            PhoneNumber = request.PhoneNumber,
            Role = "Doctor",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

        // 5. Create the Doctor profile linked to the User and Department
        var doctor = new Doctor
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            DepartmentId = department.Id,
            Specialization = request.Specialization,
            RoomNumber = request.RoomNumber,
            Status = "Available",
            AvgConsultationMinutes = request.AvgConsultationMinutes,
            CreatedAtUtc = DateTime.UtcNow
        };

        await _context.Users.AddAsync(user);
        await _context.Doctors.AddAsync(doctor);
        await _context.SaveChangesAsync();
        await InvalidateDoctorCacheAsync(department.Id);

        return new DoctorResponse
        {
            Id = doctor.Id,
            UserId = user.Id,
            DoctorName = user.FullName,
            Username = user.Username,
            Password = user.Password,
            PhoneNumber = user.PhoneNumber,
            DepartmentId = department.Id,
            DepartmentName = department.Name,
            Specialization = doctor.Specialization,
            RoomNumber = doctor.RoomNumber,
            Status = doctor.Status,
            AvgConsultationMinutes = doctor.AvgConsultationMinutes,
            CreatedAtUtc = doctor.CreatedAtUtc
        };
    }

    public async Task<IEnumerable<DoctorResponse>> GetAllDoctorsAsync()
    {
        return await _context.Doctors
            .AsNoTracking()
            .Select(d => new DoctorResponse
            {
                Id = d.Id,
                UserId = d.UserId,
                DoctorName = d.User.FullName,
                Username = d.User.Username,
                Password = d.User.Password,
                PhoneNumber = d.User.PhoneNumber,
                DepartmentId = d.DepartmentId,
                DepartmentName = d.Department.Name,
                Specialization = d.Specialization,
                RoomNumber = d.RoomNumber,
                Status = d.Status,
                AvgConsultationMinutes = d.AvgConsultationMinutes,
                CreatedAtUtc = d.CreatedAtUtc
            })
            .ToListAsync();
    }

    public async Task<DoctorResponse> UpdateDoctorAsync(Guid doctorId, UpdateDoctorRequest request)
    {
        var doctor = await _context.Doctors
            .Include(d => d.User)
            .Include(d => d.Department)
            .FirstOrDefaultAsync(d => d.Id == doctorId);

        if (doctor == null)
        {
            throw new KeyNotFoundException($"Doctor with ID '{doctorId}' not found.");
        }

        // 1. Zero-tracking check that requested department exists
        var department = await _context.Departments
            .AsNoTracking()
            .Select(d => new { d.Id, d.Name })
            .FirstOrDefaultAsync(d => d.Id == request.DepartmentId);

        if (department == null)
        {
            throw new ArgumentException($"Department with ID '{request.DepartmentId}' does not exist.");
        }

        // 2. Update User details if provided
        if (!string.IsNullOrWhiteSpace(request.FullName))
        {
            doctor.User.FullName = request.FullName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.PhoneNumber))
        {
            doctor.User.PhoneNumber = request.PhoneNumber.Trim();
        }

        var passwordChanged = false;
        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            var trimmedPassword = request.Password.Trim();
            if (trimmedPassword.Length < 6)
            {
                throw new ArgumentException("Password must be at least 6 characters long.");
            }
            passwordChanged = !string.Equals(doctor.User.Password, trimmedPassword, StringComparison.Ordinal);
            doctor.User.Password = trimmedPassword;
            if (passwordChanged)
            {
                doctor.User.RefreshToken = null;
                doctor.User.RefreshTokenExpiryTime = null;
            }
        }

        // 3. Update Doctor profile details
        var oldDepartmentId = doctor.DepartmentId;
        doctor.DepartmentId = request.DepartmentId;
        doctor.Specialization = request.Specialization.Trim();
        doctor.RoomNumber = request.RoomNumber.Trim();
        doctor.Status = request.Status;
        doctor.AvgConsultationMinutes = request.AvgConsultationMinutes;

        await _context.SaveChangesAsync();
        await InvalidateDoctorCacheAsync(oldDepartmentId, request.DepartmentId);
        if (passwordChanged)
        {
            await RevokeActiveSessionSafeAsync(doctor.UserId);
        }

        return new DoctorResponse
        {
            Id = doctor.Id,
            UserId = doctor.UserId,
            DoctorName = doctor.User.FullName,
            Username = doctor.User.Username,
            Password = doctor.User.Password,
            PhoneNumber = doctor.User.PhoneNumber,
            DepartmentId = department.Id,
            DepartmentName = department.Name,
            Specialization = doctor.Specialization,
            RoomNumber = doctor.RoomNumber,
            Status = doctor.Status,
            AvgConsultationMinutes = doctor.AvgConsultationMinutes,
            CreatedAtUtc = doctor.CreatedAtUtc
        };
    }

    public async Task<DoctorResponse> UpdateDoctorStatusAsync(Guid doctorId, UpdateDoctorStatusRequest request)
    {
        var validStatuses = new[] { "Available", "Busy", "OnLeave" };
        if (!validStatuses.Contains(request.Status))
        {
            throw new ArgumentException($"Invalid doctor status '{request.Status}'. Allowed values: Available, Busy, OnLeave.");
        }

        var doctor = await _context.Doctors
            .Include(d => d.User)
            .Include(d => d.Department)
            .FirstOrDefaultAsync(d => d.Id == doctorId);

        if (doctor == null)
        {
            throw new KeyNotFoundException($"Doctor with ID '{doctorId}' not found.");
        }

        doctor.Status = request.Status;
        await _context.SaveChangesAsync();
        var adminDocCacheKey = $"AvailableDoctors_{doctor.DepartmentId}";
        _cache?.Remove(adminDocCacheKey);
        if (_distributedCache != null)
        {
            try { await _distributedCache.RemoveAsync(adminDocCacheKey); } catch { /* Non-blocking */ }
        }

        return new DoctorResponse
        {
            Id = doctor.Id,
            UserId = doctor.UserId,
            DoctorName = doctor.User.FullName,
            Username = doctor.User.Username,
            Password = doctor.User.Password,
            PhoneNumber = doctor.User.PhoneNumber,
            DepartmentId = doctor.DepartmentId,
            DepartmentName = doctor.Department.Name,
            Specialization = doctor.Specialization,
            RoomNumber = doctor.RoomNumber,
            Status = doctor.Status,
            AvgConsultationMinutes = doctor.AvgConsultationMinutes,
            CreatedAtUtc = doctor.CreatedAtUtc
        };
    }

    #endregion

    #region 3. Clinical Department Management

    public async Task<DepartmentResponse> CreateDepartmentAsync(CreateDepartmentRequest request)
    {
        var codeUpper = request.Code.Trim().ToUpper();

        // 1. Ensure Department Code is unique
        var codeExists = await _context.Departments.AnyAsync(d => d.Code == codeUpper);
        if (codeExists)
        {
            throw new InvalidOperationException($"Department code '{codeUpper}' is already in use.");
        }

        // 2. Create the department (LastTokenNumber initialized to 0)
        var department = new Department
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Code = codeUpper,
            LocationFloor = request.LocationFloor.Trim(),
            LastTokenNumber = 0,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

        await _context.Departments.AddAsync(department);
        await _context.SaveChangesAsync();
        _cache?.Remove("ActiveDepartments");
        if (_distributedCache != null)
        {
            try { await _distributedCache.RemoveAsync("ActiveDepartments"); } catch { /* Non-blocking */ }
        }

        return new DepartmentResponse
        {
            Id = department.Id,
            Name = department.Name,
            Code = department.Code,
            LocationFloor = department.LocationFloor,
            LastTokenNumber = department.LastTokenNumber,
            IsActive = department.IsActive,
            CreatedAtUtc = department.CreatedAtUtc
        };
    }

    public async Task<IEnumerable<DepartmentResponse>> GetAllDepartmentsAsync()
    {
        return await _context.Departments
            .AsNoTracking()
            .OrderBy(d => d.Name)
            .Select(d => new DepartmentResponse
            {
                Id = d.Id,
                Name = d.Name,
                Code = d.Code,
                LocationFloor = d.LocationFloor,
                LastTokenNumber = d.LastTokenNumber,
                IsActive = d.IsActive,
                CreatedAtUtc = d.CreatedAtUtc
            })
            .ToListAsync();
    }

    public async Task<DepartmentResponse> UpdateDepartmentAsync(Guid id, UpdateDepartmentRequest request)
    {
        var department = await _context.Departments.FindAsync(id);
        if (department == null)
        {
            throw new KeyNotFoundException($"Department with ID '{id}' not found.");
        }

        department.Name = request.Name.Trim();
        department.LocationFloor = request.LocationFloor.Trim();
        department.IsActive = request.IsActive;

        await _context.SaveChangesAsync();
        _cache?.Remove("ActiveDepartments");
        if (_distributedCache != null)
        {
            try { await _distributedCache.RemoveAsync("ActiveDepartments"); } catch { /* Non-blocking */ }
        }
        await InvalidateDoctorCacheAsync(id);

        return new DepartmentResponse
        {
            Id = department.Id,
            Name = department.Name,
            Code = department.Code,
            LocationFloor = department.LocationFloor,
            LastTokenNumber = department.LastTokenNumber,
            IsActive = department.IsActive,
            CreatedAtUtc = department.CreatedAtUtc
        };
    }

    #endregion

    #region 4. Nursing Station Management

    public async Task<NursingStationResponse> CreateNursingStationAsync(CreateNursingStationRequest request)
    {
        string? departmentName = null;

        // 1. Zero-tracking check that Department exists if supplied
        if (request.DepartmentId.HasValue)
        {
            var dept = await _context.Departments
                .AsNoTracking()
                .Select(d => new { d.Id, d.Name })
                .FirstOrDefaultAsync(d => d.Id == request.DepartmentId.Value);

            if (dept == null)
            {
                throw new ArgumentException($"Department with ID '{request.DepartmentId.Value}' does not exist.");
            }
            departmentName = dept.Name;
        }

        // 2. Create the Nursing Station
        var station = new NursingStation
        {
            Id = Guid.NewGuid(),
            StationName = request.StationName.Trim(),
            DepartmentId = request.DepartmentId,
            LocationFloor = request.LocationFloor.Trim(),
            IsActive = true
        };

        await _context.NursingStations.AddAsync(station);
        await _context.SaveChangesAsync();

        return new NursingStationResponse
        {
            Id = station.Id,
            StationName = station.StationName,
            DepartmentId = station.DepartmentId,
            DepartmentName = departmentName,
            LocationFloor = station.LocationFloor,
            IsActive = station.IsActive
        };
    }

    public async Task<IEnumerable<NursingStationResponse>> GetAllNursingStationsAsync(Guid? departmentId = null)
    {
        var query = _context.NursingStations
            .AsNoTracking()
            .AsQueryable();

        if (departmentId.HasValue)
        {
            query = query.Where(s => s.DepartmentId == departmentId.Value);
        }

        return await query
            .OrderBy(s => s.LocationFloor)
            .ThenBy(s => s.StationName)
            .Select(s => new NursingStationResponse
            {
                Id = s.Id,
                StationName = s.StationName,
                DepartmentId = s.DepartmentId,
                DepartmentName = s.Department != null ? s.Department.Name : null,
                LocationFloor = s.LocationFloor,
                IsActive = s.IsActive
            })
            .ToListAsync();
    }

    public async Task<NursingStationResponse> UpdateNursingStationAsync(Guid id, UpdateNursingStationRequest request)
    {
        var station = await _context.NursingStations
            .Include(s => s.Department)
            .FirstOrDefaultAsync(s => s.Id == id);

        if (station == null)
        {
            throw new KeyNotFoundException($"Nursing station with ID '{id}' not found.");
        }

        string? departmentName = null;
        if (request.DepartmentId.HasValue)
        {
            var dept = await _context.Departments
                .AsNoTracking()
                .Select(d => new { d.Id, d.Name })
                .FirstOrDefaultAsync(d => d.Id == request.DepartmentId.Value);

            if (dept == null)
            {
                throw new ArgumentException($"Department with ID '{request.DepartmentId.Value}' does not exist.");
            }
            departmentName = dept.Name;
        }

        station.StationName = request.StationName.Trim();
        station.DepartmentId = request.DepartmentId;
        station.LocationFloor = request.LocationFloor.Trim();
        station.IsActive = request.IsActive;

        await _context.SaveChangesAsync();

        return new NursingStationResponse
        {
            Id = station.Id,
            StationName = station.StationName,
            DepartmentId = station.DepartmentId,
            DepartmentName = departmentName ?? station.Department?.Name,
            LocationFloor = station.LocationFloor,
            IsActive = station.IsActive
        };
    }

    #endregion

    #region 5. Patient Directory & Clinical Lookup

    /// <summary>
    /// Searches patients using B-Tree index-routed predicates.
    /// Limited strictly to 50 records to prevent memory exhaustion on large datasets.
    /// </summary>
    public async Task<IEnumerable<PatientDetailResponse>> GetPatientDirectoryAsync(string? search = null)
    {
        var query = _context.Patients
            .AsNoTracking()
            .AsQueryable();

        // 1. Smart Multi-Predicate Search (MRN, Phone, or Name)
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var mrnClean = Regex.Replace(term, @"^mrn[\s\-_]*", "", RegexOptions.IgnoreCase).Trim();

            // A. MRN Search (e.g. "MRN-261005-7A3F", "mrn - 444g", "mrn 444g")
            if (term.StartsWith("MRN", StringComparison.OrdinalIgnoreCase))
            {
                if (mrnClean.Length < 2)
                {
                    return Enumerable.Empty<PatientDetailResponse>();
                }
                query = query.Where(p => p.MedicalRecordNumber.StartsWith(term)
                                      || p.MedicalRecordNumber.Contains(mrnClean));
            }
            // B. Phone Number or Last Digits Search (e.g. "9876543210" or "0005")
            else if (term.All(char.IsDigit))
            {
                query = query.Where(p => p.PhoneNumber.StartsWith(term)
                                      || p.MedicalRecordNumber.Contains(term));
            }
            // C. Patient Name or Alphanumeric MRN Code (e.g. "Sarah", "444g", "7A3F")
            else
            {
                query = query.Where(p => (!string.IsNullOrEmpty(mrnClean) && p.MedicalRecordNumber.Contains(mrnClean))
                                      || p.FullName.StartsWith(term)
                                      || p.FullName.Contains(term));
            }
        }

        // 2. Limit strictly to 50 recent records for optimal performance
        return await query
            .OrderByDescending(p => p.CreatedAtUtc)
            .Take(50)
            .Select(p => new PatientDetailResponse
            {
                Id = p.Id,
                MedicalRecordNumber = p.MedicalRecordNumber,
                FullName = p.FullName,
                PhoneNumber = p.PhoneNumber,
                DateOfBirth = p.DateOfBirth,
                Gender = p.Gender,
                IsRegisteredAppUser = p.UserId.HasValue,
                CreatedAtUtc = p.CreatedAtUtc,
                TotalCompletedBookings = p.QueueTokens.Count(t => t.Status == "Completed"),
                Visits = new List<PatientVisitHistoryDto>()
            })
            .ToListAsync();
    }

    public async Task<PatientDetailResponse?> GetPatientDetailsByIdAsync(Guid patientId)
    {
        return await _context.Patients
            .AsNoTracking()
            .Where(p => p.Id == patientId)
            .Select(p => new PatientDetailResponse
            {
                Id = p.Id,
                MedicalRecordNumber = p.MedicalRecordNumber,
                FullName = p.FullName,
                PhoneNumber = p.PhoneNumber,
                DateOfBirth = p.DateOfBirth,
                Gender = p.Gender,
                IsRegisteredAppUser = p.UserId.HasValue,
                CreatedAtUtc = p.CreatedAtUtc,
                TotalCompletedBookings = p.QueueTokens.Count(t => t.Status == "Completed"),
                Visits = p.QueueTokens
                    .OrderByDescending(t => t.BookedAtUtc)
                    .Select(t => new PatientVisitHistoryDto
                    {
                        TokenId = t.Id,
                        TokenNumber = t.TokenNumber,
                        PatientId = t.PatientId,
                        PatientName = p.FullName,
                        DepartmentName = t.Department.Name,
                        DoctorName = t.Doctor.User.FullName,
                        Status = t.Status,
                        TriageLevel = t.TriageAssessment != null ? t.TriageAssessment.TriageLevel : null,
                        BookedAtUtc = t.BookedAtUtc,
                        TriagedAtUtc = t.TriagedAtUtc,
                        CalledAtUtc = t.CalledAtUtc,
                        CompletedAtUtc = t.CompletedAtUtc,
                        ConsultationNotes = t.ConsultationNotes
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync();
    }

    #endregion
}
