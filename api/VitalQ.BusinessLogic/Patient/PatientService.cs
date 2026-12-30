using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VitalQ.BusinessLogic.Common;
using VitalQ.BusinessLogic.Interfaces;
using VitalQ.DataAccess;
using VitalQ.Entities.DTOs;
using VitalQ.Entities.Models;

namespace VitalQ.BusinessLogic.Services;

/// <summary>
/// Implements patient portal services: demographics, family profiles, appointment booking, live queue, and visit history.
/// </summary>
public class PatientService : IPatientService
{
    private readonly VitalQDbContext _context;
    private readonly IAuthService _authService;

    public PatientService(VitalQDbContext context, IAuthService authService)
    {
        _context = context;
        _authService = authService;
    }

    #region 1. Demographics & Family Profiles

    /// <summary>
    /// Registers a new patient account using Phone Number + Date of Birth.
    /// If the patient already visited the hospital as a walk-in, merges their existing MRN chart
    /// with this new login instead of creating a split duplicate record.
    /// </summary>
    public async Task<AuthResponse> SelfRegisterAsync(SelfRegisterRequest request)
    {
        ValidateDateOfBirth(request.DateOfBirth);
        var phone = NormalizePhone(request.PhoneNumber);

        // 1. Ensure phone number is not already taken
        var alreadyRegistered = await _context.Users.AnyAsync(u => u.Username == phone);
        if (alreadyRegistered)
        {
            throw new InvalidOperationException("An account with this phone number already exists. Please log in.");
        }

        var dobPassword = request.DateOfBirth.ToString("ddMMyyyy");

        // 2. Create the User identity
        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = phone,
            Password = dobPassword,
            FullName = request.FullName.Trim(),
            PhoneNumber = phone,
            Role = "Patient",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

        // 3. Clinical Merge Check: Link existing nurse walk-in chart if one exists
        var existingWalkInPatient = await _context.Patients
            .FirstOrDefaultAsync(p => p.PhoneNumber == phone 
                                   && p.DateOfBirth == request.DateOfBirth 
                                   && p.UserId == null);

        Patient patient;
        if (existingWalkInPatient != null)
        {
            existingWalkInPatient.UserId = user.Id;
            existingWalkInPatient.FullName = request.FullName.Trim();
            existingWalkInPatient.Gender = NormalizeGender(request.Gender);
            patient = existingWalkInPatient;
        }
        else
        {
            patient = new Patient
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                MedicalRecordNumber = await MrnGenerator.GenerateMrnAsync(_context),
                FullName = request.FullName.Trim(),
                PhoneNumber = phone,
                DateOfBirth = request.DateOfBirth,
                Gender = NormalizeGender(request.Gender),
                CreatedAtUtc = DateTime.UtcNow
            };
            await _context.Patients.AddAsync(patient);
        }

        // 4. Generate centralized JWT session tokens
        var authResponse = _authService.GenerateToken(user);

        await _context.Users.AddAsync(user);
        await SaveChangesWithMrnRetryAsync();

