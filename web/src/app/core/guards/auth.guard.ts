/**
 * ============================================================================
 * GUARD: authGuard (Role-Based Access Control & Navigation Protection)
 * ============================================================================
 * 
 * PURPOSE:
 * Enforces route authorization. Unauthenticated users are redirected to `/login`
 * with a preserved `returnUrl`. Authenticated users attempting to navigate to
 * unassigned portals are rerouted to their authorized landing page.
 * ============================================================================
 */

import { CanActivateFn, Router } from '@angular/router';
import { inject } from '@angular/core';
import { AuthService } from '../services/auth.service';

//#region Route Guard Factory

/**
 * Higher-order functional route guard accepting an array of authorized roles.
 * 
 * @param allowedRoles Array of acceptable roles, e.g. ['Admin'], ['Doctor'], ['Patient']
 * @example canActivate: [authGuard(['Admin'])]
 */
export const authGuard = (allowedRoles: string[] = []): CanActivateFn => {
  return (route, state) => {
    const auth = inject(AuthService);
    const router = inject(Router);

    // 1. Enforce authentication and verify unexpired token
    if (!auth.isAuthenticated() || auth.isTokenExpired()) {
      return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
    }

    // 2. Enforce role authorization (fail closed if role is missing)
    const currentRole = auth.userRole();
    if (allowedRoles.length > 0 && (!currentRole || !allowedRoles.includes(currentRole))) {
      // Direct unauthorized role navigation to the 403 Access Denied page
      return router.createUrlTree(['/unauthorized']);
    }

    // 3. User is authorized
    return true;
  };
};

//#endregion
