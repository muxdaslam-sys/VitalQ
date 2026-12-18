/**
 * Shared clinical formatting and UTC timestamp helpers across Nurse & Doctor UI.
 */

export function formatDoctorName(name?: string | null): string {
  const trimmed = (name ?? '').trim();
  if (!trimmed) return 'Assigned Physician';
  return /^dr\.?\s+/i.test(trimmed) ? trimmed : `Dr. ${trimmed}`;
}

export function formatRoomLabel(room?: string | null): string {
  const trimmed = (room ?? '').trim();
  if (!trimmed) return 'Room --';
  return /^room\s+/i.test(trimmed) ? trimmed : `Room ${trimmed}`;
}

export function parseUtcTimestamp(utcStr?: string | null): number {
  if (!utcStr) return Date.now();
  const normalized = utcStr.endsWith('Z') || utcStr.includes('+') ? utcStr : `${utcStr}Z`;
  return new Date(normalized).getTime();
}

export function formatUtcTime(utcStr?: string | null): string {
  if (!utcStr) return '--:--';
  return new Date(parseUtcTimestamp(utcStr)).toLocaleTimeString([], {
    hour: '2-digit',
    minute: '2-digit'
  });
}
