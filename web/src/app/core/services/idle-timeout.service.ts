/**
 * ============================================================================
 * SERVICE: IdleTimeoutService (Clinical Workstation 15m Auto-Lock Engine)
 * ============================================================================
 *
 * PURPOSE:
 * Enforces HIPAA Security Rule Section 164.312(a)(2)(iii) (Automatic Logoff)
 * across all logged-in hospital sessions using real wall-clock elapsed time.
 *
 * KEY SAFEGUARDS:
 * - Reactively starts/stops via Angular effect() when login/logout occurs.
 * - Persists last activity timestamp in sessionStorage so background tab
 *   throttling and device sleep cannot defeat the 15-minute idle limit.
 * - Checks real wall-clock elapsed time BEFORE resetting on new input, so
 *   waking up and moving the mouse after 15+ minutes triggers immediate logout.
 * - Still forces idle logout even if the 60-minute JWT has already expired.
 * - Runs listeners and backup interval outside NgZone to keep UI rendering fast.
 * ============================================================================
 */

import { Injectable, inject, NgZone, effect, OnDestroy } from '@angular/core';
import { AuthService } from './auth.service';

@Injectable({ providedIn: 'root' })
export class IdleTimeoutService implements OnDestroy {
  private auth = inject(AuthService);
  private ngZone = inject(NgZone);

  /** 15 minutes inactivity limit (15m * 60s * 1000ms) */
  private readonly TIMEOUT_MS = 15 * 60 * 1000;

  /** Check real wall-clock time every 30s as backup against sleep/throttling */
  private readonly CHECK_INTERVAL_MS = 30 * 1000;

  /** Throttle sessionStorage writes to once every 5s during continuous input */
  private readonly WRITE_THROTTLE_MS = 5 * 1000;

  /** Saved in sessionStorage so refreshes within the tab remember last activity */
  private readonly STORAGE_KEY = 'vq_last_activity_at';

  private idleTimerId: ReturnType<typeof setTimeout> | null = null;
  private checkIntervalId: ReturnType<typeof setInterval> | null = null;
  private isWatching = false;
  private isLoggingOut = false;
  private lastActivityMs: number | null = null;
  private lastStoredMs = 0;

  private readonly onActivity = () => this.handleUserActivity();
  private readonly onVisibilityOrFocus = () => this.checkAndEnforceTimeout();

  constructor() {
    // Automatically start or stop the 15m timer whenever login/logout happens
    effect(() => {
      const user = this.auth.currentUser();
      const token = this.auth.accessToken();
      const hasSession = !!(user || token);

      if (hasSession) {
        this.isLoggingOut = false;
        this.ensureActivityTimestampInitialized();
        if (!this.checkAndEnforceTimeout()) {
          this.scheduleTimers();
        }
      } else {
        this.clearTimers();
        this.clearStoredTimestamp();
        this.lastActivityMs = null;
        this.lastStoredMs = 0;
        this.isLoggingOut = false;
      }
    });
  }

  startWatching(): void {
    if (this.isWatching || typeof window === 'undefined') return;
    this.isWatching = true;

    if (this.hasActiveSession()) {
      this.ensureActivityTimestampInitialized();
      if (!this.checkAndEnforceTimeout()) {
        this.scheduleTimers();
      }
    }

    // Run outside Angular so mouse moves and backup checks never slow down rendering
    this.ngZone.runOutsideAngular(() => {
      const activityEvents = ['mousemove', 'keydown', 'click', 'scroll', 'touchstart'];
      activityEvents.forEach(eventName => {
        window.addEventListener(eventName, this.onActivity, { passive: true });
      });

      document.addEventListener('visibilitychange', this.onVisibilityOrFocus);
      window.addEventListener('focus', this.onVisibilityOrFocus);
    });
  }

  ngOnDestroy(): void {
    this.clearTimers();
    if (typeof window !== 'undefined') {
      const activityEvents = ['mousemove', 'keydown', 'click', 'scroll', 'touchstart'];
      activityEvents.forEach(eventName => {
        window.removeEventListener(eventName, this.onActivity);
      });
      document.removeEventListener('visibilitychange', this.onVisibilityOrFocus);
      window.removeEventListener('focus', this.onVisibilityOrFocus);
    }
    this.isWatching = false;
  }

