import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, firstValueFrom, throwError } from 'rxjs';
import { Api } from './api';

export interface Me { userName: string; displayName: string; role: string; }
export interface AuthStatus { user: Me | null; }
export interface ApiError { code: string; message: string; status: number; }

export function toApiError(e: unknown): ApiError {
  if (e instanceof HttpErrorResponse) {
    const err = (e.error as { error?: { code: string; message: string; ref?: string } } | null)?.error;
    // The reference finds the request in the server log; show it unless the message already gives it.
    const ref = err?.ref ?? e.headers?.get('X-Ref') ?? null;
    const withRef = (m: string) => (ref && !m.includes(ref) ? `${m} (Reference ${ref})` : m);
    if (err) return { code: err.code, message: err.code === 'SERVER_ERROR' || e.status >= 500 ? withRef(err.message || 'Request failed.') : err.message || 'Request failed.', status: e.status };
    return { code: 'NETWORK', message: e.status === 0 ? 'The app is not reachable.' : withRef(`Request failed (${e.status}).`), status: e.status };
  }
  return { code: 'UNKNOWN', message: String(e), status: 0 };
}

/** Who is signed in. The session itself is an HttpOnly cookie; this only mirrors it for the UI. */
@Injectable({ providedIn: 'root' })
export class Auth {
  private api = inject(Api);
  private router = inject(Router);
  readonly user = signal<Me | null>(null);
  private checked: Promise<AuthStatus> | null = null;

  /** Ask the server once per page load who is signed in. */
  status(force = false): Promise<AuthStatus> {
    if (!this.checked || force) {
      this.checked = firstValueFrom(this.api.get<AuthStatus>('auth/status')).then(s => { this.user.set(s.user); return s; });
      this.checked.catch(() => { this.checked = null; });
    }
    return this.checked;
  }

  async login(userName: string, password: string): Promise<void> {
    const me = await firstValueFrom(this.api.post<Me>('auth/login', { userName, password }));
    this.user.set(me);
    this.checked = Promise.resolve({ user: me });
  }

  async logout(): Promise<void> {
    try { await firstValueFrom(this.api.post('auth/logout', {})); } catch { /* signed out anyway */ }
    this.clear();
    await this.router.navigate(['/login']);
  }

  clear(): void {
    this.user.set(null);
    this.checked = null;
  }
}

/** A 401 means the session ended (idle or 8 hours): back to the sign-in page. */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(Auth);
  const router = inject(Router);
  return next(req).pipe(
    catchError((e: unknown) => {
      if (e instanceof HttpErrorResponse && e.status === 401 && !req.url.includes('/auth/')) {
        auth.clear();
        void router.navigate(['/login'], { queryParams: { next: router.url } });
      }
      return throwError(() => e);
    }),
  );
};

export const authGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(Auth);
  const router = inject(Router);
  try {
    const s = await auth.status();
    if (s.user) return true;
  } catch { /* not reachable: the login page says so */ }
  return router.createUrlTree(['/login'], { queryParams: { next: state.url } });
};