        return authResponse;
    }

    /// <summary>
    /// Adds a child, spouse, or elderly dependent under the logged-in user's account.
    /// </summary>
    public async Task<PatientResponse> AddFamilyMemberAsync(Guid currentUserId, AddFamilyMemberRequest request)
    {
        ValidateDateOfBirth(request.DateOfBirth);

        var parentUser = await _context.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == currentUserId)
            ?? throw new ArgumentException("Parent account not found.");

        var fullNameTrimmed = request.FullName.Trim();

        // Prevent accidental double-submission of the exact same dependent
        var alreadyExists = await _context.Patients.AnyAsync(p =>
            p.PhoneNumber == parentUser.PhoneNumber &&
            p.FullName.ToLower() == fullNameTrimmed.ToLower() &&
            p.DateOfBirth == request.DateOfBirth);

        if (alreadyExists)
        {
            throw new InvalidOperationException($"A family member named '{fullNameTrimmed}' with the same date of birth is already registered.");
        }

        var familyMember = new Patient
        {
            Id = Guid.NewGuid(),
            UserId = null,
            FamilyOwnerUserId = currentUserId,
            MedicalRecordNumber = await MrnGenerator.GenerateMrnAsync(_context),
            FullName = fullNameTrimmed,
            PhoneNumber = parentUser.PhoneNumber,
            DateOfBirth = request.DateOfBirth,
            Gender = NormalizeGender(request.Gender),
            CreatedAtUtc = DateTime.UtcNow
        };

        await _context.Patients.AddAsync(familyMember);
        await SaveChangesWithMrnRetryAsync();

        return MapToResponse(familyMember);
    }

    /// <summary>
    /// Retrieves all family member profiles sharing the user's mobile number.
    /// Uses direct LINQ index seek (<0.1ms).
    /// </summary>
    public async Task<IEnumerable<PatientResponse>> GetMyFamilyMembersAsync(Guid currentUserId)
    {
        var parentPhone = await _context.Users
            .AsNoTracking()
            .Where(u => u.Id == currentUserId)
            .Select(u => u.PhoneNumber)
            .FirstOrDefaultAsync();

        if (string.IsNullOrEmpty(parentPhone))
        {
            return Enumerable.Empty<PatientResponse>();
        }

        return await _context.Patients
            .AsNoTracking()
            .Where(p => p.UserId == currentUserId
                     || p.FamilyOwnerUserId == currentUserId
                     || (p.FamilyOwnerUserId == null && p.PhoneNumber == parentPhone))
            .OrderBy(p => p.CreatedAtUtc)
            .Select(p => new PatientResponse
            {
                Id = p.Id,
                UserId = p.UserId,
                MedicalRecordNumber = p.MedicalRecordNumber,
                FullName = p.FullName,
                PhoneNumber = p.PhoneNumber,
                DateOfBirth = p.DateOfBirth,
                Gender = p.Gender,
                CreatedAtUtc = p.CreatedAtUtc
            })
            .ToListAsync();
    }

    /// <summary>
    /// Retrieves a patient demographic profile by its primary key GUID.
    /// </summary>
    public async Task<PatientResponse?> GetPatientByIdAsync(Guid patientId)
    {
        return await _context.Patients
            .AsNoTracking()
            .Where(p => p.Id == patientId)
            .Select(p => new PatientResponse
            {
                Id = p.Id,
                UserId = p.UserId,
                MedicalRecordNumber = p.MedicalRecordNumber,
                FullName = p.FullName,
                PhoneNumber = p.PhoneNumber,
                DateOfBirth = p.DateOfBirth,
                Gender = p.Gender,
                CreatedAtUtc = p.CreatedAtUtc
            })
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Retrieves the patient profile linked to an authenticated user login account ID.
    /// </summary>
    public async Task<PatientResponse?> GetPatientByUserIdAsync(Guid userId)
    {
        return await _context.Patients
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => new PatientResponse
            {
                Id = p.Id,
                UserId = p.UserId,
                MedicalRecordNumber = p.MedicalRecordNumber,
                FullName = p.FullName,
                PhoneNumber = p.PhoneNumber,
                DateOfBirth = p.DateOfBirth,
                Gender = p.Gender,
                CreatedAtUtc = p.CreatedAtUtc
            })
            .FirstOrDefaultAsync();
    }

    public async Task<bool> CanUserAccessPatientAsync(Guid currentUserId, Guid patientId)
    {
        var user = await _context.Users
            .AsNoTracking()
            .Where(u => u.Id == currentUserId && u.IsActive)
            .Select(u => new { u.Id, u.PhoneNumber, u.Role })
            .FirstOrDefaultAsync();

        if (user == null) return false;
        if (user.Role == "Admin") return true;

        return await _context.Patients
            .AsNoTracking()
            .AnyAsync(p => p.Id == patientId
                        && (p.UserId == user.Id
                            || p.FamilyOwnerUserId == user.Id
                            || (p.FamilyOwnerUserId == null && !string.IsNullOrEmpty(user.PhoneNumber) && p.PhoneNumber == user.PhoneNumber)));
    }

    /// <summary>
    /// Updates patient demographics and cascades phone changes to linked accounts and dependents.
    /// </summary>
    public async Task<PatientResponse> UpdatePatientAsync(Guid patientId, UpdatePatientRequest request)
    {
        ValidateDateOfBirth(request.DateOfBirth);
        var phone = NormalizePhone(request.PhoneNumber);

        var patient = await _context.Patients.FindAsync(patientId)
            ?? throw new KeyNotFoundException($"Patient with ID {patientId} was not found.");

        if (patient.UserId.HasValue)
        {
            var user = await _context.Users.FindAsync(patient.UserId.Value);
            if (user != null)
            {
                if (user.PhoneNumber != phone)
                {
                    var phoneExists = await _context.Users.AnyAsync(u => u.Id != user.Id && u.Username == phone);
                    if (phoneExists)
                    {
                        throw new InvalidOperationException("This phone number is already registered to another user account.");
                    }

                    // Cascade phone update only to explicitly owned dependents (or legacy unlinked dependents)
                    var dependents = await _context.Patients
                        .Where(p => p.Id != patient.Id && p.UserId == null &&
                                    (p.FamilyOwnerUserId == user.Id || (p.FamilyOwnerUserId == null && p.PhoneNumber == user.PhoneNumber)))
                        .ToListAsync();

                    foreach (var dep in dependents)
                    {
                        dep.PhoneNumber = phone;
                    }

                    user.PhoneNumber = phone;
                    user.Username = phone;
                }

                user.FullName = request.FullName.Trim();
                user.Password = request.DateOfBirth.ToString("ddMMyyyy");
            }
        }

        patient.FullName = request.FullName.Trim();
        patient.PhoneNumber = phone;
        patient.DateOfBirth = request.DateOfBirth;
        patient.Gender = NormalizeGender(request.Gender);

        await _context.SaveChangesAsync();
        return MapToResponse(patient);
    }

    #endregion

    #region 2. Appointment Booking & Live Queue Tracking

    /// <summary>
    /// Books an appointment slot online today and generates an atomic, collision-proof token sequence.
    /// </summary>
    public async Task<QueueTokenResponse> BookAppointmentAsync(BookTokenRequest request, Guid currentUserId)
    {
        // 1. Verify patient exists and caller has ownership
        var patient = await _context.Patients
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.PatientId)
            ?? throw new KeyNotFoundException("Patient profile was not found.");

        var user = await _context.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == currentUserId);

        if (user == null || !user.IsActive)
        {
            throw new UnauthorizedAccessException("Account is invalid or inactive.");
        }

        if (user.Role == "Patient")
        {
            bool isAllowed = patient.UserId == currentUserId
                          || patient.FamilyOwnerUserId == currentUserId
                          || (patient.FamilyOwnerUserId == null && patient.PhoneNumber == user.PhoneNumber);
            if (!isAllowed)
            {
                throw new UnauthorizedAccessException("You can only book appointments for yourself or your family dependents.");
            }
        }

        // 2. Verify doctor and department availability
        var doctor = await _context.Doctors
            .AsNoTracking()
            .Include(d => d.Department).ThenInclude(dept => dept.NursingStations)
            .Include(d => d.User)
            .FirstOrDefaultAsync(d => d.Id == request.DoctorId)
            ?? throw new KeyNotFoundException("Doctor was not found.");

        if (!doctor.Department.IsActive)
            throw new InvalidOperationException($"The {doctor.Department.Name} department is currently inactive.");

        if (doctor.User == null || !doctor.User.IsActive)
            throw new InvalidOperationException("This doctor account is currently inactive.");

        if (doctor.Status != "Available")
            throw new InvalidOperationException($"Dr. {doctor.User.FullName} is currently not available ({doctor.Status}).");

        if (doctor.DepartmentId != request.DepartmentId)
            throw new ArgumentException("The doctor does not belong to the selected department.");

        // 3. Sargable date range check for duplicate booking today
        var (today, tomorrow) = ClinicTime.GetTodayUtcRange();

        var alreadyBooked = await _context.QueueTokens
            .AsNoTracking()
            .AnyAsync(t => t.PatientId == patient.Id
                        && t.DoctorId == doctor.Id
                        && t.BookedAtUtc >= today
                        && t.BookedAtUtc < tomorrow
                        && (t.Status == "Booked" || t.Status == "Waiting" || t.Status == "Called" || t.Status == "Skipped"));

        if (alreadyBooked)
        {
            throw new InvalidOperationException($"Patient '{patient.FullName}' already has an active appointment with Dr. {doctor.User.FullName} today.");
        }

        // 4. Generate concurrency-safe atomic sequence token
        var tokenNumber = await TokenGenerator.GenerateAsync(_context, doctor.DepartmentId, doctor.Department.Code);

        // 5. Create QueueToken in "Booked" status (Step 1: Pending Nurse Desk Vitals)
        var queueToken = new QueueToken
        {
            Id = Guid.NewGuid(),
            TokenNumber = tokenNumber,
            PatientId = patient.Id,
            DepartmentId = doctor.DepartmentId,
            DoctorId = doctor.Id,
            Status = "Booked",
            BaseWeight = 0,
            PriorityScore = 0,
            BookedAtUtc = DateTime.UtcNow
        };

        await _context.QueueTokens.AddAsync(queueToken);
        await _context.SaveChangesAsync();

        return MapToTokenResponse(queueToken, patient, doctor);
    }

    /// <summary>
    /// Retrieves all active consultation tokens today for the user and their family dependents.
    /// Calculates live queue position ("patients ahead") for all tokens currently waiting in line.
    /// </summary>
    public async Task<IEnumerable<QueueTokenResponse>> GetMyActiveTokensAsync(Guid currentUserId)
    {
        var (today, tomorrow) = ClinicTime.GetTodayUtcRange();

        var userPhone = await _context.Users
            .AsNoTracking()
            .Where(u => u.Id == currentUserId)
            .Select(u => u.PhoneNumber)
            .FirstOrDefaultAsync();

        if (string.IsNullOrEmpty(userPhone)) return Enumerable.Empty<QueueTokenResponse>();

        var familyPatientIds = await _context.Patients
            .AsNoTracking()
            .Where(p => p.UserId == currentUserId
                     || p.FamilyOwnerUserId == currentUserId
                     || (p.FamilyOwnerUserId == null && p.PhoneNumber == userPhone))
            .Select(p => p.Id)
            .ToListAsync();

        if (!familyPatientIds.Any()) return Enumerable.Empty<QueueTokenResponse>();

        var tokens = await _context.QueueTokens
            .AsNoTracking()
            .Include(t => t.Patient)
            .Include(t => t.Doctor).ThenInclude(d => d.User)
            .Include(t => t.Doctor).ThenInclude(d => d.Department).ThenInclude(dept => dept.NursingStations)
            .Include(t => t.TriageAssessment).ThenInclude(a => a!.NursingStation)
            .Include(t => t.TriageAssessment).ThenInclude(a => a!.NurseUser)
            .Where(t => familyPatientIds.Contains(t.PatientId)
                     && t.BookedAtUtc >= today
                     && t.BookedAtUtc < tomorrow
                     && (t.Status == "Booked" || t.Status == "Waiting" || t.Status == "Called" || t.Status == "Skipped"))
            .OrderBy(t => t.BookedAtUtc)
            .ToListAsync();

        // Batch queue position lookup across all waiting tokens' doctors in a single SQL query (eliminates N+1 COUNT loops)
        var waitingDoctorIds = tokens
            .Where(t => t.Status == "Waiting")
            .Select(t => t.DoctorId)
            .Distinct()
            .ToList();

        var doctorLineEntries = waitingDoctorIds.Count > 0
            ? await _context.QueueTokens
                .AsNoTracking()
                .Where(t => waitingDoctorIds.Contains(t.DoctorId)
                         && t.BookedAtUtc >= today
                         && t.BookedAtUtc < tomorrow
                         && (t.Status == "Waiting" || t.Status == "Called"))
                .Select(t => new { t.DoctorId, t.PriorityScore, t.BookedAtUtc })
                .ToListAsync()
            : new();

        var responseList = new List<QueueTokenResponse>(tokens.Count);
        foreach (var token in tokens)
        {
            var res = MapToTokenResponse(token, token.Patient!, token.Doctor!);
            if (token.Status == "Waiting")
            {
                res.PatientsAhead = doctorLineEntries.Count(x =>
                    x.DoctorId == token.DoctorId &&
                    (x.PriorityScore > token.PriorityScore ||
                     (x.PriorityScore == token.PriorityScore && x.BookedAtUtc < token.BookedAtUtc)));
                var avgMinutes = token.Doctor?.AvgConsultationMinutes ?? 10;
                res.EstimatedWaitMinutes = res.PatientsAhead * avgMinutes;
            }
            responseList.Add(res);
        }

        return responseList;
    }

    /// <summary>
    /// Retrieves today's active consultation slip for a specific patient ID.
    /// </summary>
    public async Task<QueueTokenResponse?> GetPatientActiveTokenAsync(Guid patientId)
    {
        var (today, tomorrow) = ClinicTime.GetTodayUtcRange();

        var token = await _context.QueueTokens
            .AsNoTracking()
            .Include(t => t.Patient)
            .Include(t => t.Doctor).ThenInclude(d => d.User)
            .Include(t => t.Doctor).ThenInclude(d => d.Department).ThenInclude(dept => dept.NursingStations)
            .Include(t => t.TriageAssessment).ThenInclude(a => a!.NursingStation)
            .Include(t => t.TriageAssessment).ThenInclude(a => a!.NurseUser)
            .Where(t => t.PatientId == patientId
                     && t.BookedAtUtc >= today
                     && t.BookedAtUtc < tomorrow
                     && (t.Status == "Booked" || t.Status == "Waiting" || t.Status == "Called" || t.Status == "Skipped"))
            .OrderByDescending(t => t.BookedAtUtc)
            .FirstOrDefaultAsync();

        if (token == null) return null;

        var res = MapToTokenResponse(token, token.Patient!, token.Doctor!);
        await PopulateWaitingPositionAsync(res, token, today, tomorrow);
        return res;
    }

    /// <summary>
    /// Cancels an active consultation token and releases the queue slot.
    /// </summary>
    public async Task<QueueTokenResponse> CancelMyTokenAsync(Guid tokenId, Guid currentUserId, string? reason = null)
    {
        var token = await _context.QueueTokens
            .Include(t => t.Patient)
            .Include(t => t.Doctor).ThenInclude(d => d.User)
            .Include(t => t.Doctor).ThenInclude(d => d.Department).ThenInclude(dept => dept.NursingStations)
            .Include(t => t.TriageAssessment).ThenInclude(a => a!.NursingStation)
            .Include(t => t.TriageAssessment).ThenInclude(a => a!.NurseUser)
            .FirstOrDefaultAsync(t => t.Id == tokenId)
            ?? throw new KeyNotFoundException($"Token with ID {tokenId} was not found.");

        var user = await _context.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == currentUserId)
            ?? throw new UnauthorizedAccessException("User not found.");

        bool isOwner = (token.Patient.UserId == currentUserId)
                    || (token.Patient.FamilyOwnerUserId == currentUserId)
                    || (token.Patient.FamilyOwnerUserId == null && token.Patient.PhoneNumber == user.PhoneNumber)
                    || (user.Role == "Admin");

        if (!isOwner)
        {
            throw new UnauthorizedAccessException("You are not authorized to cancel this token.");
        }

        if (token.Status == "Completed")
        {
            throw new InvalidOperationException("Cannot cancel a consultation that has already been completed.");
        }

        if (token.Status != "Booked" && token.Status != "Waiting")
        {
            throw new InvalidOperationException($"Cannot cancel a token with status '{token.Status}'. Only Booked or Waiting appointments can be cancelled online.");
        }

        token.Status = "Cancelled";
        token.CompletedAtUtc = DateTime.UtcNow;
        token.ConsultationNotes = string.IsNullOrWhiteSpace(reason)
            ? "Cancelled by patient"
            : $"Cancelled by patient: {reason.Trim()}";

        await _context.SaveChangesAsync();

        return MapToTokenResponse(token, token.Patient, token.Doctor);
    }

    #endregion

    #region 3. Consultation & Clinical History

    /// <summary>
    /// Retrieves past outpatient encounters (Completed, Cancelled, Expired, Skipped) for an individual patient.
    /// </summary>
    public async Task<IEnumerable<PatientVisitHistoryDto>> GetPatientVisitHistoryAsync(Guid patientId)
    {
        return await _context.QueueTokens
            .AsNoTracking()
            .Where(t => t.PatientId == patientId && 
                       (t.Status == "Completed" || t.Status == "Cancelled" || t.Status == "Expired" || t.Status == "Skipped"))
            .OrderByDescending(t => t.BookedAtUtc)
            .Select(t => new PatientVisitHistoryDto
            {
                TokenId = t.Id,
                TokenNumber = t.TokenNumber,
                PatientId = t.PatientId,
                PatientName = t.Patient.FullName,
                DoctorName = t.Doctor.User.FullName,
                DepartmentName = t.Doctor.Department.Name,
                Status = t.Status,
                TriageLevel = t.TriageAssessment != null ? t.TriageAssessment.TriageLevel : "Green",
                BookedAtUtc = t.BookedAtUtc,
                TriagedAtUtc = t.TriagedAtUtc,
                CalledAtUtc = t.CalledAtUtc,
                CompletedAtUtc = t.CompletedAtUtc,
                ConsultationNotes = t.ConsultationNotes
            })
            .ToListAsync();
    }

    /// <summary>
    /// BATCH QUERY: Retrieves past visit history (Completed, Cancelled, Expired, Skipped) for all family members in a single SQL query.
    /// 100% thread-safe and eliminates parallel DbContext crashes.
    /// </summary>
    public async Task<IEnumerable<PatientVisitHistoryDto>> GetFamilyVisitHistoryAsync(IEnumerable<Guid> patientIds)
    {
        var idsList = patientIds.ToList();
        if (!idsList.Any()) return Enumerable.Empty<PatientVisitHistoryDto>();

        return await _context.QueueTokens
            .AsNoTracking()
            .Where(t => idsList.Contains(t.PatientId) && 
                       (t.Status == "Completed" || t.Status == "Cancelled" || t.Status == "Expired" || t.Status == "Skipped"))
            .OrderByDescending(t => t.BookedAtUtc)
            .Select(t => new PatientVisitHistoryDto
            {
                TokenId = t.Id,
                TokenNumber = t.TokenNumber,
                PatientId = t.PatientId,
                PatientName = t.Patient.FullName,
                DoctorName = t.Doctor.User.FullName,
                DepartmentName = t.Doctor.Department.Name,
                Status = t.Status,
                TriageLevel = t.TriageAssessment != null ? t.TriageAssessment.TriageLevel : "Green",
                BookedAtUtc = t.BookedAtUtc,
                TriagedAtUtc = t.TriagedAtUtc,
                CalledAtUtc = t.CalledAtUtc,
                CompletedAtUtc = t.CompletedAtUtc,
                ConsultationNotes = t.ConsultationNotes
            })
            .ToListAsync();
    }

    #endregion

    #region 4. Internal Helpers & Safety Guards

    /// <summary>
    /// Saves changes with automatic retry protection in the rare event of an MRN collision.
    /// </summary>
    private async Task SaveChangesWithMrnRetryAsync()
    {
        const int maxAttempts = 3;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await _context.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException) when (attempt < maxAttempts)
            {
                foreach (var entry in _context.ChangeTracker.Entries<Patient>().Where(e => e.State == EntityState.Added))
                {
                    entry.Entity.MedicalRecordNumber = await MrnGenerator.GenerateMrnAsync(_context);
                }
            }
        }
    }

    private static string NormalizePhone(string rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone))
            throw new ArgumentException("Phone number is required.");
        var cleaned = Regex.Replace(rawPhone.Trim(), @"[^\d]", "");
        if (cleaned.Length < 7 || cleaned.Length > 15)
            throw new ArgumentException("Please enter a valid phone number (7 to 15 digits).");
        return cleaned;
    }

    private static string NormalizeGender(string? rawGender)
    {
        var g = rawGender?.Trim().ToLower() ?? "male";
        return g switch
        {
            "female" => "Female",
            "other" => "Other",
            _ => "Male"
        };
    }

    private static void ValidateDateOfBirth(DateOnly dob)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (dob >= today)
            throw new ArgumentException("Date of birth must be in the past.");
        if (dob < today.AddYears(-130))
            throw new ArgumentException("Please provide a valid date of birth.");
    }

    private static PatientResponse MapToResponse(Patient p) => new()
    {
        Id = p.Id,
        UserId = p.UserId,
        MedicalRecordNumber = p.MedicalRecordNumber,
        FullName = p.FullName,
        PhoneNumber = p.PhoneNumber,
        DateOfBirth = p.DateOfBirth,
        Gender = p.Gender,
        CreatedAtUtc = p.CreatedAtUtc
    };

    /// <summary>
    /// Computes live queue position ("patients ahead") and estimated wait time for waiting tokens.
    /// Default values are already 0 on QueueTokenResponse, so only "Waiting" status needs calculation.
    /// </summary>
    private async Task PopulateWaitingPositionAsync(QueueTokenResponse res, QueueToken token, DateTime today, DateTime tomorrow)
    {
        if (token.Status != "Waiting") return;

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

    private static QueueTokenResponse MapToTokenResponse(QueueToken t, Patient p, Doctor d)
    {
        // Resolve Nursing Station from TriageAssessment (if triaged) or from Department
        var station = t.TriageAssessment?.NursingStation 
            ?? d.Department.NursingStations.FirstOrDefault(s => s.IsActive);

        var stationName = station?.StationName ?? "Nursing Triage Desk";
        var stationFloor = station?.LocationFloor ?? d.Department.LocationFloor;
        var room = d.RoomNumber;
        var doctorName = d.User.FullName;

        int skipCount = t.SkipCount;
        if (skipCount == 0 && !string.IsNullOrEmpty(t.ConsultationNotes))
        {
            if (t.ConsultationNotes.Contains("Call 3 of 3") || t.ConsultationNotes.Contains("Absent after 3 calls")) skipCount = 3;
            else if (t.ConsultationNotes.Contains("Call 2 of 3")) skipCount = 2;
            else if (t.ConsultationNotes.Contains("Call 1 of 3")) skipCount = 1;
        }

        // Generate contextual wayfinding instruction based on current queue stage
        var nextStepInstruction = t.Status switch
        {
            "Booked" => $"Please report to {stationName} ({stationFloor}) for Vital Signs Intake.",
            "Waiting" => $"Vitals recorded ({t.TriageAssessment?.TriageLevel ?? "Green"}). Please wait in the lounge outside Room {room} ({stationFloor}).",
            "Called" => $"Please enter Room {room} for your consultation with Dr. {doctorName}.",
            "Completed" => "Consultation completed. Thank you for visiting VitalQ.",
            "Cancelled" => "Appointment was cancelled.",
            "Skipped" => $"Missed call. Please report to {stationName} ({stationFloor}) or Room {room} within 60 minutes to retain your place.",
            "Expired" => "Consultation slip has expired.",
            _ => $"Please proceed to {stationFloor}."
        };

        return new QueueTokenResponse
        {
            Id = t.Id,
            TokenNumber = t.TokenNumber,
            PatientId = p.Id,
            PatientName = p.FullName,
            PatientPhone = p.PhoneNumber,
            DepartmentId = d.DepartmentId,
            DepartmentName = d.Department.Name,
            DepartmentCode = d.Department.Code,
            DoctorId = d.Id,
            DoctorName = doctorName,
            RoomNumber = room,
            Status = t.Status,
            PriorityScore = t.PriorityScore,
            BaseWeight = t.BaseWeight,
            TriageLevel = t.TriageAssessment?.TriageLevel,
            SpO2 = t.TriageAssessment != null && t.TriageAssessment.SpO2 > 0 ? t.TriageAssessment.SpO2 : null,
            SystolicBp = t.TriageAssessment != null && t.TriageAssessment.SystolicBp > 0 ? t.TriageAssessment.SystolicBp : null,
            DiastolicBp = t.TriageAssessment != null && t.TriageAssessment.DiastolicBp > 0 ? t.TriageAssessment.DiastolicBp : null,
            HeartRate = t.TriageAssessment != null && t.TriageAssessment.HeartRate > 0 ? t.TriageAssessment.HeartRate : null,
            Temperature = t.TriageAssessment != null && t.TriageAssessment.Temperature > 0 ? t.TriageAssessment.Temperature : null,
            PainScale = t.TriageAssessment?.PainScale,
            NurseNotes = t.TriageAssessment?.NurseNotes,
            NurseName = t.TriageAssessment?.NurseUser?.FullName,
            IsManualOverride = t.TriageAssessment?.IsManualOverride ?? false,
            OverrideTriageLevel = t.TriageAssessment?.IsManualOverride == true ? t.TriageAssessment.TriageLevel : null,
            OverrideReason = t.TriageAssessment?.OverrideReason,
            SkipCount = skipCount,
            BookedAtUtc = t.BookedAtUtc,
            TriagedAtUtc = t.TriagedAtUtc,
            CalledAtUtc = t.CalledAtUtc,
            SkippedAtUtc = t.SkippedAtUtc,
            CompletedAtUtc = t.CompletedAtUtc,
            ConsultationNotes = t.ConsultationNotes,
            RowVersion = t.RowVersion ?? Array.Empty<byte>(),
            NursingStationId = station?.Id,
            NursingStationName = stationName,
            LocationFloor = stationFloor,
            NextStepInstruction = nextStepInstruction
        };
    }

    #endregion
}
