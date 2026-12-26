import { TestBed, fakeAsync, tick } from '@angular/core/testing';
import { signal, WritableSignal } from '@angular/core';
import { of } from 'rxjs';
import { IdleTimeoutService } from './idle-timeout.service';
import { AuthService } from './auth.service';
import { UserResponse } from '../../shared/models/auth.model';

describe('IdleTimeoutService', () => {
  let service: IdleTimeoutService;
  let currentUserSignal: WritableSignal<UserResponse | null>;
  let accessTokenSignal: WritableSignal<string | null>;
  let logoutSpy: jasmine.Spy;

  const mockUser: UserResponse = {
    id: 'user-1',
    username: 'drallen',
    fullName: 'Dr. Allen',
    role: 'Doctor',
    phoneNumber: '9800000000',
    isActive: true,
    createdAtUtc: '2026-12-26T00:00:00Z'
  };

  beforeEach(() => {
    sessionStorage.removeItem('vq_last_activity_at');
    currentUserSignal = signal<UserResponse | null>(null);
    accessTokenSignal = signal<string | null>(null);
    logoutSpy = jasmine.createSpy('logout').and.returnValue(of(undefined));

    TestBed.configureTestingModule({
      providers: [
        IdleTimeoutService,
        {
          provide: AuthService,
          useValue: {
            currentUser: currentUserSignal,
            accessToken: accessTokenSignal,
            isAuthenticated: () => !!(currentUserSignal() && accessTokenSignal()),
            logout: logoutSpy
          }
        }
      ]
    });

    service = TestBed.inject(IdleTimeoutService);
  });

  afterEach(() => {
    service.ngOnDestroy();
    sessionStorage.removeItem('vq_last_activity_at');
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  it('should never log out unauthenticated visitors after 15m', fakeAsync(() => {
    service.startWatching();
    TestBed.flushEffects();

    tick(15 * 60 * 1000 + 1000);

    expect(logoutSpy).not.toHaveBeenCalled();
  }));

  it('should automatically start timer on login even without mouse movement', fakeAsync(() => {
    service.startWatching();
    TestBed.flushEffects();

    // User signs in after startWatching() already ran on /login
    currentUserSignal.set(mockUser);
    accessTokenSignal.set('mock-jwt-token');
    TestBed.flushEffects();

    tick(15 * 60 * 1000 + 100);

    expect(logoutSpy).toHaveBeenCalledTimes(1);
    expect(logoutSpy).toHaveBeenCalledWith('idle');
  }));

  it('should log out immediately on mouse movement when waking up past 15m', fakeAsync(() => {
    currentUserSignal.set(mockUser);
    accessTokenSignal.set('expired-or-stale-jwt');
    service.startWatching();
    TestBed.flushEffects();

    // Simulate laptop sleep: 20 minutes elapsed on real clock while JS timers were paused
    sessionStorage.setItem('vq_last_activity_at', String(Date.now() - 20 * 60 * 1000));

    window.dispatchEvent(new Event('mousemove'));

    expect(logoutSpy).toHaveBeenCalledTimes(1);
    expect(logoutSpy).toHaveBeenCalledWith('idle');
  }));

  it('should extend the countdown when user is active before 15m expires', fakeAsync(() => {
    currentUserSignal.set(mockUser);
    accessTokenSignal.set('mock-jwt-token');
    service.startWatching();
    TestBed.flushEffects();

    // Active at minute 10
    tick(10 * 60 * 1000);
    window.dispatchEvent(new Event('click'));

    // Minute 16 total (only 6m since last click) -> must NOT log out yet
    tick(6 * 60 * 1000);
    expect(logoutSpy).not.toHaveBeenCalled();

    // Minute 26 total (16m since last click) -> MUST log out now
    tick(10 * 60 * 1000);
    expect(logoutSpy).toHaveBeenCalledTimes(1);
    expect(logoutSpy).toHaveBeenCalledWith('idle');
  }));
});
