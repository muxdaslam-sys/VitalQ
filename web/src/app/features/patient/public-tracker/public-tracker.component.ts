/**
 * ============================================================================
 * COMPONENT: PublicTrackerComponent (Walk-In Paper Slip Live Queue Tracker)
 * ============================================================================
 * 
 * PURPOSE:
 * Provides a lightweight, mobile-first, public live tracker for walk-in OPD
 * patients holding a physical token slip (e.g. CARD-104) printed by the reception desk.
 * 
 * CORE FEATURES:
 * 1. Anonymous Access: Does not require login, PIN, or patient portal account.
 * 2. Deep-Linking Support: Reads ?token=... from URL query parameters.
 * 3. Real-Time WebSocket Push: Subscribes to SignalR for instant queue shifts.
 * 4. Audio-Visual Summon Alert: Triggers an audio chime and flashing emergency
 *    room banner when the doctor presses "Call Next".
 * ============================================================================
 */

import { Component, OnInit, OnDestroy, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subscription, timer } from 'rxjs';
import { BookingService } from '../../../core/services/booking.service';
import { SignalRService } from '../../../core/services/signalr.service';
import { COLD_START_MESSAGE, isColdStartError } from '../../../shared/utils/http-error.util';
import { BrandLogoComponent } from '../../../shared/components/brand-logo/brand-logo.component';
import { QueueToken } from '../../../shared/models/queue.model';

