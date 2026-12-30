using VitalQ.Entities.Common;
namespace VitalQ.Entities.DTOs;

/// <summary>
/// Minimal public department directory payload (excludes internal token sequence counter).
/// </summary>
public class PublicDepartmentResponse
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string LocationFloor { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

/// <summary>
/// Minimal public doctor directory payload (excludes username, password, and personal phone number).
/// </summary>
public class PublicDoctorResponse
{
    public Guid Id { get; set; }
    public string DoctorName { get; set; } = string.Empty;
    public Guid DepartmentId { get; set; }
    public string DepartmentName { get; set; } = string.Empty;
    public string Specialization { get; set; } = string.Empty;
    public string RoomNumber { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int AvgConsultationMinutes { get; set; }
}

/// <summary>
/// Privacy-safe public token tracker and SignalR patient-channel payload.
/// Excludes full patient name, phone number, patient ID, clinical vitals, nurse notes, and doctor consultation notes.
/// </summary>
public class PublicTokenTrackerResponse
{
    public Guid Id { get; set; }
    public string TokenNumber { get; set; } = string.Empty;
    public string PatientName { get; set; } = string.Empty;
    public Guid DepartmentId { get; set; }
    public string DepartmentName { get; set; } = string.Empty;
    public string DepartmentCode { get; set; } = string.Empty;
    public Guid DoctorId { get; set; }
    public string DoctorName { get; set; } = string.Empty;
    public string RoomNumber { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int PatientsAhead { get; set; }
    public int EstimatedWaitMinutes { get; set; }
    public int SkipCount { get; set; }
    public string? NursingStationName { get; set; }
    public string? LocationFloor { get; set; }
    public string? NextStepInstruction { get; set; }
    public DateTime BookedAtUtc { get; set; }
    public DateTime? CalledAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }

    /// <summary>
    /// Masks patient names for public wayfinding screens (e.g. "John Doe" -> "J*** D***").
    /// </summary>
    public static string MaskName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return "Patient";

        var parts = fullName
            .Trim()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return string.Join(' ', parts.Select(part =>
            part.Length <= 1 ? $"{part}*" : $"{char.ToUpperInvariant(part[0])}***"));
    }

    public static PublicTokenTrackerResponse FromQueueToken(QueueTokenResponse token)
    {
        var formattedRoom = ClinicalLabelFormatter.FormatRoomLabel(token.RoomNumber);
        var formattedDoctor = ClinicalLabelFormatter.FormatDoctorName(token.DoctorName);

        var safeNextStep = token.Status switch
        {
            "Waiting" => $"Please wait in the lounge outside {formattedRoom} ({token.LocationFloor ?? "OPD"}).",
            "Called" => $"Please enter {formattedRoom} for your consultation with {formattedDoctor}.",
            "Booked" => token.NextStepInstruction,
            "Skipped" => token.NextStepInstruction,
            "Completed" => "Consultation completed. Thank you for visiting VitalQ.",
            "Cancelled" => "Appointment was cancelled.",
            "Expired" => "Consultation slip has expired.",
            _ => token.NextStepInstruction
        };

        return new PublicTokenTrackerResponse
        {
            Id = token.Id,
            TokenNumber = token.TokenNumber,
            PatientName = MaskName(token.PatientName),
            DepartmentId = token.DepartmentId,
            DepartmentName = token.DepartmentName,
            DepartmentCode = token.DepartmentCode,
            DoctorId = token.DoctorId,
            DoctorName = token.DoctorName,
            RoomNumber = token.RoomNumber,
            Status = token.Status,
            PatientsAhead = token.PatientsAhead,
            EstimatedWaitMinutes = token.EstimatedWaitMinutes,
            SkipCount = token.SkipCount,
            NursingStationName = token.NursingStationName,
            LocationFloor = token.LocationFloor,
            NextStepInstruction = safeNextStep,
            BookedAtUtc = token.BookedAtUtc,
            CalledAtUtc = token.CalledAtUtc,
            CompletedAtUtc = token.CompletedAtUtc
        };
    }
}