  private hasActiveSession(): boolean {
    // Checks session presence (not JWT expiry) so expired 60m sessions still auto-logout
    return !!(this.auth.currentUser() || this.auth.accessToken());
  }

  private ensureActivityTimestampInitialized(): void {
    const stored = this.readStoredTimestamp();
    if (stored !== null) {
      this.lastActivityMs = stored;
      this.lastStoredMs = stored;
    } else if (this.lastActivityMs === null) {
      this.recordActivity(Date.now(), true);
    }
  }

  private handleUserActivity(): void {
    if (!this.hasActiveSession() || this.isLoggingOut) return;

    // Check real wall-clock elapsed time BEFORE resetting, so waking up after 15m+ logs out immediately
    if (this.checkAndEnforceTimeout()) {
      return;
    }

    this.recordActivity(Date.now(), false);
    this.scheduleTimeoutOnly();
  }

  private checkAndEnforceTimeout(): boolean {
    if (!this.hasActiveSession() || this.isLoggingOut) return false;

    const lastActive = this.readStoredTimestamp() ?? this.lastActivityMs;
    if (lastActive === null) {
      this.recordActivity(Date.now(), true);
      return false;
    }

    if (Date.now() - lastActive >= this.TIMEOUT_MS) {
      this.handleTimeout();
      return true;
    }

    return false;
  }

  private recordActivity(nowMs: number, forceStore: boolean): void {
    this.lastActivityMs = nowMs;
    if (forceStore || nowMs - this.lastStoredMs >= this.WRITE_THROTTLE_MS) {
      this.lastStoredMs = nowMs;
      try {
        sessionStorage.setItem(this.STORAGE_KEY, String(nowMs));
      } catch {
        // Ignore storage errors in restricted browser modes
      }
    }
  }

  private readStoredTimestamp(): number | null {
    try {
      const raw = sessionStorage.getItem(this.STORAGE_KEY);
      if (!raw) return null;
      const parsed = Number(raw);
      return Number.isFinite(parsed) && parsed > 0 ? parsed : null;
    } catch {
      return null;
    }
  }

  private clearStoredTimestamp(): void {
    try {
      sessionStorage.removeItem(this.STORAGE_KEY);
    } catch {
      // Ignore storage errors
    }
  }

  private scheduleTimers(): void {
    this.scheduleTimeoutOnly();

    if (!this.checkIntervalId) {
      this.ngZone.runOutsideAngular(() => {
        this.checkIntervalId = setInterval(() => {
          this.checkAndEnforceTimeout();
        }, this.CHECK_INTERVAL_MS);
      });
    }
  }

  private scheduleTimeoutOnly(): void {
    if (this.idleTimerId) {
      clearTimeout(this.idleTimerId);
      this.idleTimerId = null;
    }

    const lastActive = this.lastActivityMs ?? Date.now();
    const remainingMs = Math.max(0, this.TIMEOUT_MS - (Date.now() - lastActive));

    this.ngZone.runOutsideAngular(() => {
      this.idleTimerId = setTimeout(() => {
        this.checkAndEnforceTimeout();
      }, remainingMs);
    });
  }

  private clearTimers(): void {
    if (this.idleTimerId) {
      clearTimeout(this.idleTimerId);
      this.idleTimerId = null;
    }
    if (this.checkIntervalId) {
      clearInterval(this.checkIntervalId);
      this.checkIntervalId = null;
    }
  }

  private handleTimeout(): void {
    if (this.isLoggingOut || !this.hasActiveSession()) return;
    this.isLoggingOut = true;
    this.clearTimers();
    this.clearStoredTimestamp();

    console.warn('[VitalQ Security] Workstation idle timeout reached (15m). Auto-locking session per HIPAA Section 164.312.');
    this.ngZone.run(() => {
      this.auth.logout('idle').subscribe();
    });
  }
}