@Component({
  selector: 'app-public-tracker',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, BrandLogoComponent],
  templateUrl: './public-tracker.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class PublicTrackerComponent implements OnInit, OnDestroy {
  //#region 1. Dependencies & Services

  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private bookingService = inject(BookingService);
  private signalR = inject(SignalRService);

  //#endregion

  //#region 2. Reactive State Signals

  /** Token search text input (e.g. CARD-104) */
  tokenInput = signal<string>('');

  /** Active token data payload */
  token = signal<QueueToken | null>(null);

  /** Loading indicator during token search */
  isLoading = signal<boolean>(false);

  /** Error feedback message if token not found */
  errorMessage = signal<string | null>(null);

  /** Flag ensuring the summon chime rings only once per call */
  hasCalledAlerted = signal<boolean>(false);

  /** Internal subscription registry */
  private subs: Subscription[] = [];

  /** Currently subscribed SignalR token & doctor groups */
  private currentJoinedTokenId: string | null = null;
  private currentJoinedDoctorId: string | null = null;

  //#endregion

  //#region 3. Lifecycle Hooks & URL Deep-Linking

  ngOnInit(): void {
    // 1. Establish SignalR WebSocket connection for real-time live push
    this.initSignalR();

    // 2. Read query params (e.g. /track?token=CARD-104)
    const sub = this.route.queryParams.subscribe(params => {
      const tokenNumber = params['token'];
      if (tokenNumber) {
        this.tokenInput.set(tokenNumber);
        this.fetchToken(tokenNumber);
      }
    });
    this.subs.push(sub);

    // 3. Fail-safe silent poller (every 30s) if a token is tracked (Option B)
    const heartbeatSub = timer(30000, 30000).subscribe(() => {
      const currentTokenNum = this.token()?.tokenNumber;
      if (currentTokenNum) {
        this.fetchTokenSilently(currentTokenNum);
      }
    });
    this.subs.push(heartbeatSub);
  }

  ngOnDestroy(): void {
    this.subs.forEach(s => s.unsubscribe());
    if (this.currentJoinedDoctorId) {
      this.signalR.leaveDoctorGroup(this.currentJoinedDoctorId);
      this.currentJoinedDoctorId = null;
    }
    if (this.currentJoinedTokenId) {
      this.signalR.leaveTokenGroup(this.currentJoinedTokenId);
      this.currentJoinedTokenId = null;
    }
  }

  //#endregion

  //#region 4. Search & Token Query

  /**
   * Submits search form by updating URL query parameter.
   */
  onSearch(): void {
    const raw = this.tokenInput().trim().toUpperCase();
    if (!raw) return;
    this.router.navigate([], { relativeTo: this.route, queryParams: { token: raw } });
  }

  /**
   * Queries public backend API for token status today.
   */
  fetchToken(tokenNumber: string): void {
    this.isLoading.set(true);
    this.errorMessage.set(null);

    this.bookingService.trackToken(tokenNumber).subscribe({
      next: (data) => {
        this.token.set(data);
        this.isLoading.set(false);
        this.checkIfCalled(data);

        // Join the targeted SignalR room for this specific token
        if (this.currentJoinedTokenId && this.currentJoinedTokenId !== data.id) {
          this.signalR.leaveTokenGroup(this.currentJoinedTokenId);
        }
        this.currentJoinedTokenId = data.id;
        this.signalR.joinTokenGroup(data.id);

        // Join the doctor group so we get queue movement notifications
        if (this.currentJoinedDoctorId && this.currentJoinedDoctorId !== data.doctorId) {
          this.signalR.leaveDoctorGroup(this.currentJoinedDoctorId);
        }
        if (data.doctorId) {
          this.currentJoinedDoctorId = data.doctorId;
          this.signalR.joinDoctorGroup(data.doctorId);
        }
      },
      error: (err) => {
        this.token.set(null);
        this.isLoading.set(false);
        this.errorMessage.set(
          isColdStartError(err)
            ? COLD_START_MESSAGE
            : (err.error?.message || `No active token found matching "${tokenNumber}" for today.`)
        );
        if (this.currentJoinedDoctorId) {
          this.signalR.leaveDoctorGroup(this.currentJoinedDoctorId);
          this.currentJoinedDoctorId = null;
        }
        if (this.currentJoinedTokenId) {
          this.signalR.leaveTokenGroup(this.currentJoinedTokenId);
          this.currentJoinedTokenId = null;
        }
      }
    });
  }

  /**
   * Silently refreshes active token in the background without triggering loading screen.
   */
  fetchTokenSilently(tokenNumber: string): void {
    this.bookingService.trackToken(tokenNumber).subscribe({
      next: (data) => {
        this.token.set(data);
        this.checkIfCalled(data);
      },
      error: () => {}
    });
  }

  //#endregion

  //#region 5. Real-Time SignalR Sync & Hospital Chime

  private initSignalR(): void {
    this.signalR.startConnection().then(() => {
      if (this.token()) {
        this.currentJoinedTokenId = this.token()!.id;
        this.signalR.joinTokenGroup(this.token()!.id);
        if (this.token()!.doctorId) {
          this.currentJoinedDoctorId = this.token()!.doctorId;
          this.signalR.joinDoctorGroup(this.token()!.doctorId);
        }
      }

      // Refresh token if doctor calls patient or queue moves
      const callSub = this.signalR.onPatientCalled$.subscribe(calledToken => {
        if (this.token() && this.token()!.id?.toLowerCase() === calledToken.id?.toLowerCase()) {
          this.token.set(calledToken);
          this.checkIfCalled(calledToken);
        } else if (this.token() && this.token()!.doctorId?.toLowerCase() === calledToken.doctorId?.toLowerCase()) {
          // Another patient in this doctor's line was called; queue moved forward
          this.fetchTokenSilently(this.token()!.tokenNumber);
        }
      });

      const updateSub = this.signalR.onQueueUpdated$.subscribe(updatedToken => {
        if (!updatedToken) {
          if (this.token()) {
            this.fetchTokenSilently(this.token()!.tokenNumber);
          }
          return;
        }

        if (this.token() && this.token()!.id?.toLowerCase() === updatedToken.id?.toLowerCase()) {
          this.token.set(updatedToken);
          this.checkIfCalled(updatedToken);
        } else if (this.token() && this.token()!.doctorId?.toLowerCase() === updatedToken.doctorId?.toLowerCase()) {
          // Another patient in this doctor's line was completed, skipped, or progressed
          this.fetchTokenSilently(this.token()!.tokenNumber);
        }
      });

      const triageSub = this.signalR.onTriageCompleted$.subscribe(triagedToken => {
        if (this.token() && this.token()!.id?.toLowerCase() === triagedToken.id?.toLowerCase()) {
          this.token.set(triagedToken);
        }
      });

      this.subs.push(callSub, updateSub, triageSub);
    });
  }

  private checkIfCalled(t: QueueToken): void {
    if (t.status === 'Called' && !this.hasCalledAlerted()) {
      this.hasCalledAlerted.set(true);
      this.playChime();
    }
  }

  /**
   * Generates a modern dual-tone hospital chime using Web Audio API.
   * Runs natively in browser without requiring external audio asset files.
   */
  private playChime(): void {
    try {
      const AudioCtx = window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
      const audioCtx = new AudioCtx();
      const osc = audioCtx.createOscillator();
      const gain = audioCtx.createGain();
      osc.type = 'sine';
      osc.frequency.setValueAtTime(587.33, audioCtx.currentTime); // D5
      osc.frequency.setValueAtTime(880.00, audioCtx.currentTime + 0.2); // A5
      gain.gain.setValueAtTime(0.2, audioCtx.currentTime);
      gain.gain.exponentialRampToValueAtTime(0.001, audioCtx.currentTime + 0.9);
      osc.connect(gain);
      gain.connect(audioCtx.destination);
      osc.start();
      osc.stop(audioCtx.currentTime + 0.9);
      setTimeout(() => { try { audioCtx.close(); } catch {} }, 1000);
    } catch {
      // Audio autoplay gracefully handled
    }
  }

  //#endregion
}
