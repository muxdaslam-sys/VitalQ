/**
 * Returns true when an HTTP error indicates the backend or database is
 * cold-starting / temporarily unreachable (network timeout or 502/503/504 gateway).
 */
export function isColdStartError(err: unknown): boolean {
  const status = (err as { status?: number } | null)?.status;
  return status === 0 || status === 502 || status === 503 || status === 504;
}

export const COLD_START_MESSAGE =
  'The clinical server is waking up from sleep mode. Please wait 15-30 seconds and try again.';
