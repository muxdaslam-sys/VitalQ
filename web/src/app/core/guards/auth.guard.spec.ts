import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree } from '@angular/router';
import { signal } from '@angular/core';
import { authGuard } from './auth.guard';
import { AuthService } from '../services/auth.service';

describe('authGuard', () => {
  const dummyRoute = {} as ActivatedRouteSnapshot;

  const runGuard = (
    allowedRoles: string[],
    url: string,
    authenticated: boolean,
    expired: boolean,
    role: string | null
  ) => {
    const mockAuth = {
      isAuthenticated: signal(authenticated),
      isTokenExpired: () => expired,
      userRole: signal(role),
      getRoleDefaultRoute: (r: string) => `/${r.toLowerCase()}`
    };
    const mockRouter = jasmine.createSpyObj<Router>('Router', ['createUrlTree']);
    mockRouter.createUrlTree.and.callFake((commands, extras) => ({
      commands,
      extras
    } as unknown as UrlTree));

    TestBed.configureTestingModule({
      providers: [
        { provide: AuthService, useValue: mockAuth },
        { provide: Router, useValue: mockRouter }
      ]
    });

    const guard = authGuard(allowedRoles);
    const result = TestBed.runInInjectionContext(() =>
      guard(dummyRoute, { url } as RouterStateSnapshot)
    );
    return { result, mockRouter };
  };

  it('should redirect unauthenticated users to /login with returnUrl', () => {
    const { mockRouter } = runGuard(['Doctor'], '/doctor', false, true, null);
    expect(mockRouter.createUrlTree).toHaveBeenCalledWith(['/login'], {
      queryParams: { returnUrl: '/doctor' }
    });
  });

  it('should redirect authenticated users without required role to /unauthorized', () => {
    const { mockRouter } = runGuard(['Admin'], '/admin/dashboard', true, false, 'Patient');
    expect(mockRouter.createUrlTree).toHaveBeenCalledWith(['/unauthorized']);
  });

  it('should allow authenticated users with an authorized role', () => {
    const { result, mockRouter } = runGuard(['Doctor', 'Admin'], '/doctor', true, false, 'Doctor');
    expect(result).toBeTrue();
    expect(mockRouter.createUrlTree).not.toHaveBeenCalled();
  });
});
