/**
 * ============================================================================
 * COMPONENT: LoginComponent (Universal Hospital Authentication Gateway)
 * ============================================================================
 * 
 * PURPOSE:
 * Serves as the universal single login portal for all Hospital Users:
 * Clinicians (Doctors, Nurses, Admins) and Outpatients.
 * Authenticates credentials against the unified /api/auth/login endpoint
 * and automatically routes users to their role-specific workstation or portal.
 * ============================================================================
 */

import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, ActivatedRoute } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthService } from '../../../core/services/auth.service';
import { LoginRequest } from '../../../shared/models/auth.model';
import { SelfRegisterRequest } from '../../../shared/models/patient.model';
import { TeleportToBodyDirective } from '../../../shared/directives/teleport.directive';
import { COLD_START_MESSAGE, isColdStartError } from '../../../shared/utils/http-error.util';
import { BrandLogoComponent } from '../../../shared/components/brand-logo/brand-logo.component';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [CommonModule, FormsModule, TeleportToBodyDirective, BrandLogoComponent],
  templateUrl: './login.component.html',
  styleUrl: './login.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class LoginComponent implements OnInit {
  //#region 1. Dependencies & Services

  private auth = inject(AuthService);
  private router = inject(Router);
  private route = inject(ActivatedRoute);
  private destroyRef = inject(DestroyRef);

  //#endregion

  //#region 2. Reactive State & Form Models

  /** Login credentials payload */
  credentials: LoginRequest = { username: '', password: '' };

  /** Authentication HTTP request in flight */
  isLoading = signal(false);

  /** Inline error message if authentication fails */
  errorMessage = signal<string | null>(null);

  /** True when the error banner represents a cold-start wakeup rather than bad credentials */
  isColdStartNotice = signal(false);

  /** True while the initial one-shot backend warmup request is in flight */
  isServerWaking = signal(false);

  /** True when redirected to login after the 15-minute workstation idle timeout */
  idleLockNotice = signal(false);

  /** True when redirected to login because the account signed in on another device */
  replacedSessionNotice = signal(false);

  /** Toggle password plain text visibility */
  showPassword = signal(false);

  /** Support & access help modal visibility */
  showSupportModal = signal(false);

  /** Keyboard Caps Lock detection flag */
  capsLockOn = signal(false);

  /** Quick Token Tracking for Patients with physical slips */
  showQuickTokenModal = signal(false);
  quickTokenInput = signal('');
  quickTokenError = signal<string | null>(null);

  /** Online Patient Self-Registration Form */
  showRegisterModal = signal(false);
  registerFullName = signal('');
  registerPhone = signal('');
  registerDob = signal('');
  registerGender = signal('Male');
  registerLoading = signal(false);
  registerError = signal<string | null>(null);

  //#endregion

  //#region 3. Lifecycle & Active Session Auto-Redirect

  ngOnInit(): void {
    // PREVENT REDUNDANT RE-AUTHENTICATION:
    // If a clinician or patient returns to the login URL while their session is still active,
    // seamlessly route them directly to their portal rather than prompting for credentials.
    if (this.auth.isAuthenticated()) {
      const returnUrl = this.route.snapshot.queryParams['returnUrl'];
      const target = returnUrl || this.auth.getRoleDefaultRoute(this.auth.userRole() || '');
      this.router.navigateByUrl(target);
      return;
    }

    if (this.route.snapshot.queryParams['reason'] === 'idle') {
      this.idleLockNotice.set(true);
    } else if (this.route.snapshot.queryParams['reason'] === 'replaced') {
      this.replacedSessionNotice.set(true);
    }

    // One-shot background warmup so API & serverless SQL begin resuming while the user types
    this.isServerWaking.set(true);
    this.auth.warmUpBackend()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.isServerWaking.set(false))
      )
      .subscribe();
  }

  //#endregion

  //#region 4. UI Toggles & Safety Helpers

  /**
   * Clears any visible login error banner when the user starts editing credentials.
   */
  clearError(): void {
    if (this.errorMessage()) {
      this.errorMessage.set(null);
      this.isColdStartNotice.set(false);
    }
    if (this.idleLockNotice()) {
      this.idleLockNotice.set(false);
    }
    if (this.replacedSessionNotice()) {
      this.replacedSessionNotice.set(false);
    }
  }

  /**
   * Toggles password masking.
   */
  togglePassword(): void {
    this.showPassword.update((val) => !val);
  }

  /**
   * Detects whether keyboard Caps Lock is engaged to warn users.
   */
  checkCapsLock(event: KeyboardEvent): void {
    if (event.getModifierState) {
      const isLocked = event.getModifierState('CapsLock');
      if (this.capsLockOn() !== isLocked) {
        this.capsLockOn.set(isLocked);
      }
    }
  }

  //#endregion

  //#region 5. Modal Dialog Controls (Register & Quick Token)

  toggleSupportModal(open: boolean): void {
    this.showSupportModal.set(open);
  }

  toggleQuickTokenModal(open: boolean): void {
    this.showQuickTokenModal.set(open);
    this.quickTokenError.set(null);
    if (!open) {
      this.quickTokenInput.set('');
    }
  }

  toggleRegisterModal(open: boolean): void {
    this.showRegisterModal.set(open);
    this.registerError.set(null);
    if (!open) {
      this.registerFullName.set('');
      this.registerPhone.set('');
      this.registerDob.set('');
      this.registerGender.set('Male');
    }
  }

  //#endregion

  //#region 6. Form Submission & Authentication Handlers

  /**
   * Submits quick token tracking query and navigates to the public live display.
   */
  onQuickTokenSubmit(): void {
    const token = this.quickTokenInput().trim();
    if (!token) {
      this.quickTokenError.set('Please enter a valid token number (e.g. CARD-001 or GEN-014).');
      return;
    }
    this.showQuickTokenModal.set(false);
    this.router.navigate(['/track'], { queryParams: { token: token.toUpperCase() } });
  }

  /**
   * Submits first-time patient self-registration request to the backend.
   */
  onRegisterSubmit(): void {
    if (this.registerLoading()) return;
    const fullName = this.registerFullName().trim();
    const phone = this.registerPhone().trim();
    const dob = this.registerDob();
    const gender = this.registerGender();

    if (!fullName || !phone || !dob) {
      this.registerError.set('Please provide your full legal name, phone number, and date of birth.');
      return;
    }

    this.registerLoading.set(true);
    this.registerError.set(null);

    const payload: SelfRegisterRequest = {
      fullName,
      phoneNumber: phone,
      dateOfBirth: dob,
      gender
    };

    this.auth.selfRegister(payload).subscribe({
      next: (res) => {
        this.registerLoading.set(false);
        this.showRegisterModal.set(false);
        const target = this.auth.getRoleDefaultRoute(res.user.role);
        this.router.navigate([target]);
      },
      error: (err) => {
        this.registerLoading.set(false);
        this.registerError.set(
          isColdStartError(err)
            ? COLD_START_MESSAGE
            : (err.error?.message || 'Registration failed. Please check your details or visit the hospital reception counter.')
        );
      }
    });
  }

  /**
   * Authenticates credentials and dynamically routes user to their role-specific portal.
   */
  onSubmit(): void {
    if (this.isLoading()) return;
    if (!this.credentials.username.trim() || !this.credentials.password) {
      this.errorMessage.set('Please provide both your Username/ID and password.');
      return;
    }

    this.isLoading.set(true);
    this.errorMessage.set(null);
    this.isColdStartNotice.set(false);

    this.auth.login(this.credentials).subscribe({
      next: (res) => {
        this.isLoading.set(false);
        const returnUrl = this.route.snapshot.queryParams['returnUrl'];
        if (returnUrl) {
          this.router.navigateByUrl(returnUrl);
        } else {
          const target = this.auth.getRoleDefaultRoute(res.user.role);
          this.router.navigate([target]);
        }
      },
      error: (err) => {
        this.isLoading.set(false);
        if (isColdStartError(err)) {
          this.isColdStartNotice.set(true);
          this.errorMessage.set(COLD_START_MESSAGE);
        } else {
          this.isColdStartNotice.set(false);
          this.errorMessage.set(err.error?.message || 'Authentication failed. Please verify your credentials or contact Clinical IT.');
        }
      }
    });
  }

  //#endregion
}
