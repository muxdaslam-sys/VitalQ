import {
  formatDoctorName,
  formatRoomLabel,
  formatUtcTime,
  parseUtcTimestamp
} from './clinical-format.util';

describe('clinical-format.util', () => {
  it('should normalize doctor names without duplicating Dr. prefix', () => {
    expect(formatDoctorName('Dr. Allen')).toBe('Dr. Allen');
    expect(formatDoctorName('Allen')).toBe('Dr. Allen');
    expect(formatDoctorName('  dr. Smith  ')).toBe('dr. Smith');
    expect(formatDoctorName(null)).toBe('Assigned Physician');
  });

  it('should normalize room labels without duplicating Room prefix', () => {
    expect(formatRoomLabel('Room 201')).toBe('Room 201');
    expect(formatRoomLabel('201')).toBe('Room 201');
    expect(formatRoomLabel('  room B-4  ')).toBe('room B-4');
    expect(formatRoomLabel(undefined)).toBe('Room --');
  });

  it('should parse timestamps as UTC whether Z suffix is present or omitted', () => {
    const withoutZ = parseUtcTimestamp('2026-12-18T10:30:00');
    const withZ = parseUtcTimestamp('2026-12-18T10:30:00Z');
    const expectedMs = Date.parse('2026-12-18T10:30:00Z');

    expect(withoutZ).toBe(expectedMs);
    expect(withZ).toBe(expectedMs);
    expect(parseUtcTimestamp('')).toBeGreaterThan(0);
  });

  it('should return placeholder for empty timestamp in formatUtcTime', () => {
    expect(formatUtcTime(null)).toBe('--:--');
    expect(formatUtcTime(undefined)).toBe('--:--');
    expect(formatUtcTime('')).toBe('--:--');
    expect(formatUtcTime('2026-12-18T10:30:00')).not.toBe('--:--');
  });
});
