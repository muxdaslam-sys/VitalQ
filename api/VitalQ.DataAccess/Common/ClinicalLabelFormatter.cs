namespace VitalQ.Entities.Common;

/// <summary>
/// Shared display-label formatters preventing duplicate prefixes ("Room Room", "Dr. Dr.").
/// </summary>
public static class ClinicalLabelFormatter
{
    public static string FormatRoomLabel(string? room)
    {
        var trimmed = (room ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return "Consultation Room";
        return trimmed.StartsWith("Room ", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"Room {trimmed}";
    }

    public static string FormatDoctorName(string? name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return "Doctor";
        return trimmed.StartsWith("Dr.", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("Dr ", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"Dr. {trimmed}";
    }
}
