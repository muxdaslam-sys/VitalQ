/**
 * Global server availability tracker driving the protective atmosphere overlay.
 *
 * Watches existing user-initiated HTTP requests (zero extra background pings)
 * to surface clear feedback when Azure SQL Serverless wakes up (4+ seconds)
 * or when a cold-start / network error occurs.
 */

import { Injectable, inject, signal, OnDestroy } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { environment } from '../../../environments/environment';
import { COLD_START_MESSAGE } from '../../shared/utils/http-error.util';

@Injectable({ providedIn: 'root' })
export class ServerStatusService implements OnDestroy {
  private readonly http = inject(HttpClient);

  /** Show "Server is waking up" only after a real request waits 4+ seconds */
  private readonly WAKING_THRESHOLD_MS = 4000;

  private activeRequests = 0;
  private wakingTimerId: ReturnType<typeof setTimeout> | null = null;

  /** True while one or more requests have been waiting 4+ seconds */
  readonly isServerWaking = signal<boolean>(false);

  /** Populated when a request fails with a cold-start/gateway/network error (0, 502, 503, 504) */
  readonly coldStartError = signal<string | null>(null);

  /** True while the Retry button checks /health */
  readonly isRetrying = signal<boolean>(false);

  beginRequest(): void {
    this.activeRequests++;
    if (this.activeRequests === 1 && !this.wakingTimerId) {
      this.wakingTimerId = setTimeout(() => {
        if (this.activeRequests > 0) {
          this.isServerWaking.set(true);
        }
      }, this.WAKING_THRESHOLD_MS);
    }
  }

  endRequest(): void {
    this.activeRequests = Math.max(0, this.activeRequests - 1);
    if (this.activeRequests === 0) {
      this.clearWakingTimer();
      this.isServerWaking.set(false);
    }
  }

  reportColdStartError(message?: string): void {
    this.coldStartError.set(message || COLD_START_MESSAGE);
  }

  clearError(): void {
    this.coldStartError.set(null);
  }

  retryConnection(): void {
    if (this.isRetrying()) return;
    this.isRetrying.set(true);

    const healthUrl = `${environment.apiUrl.replace(/\/api$/, '')}/health`;
    this.http.get(healthUrl).subscribe({
      next: () => {
        this.isRetrying.set(false);
        this.coldStartError.set(null);
        // Reload non-login pages so every view restarts with fresh data
        if (typeof window !== 'undefined' && !window.location.pathname.startsWith('/login')) {
          window.location.reload();
        }
      },
      error: () => {
        this.isRetrying.set(false);
        this.coldStartError.set(COLD_START_MESSAGE);
      }
    });
  }

  ngOnDestroy(): void {
    this.clearWakingTimer();
  }

  private clearWakingTimer(): void {
    if (this.wakingTimerId) {
      clearTimeout(this.wakingTimerId);
      this.wakingTimerId = null;
    }
  }
}
