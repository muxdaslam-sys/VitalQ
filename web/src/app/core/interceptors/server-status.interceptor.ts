/**
 * Global HTTP interceptor that informs ServerStatusService about slow wake-ups
 * and cold-start / network failures (0, 502, 503, 504) without sending extra pings.
 *
 * Skips /health warmup pings, /auth/logout, and requests tagged with X-Silent-Poll
 * so opening /login stays quiet and background polls never block the screen.
 */

import { HttpInterceptorFn, HttpErrorResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, finalize, throwError } from 'rxjs';
import { ServerStatusService } from '../services/server-status.service';
import { isColdStartError, COLD_START_MESSAGE } from '../../shared/utils/http-error.util';

export const serverStatusInterceptor: HttpInterceptorFn = (req, next) => {
  const isHealthCheck = req.url.includes('/health');
  const isLogout = req.url.includes('/auth/logout');
  const isSilentPoll = req.headers.has('X-Silent-Poll');

  if (isHealthCheck || isLogout || isSilentPoll) {
    return next(req);
  }

  const serverStatus = inject(ServerStatusService);
  serverStatus.beginRequest();

  return next(req).pipe(
    catchError((error: HttpErrorResponse) => {
      if (isColdStartError(error)) {
        serverStatus.reportColdStartError(COLD_START_MESSAGE);
      }
      return throwError(() => error);
    }),
    finalize(() => {
      serverStatus.endRequest();
    })
  );
};
