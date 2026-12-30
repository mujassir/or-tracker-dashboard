import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, firstValueFrom, throwError } from 'rxjs';
import { API, Api } from './api';
import { VidaClient, VidaSignIn } from './vida';
import { Viewing } from './viewing';

/** source: 'vida' for a HIS user (signed in at VIDA), 'settings' for the backup login. */
/**
 * role: 'admin' or 'doctor'. doctorId: the user's own HIS doctor. A doctor sees only that doctor's data; an admin who is also a
 * doctor sees it by default and can pick any other doctor.
 */
/** profile: the Profile page is open to them (an admin, with Auth:ProfilePage on). */
export interface Me { userName: string; displayName: string; role: string; source: 'vida' | 'settings'; doctorId?: number | null; profile?: boolean; modules?: Module[]; }
/** The pages a user has: surgeries ('or'), the emergency department ('er'). */
export type Module = 'or' | 'er';

/** A doctor (not an admin): sees the Doctor pages with their own data only. */
export const isDoctor = (u: Me | null | undefined): boolean => u?.role === 'doctor';
export const hasModule = (u: Me | null | undefined, m: Module): boolean => !!u && (u.modules ?? ['or']).includes(m);
/** Where a doctor starts: their OR dashboard, or the ER board of a doctor with the ER pages only. */
export const doctorHome = (u: Me | null | undefined): string => (hasModule(u, 'or') ? '/dashboard' : '/er-board');
/** What /er-board is called: an ER doctor's own dashboard, and the department's board for an admin. A doctor with both modules has two dashboards. */
export const erBoardName = (u: Me | null | undefined): string => (!isDoctor(u) ? 'ER Doctor Board' : hasModule(u, 'or') ? 'ER Dashboard' : 'Dashboard');
/** tokenError: why this browser's VIDA token was refused (expired, session too old, another hospital). */
export interface AuthStatus { user: Me | null; tokenError?: string | null; }
/** VIDA wants a one-time code before it signs the user in. carry: what VIDA's first answer gave to send back with the code. */
export interface OtpNeeded { otpRequired: true; message: string | null; carry: Record<string, string>; }
export interface ApiError { code: string; message: string; status: number; }

/** One of a user's HIS roles, as the server read them from SENTRY. */
export interface HisRoleInfo { roleId: number; roleName: string | null; scope: string; projectId: number | null; thisHospital: boolean; }

/** Signed in at VIDA, but none of the user's roles is listed for this app: who they are and every role they have. */
export interface NoRole { userId: string; name: string | null; projectId: number; roles: HisRoleInfo[]; }

/** A sign-in that did not work, with a code the sign-in page can act on (NO_ROLE: noRole says who and which roles). */
export class SignInError extends Error {
  constructor(readonly code: string, message: string, readonly noRole?: NoRole) { super(message); }
}

export function toApiError(e: unknown): ApiError {
  if (e instanceof HttpErrorResponse) {
    const err = (e.error as { error?: { code: string; message: string; ref?: string } } | null)?.error;
    // The reference finds the request in the server log; show it unless the message already gives it.
    const ref = err?.ref ?? e.headers?.get('X-Ref') ?? null;
    const withRef = (m: string) => (ref && !m.includes(ref) ? `${m} (Reference ${ref})` : m);
    if (err) return { code: err.code, message: err.code === 'SERVER_ERROR' || e.status >= 500 ? withRef(err.message || 'Request failed.') : err.message || 'Request failed.', status: e.status };
    // A refused VIDA token says why in X-Auth-Error.
    const why = e.headers?.get('X-Auth-Error');
    if (why) return { code: 'TOKEN_REFUSED', message: why, status: e.status };
    return { code: 'NETWORK', message: e.status === 0 ? 'The app is not reachable.' : withRef(`Request failed (${e.status}).`), status: e.status };
  }
  if (e instanceof SignInError) return { code: e.code, message: e.message, status: 0 };
  return { code: 'UNKNOWN', message: e instanceof Error ? e.message : String(e), status: 0 };
}

const TOKEN_KEY = 'ortracker.vidaToken';

/**
 * Who is signed in. A HIS user signs in at VIDA through the API; VIDA's token is kept here (local storage, shared by the tabs)
 * and sent to the API with every request, which checks it. The backup login from settings uses an HttpOnly cookie instead.
 */
@Injectable({ providedIn: 'root' })
export class Auth {
  private api = inject(Api);
  private router = inject(Router);
  private vida = inject(VidaClient);
  private viewing = inject(Viewing);
  readonly user = signal<Me | null>(null);
  private checked: Promise<AuthStatus> | null = null;

  /** VIDA's token for this browser, or null. */
  get token(): string | null { return localStorage.getItem(TOKEN_KEY); }

  /** Ask the server once per page load who is signed in (by the VIDA token, or the cookie). */
  status(force = false): Promise<AuthStatus> {
    if (!this.checked || force) {
      this.checked = firstValueFrom(this.api.get<AuthStatus>('auth/status')).then(s => {
        if (!s.user && this.token) localStorage.removeItem(TOKEN_KEY); // a token the server no longer accepts
        this.user.set(s.user);
        this.pinDoctor(s.user);
        return s;
      });
      this.checked.catch(() => { this.checked = null; });
    }
    return this.checked;
  }

  /**
   * Signs in. A HIS user id (a number) signs in at VIDA, through the API; another name is the backup login from settings. Resolves null when signed
   * in, or with the one-time code step when VIDA asks for one: then call verifyOtp. Throws an API error or a SignInError with what went wrong.
   */
  async login(userName: string, password: string): Promise<OtpNeeded | null> {
    const c = await this.vida.config().catch(() => null);
    if (!c?.enabled || !/^\d+$/.test(userName)) {
      const me = await firstValueFrom(this.api.post<Me>('auth/login', { userName, password }));
      this.signedIn(me);
      return null;
    }
    return this.afterVida(await this.vida.login(userName, password));
  }

  async verifyOtp(userName: string, password: string, code: string, step: OtpNeeded): Promise<OtpNeeded | null> {
    return this.afterVida(await this.vida.verifyOtp(userName, password, code, step.carry));
  }

  private async afterVida(r: VidaSignIn): Promise<OtpNeeded | null> {
    if (r.otpRequired) return { otpRequired: true, message: r.message, carry: r.carry ?? {} };
    localStorage.setItem(TOKEN_KEY, r.token!);
    try {
      // The server checks the token now, so a refusal shows here and not on the next page.
      const me = await firstValueFrom(this.api.post<Me>('auth/session', {}));
      this.signedIn(me);
      return null;
    } catch (e) {
      localStorage.removeItem(TOKEN_KEY);
      const body = e instanceof HttpErrorResponse ? (e.error as { error?: { code?: string; message?: string } & NoRole } | null)?.error : null;
      if (body?.code === 'NO_ROLE')
        throw new SignInError('NO_ROLE', body.message ?? 'Your role is not set up to use OR Tracker.',
          { userId: body.userId, name: body.name, projectId: body.projectId, roles: body.roles ?? [] });
      const a = toApiError(e);
      throw new SignInError('TOKEN_REFUSED', `VIDA signed you in, but this app did not accept the sign-in: ${a.message}`);
    }
  }

  /** A doctor always views their own doctor (the server holds them to it too); an admin who is a doctor, until they pick another. */
  private pinDoctor(me: Me | null): void {
    if (!me?.doctorId) return;
    if (isDoctor(me) || !this.viewing.doctor()) this.viewing.set({ doctorId: me.doctorId, name: me.displayName });
  }

  /** Back to the user's own doctor (an admin who is a doctor). */
  viewSelf(): void { this.pinDoctor(this.user() && { ...this.user()!, role: 'doctor' }); }

  private signedIn(me: Me): void {
    this.viewing.clear(); // another user's choice must not carry over
    this.user.set(me);
    this.pinDoctor(me);
    this.checked = Promise.resolve({ user: me });
  }

  async logout(): Promise<void> {
    localStorage.removeItem(TOKEN_KEY);
    try { await firstValueFrom(this.api.post('auth/logout', {})); } catch { /* signed out anyway */ }
    this.clear();
    await this.router.navigate(['/login']);
  }

  clear(): void {
    this.user.set(null);
    this.checked = null;
  }

  /** The token was refused (expired, session too old): forget it. */
  dropToken(): void { localStorage.removeItem(TOKEN_KEY); }
}

/**
 * Sends VIDA's token with every request to this app's API, and handles a 401: the session ended (cookie: idle or 8 hours; VIDA
 * token: expired or refused). Back to the sign-in page, with the server's reason when it gave one.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(Auth);
  const router = inject(Router);
  const token = auth.token;
  if (token && req.url.startsWith(API + '/')) req = req.clone({ setHeaders: { Authorization: `Bearer ${token}` } });
  return next(req).pipe(
    catchError((e: unknown) => {
      if (e instanceof HttpErrorResponse && e.status === 401 && !req.url.includes('/auth/')) {
        const reason = e.headers?.get('X-Auth-Error');
        if (token) auth.dropToken();
        auth.clear();
        void router.navigate(['/login'], { queryParams: { next: router.url, ...(reason ? { reason } : {}) } });
      }
      return throwError(() => e);
    }),
  );
};

/** Pages of one module: a doctor without it goes to their own first page. */
export const moduleGuard = (m: Module): CanActivateFn => async () => {
  const auth = inject(Auth);
  const router = inject(Router);
  const s = await auth.status().catch(() => null);
  return !s?.user || hasModule(s.user, m) ? true : router.createUrlTree([doctorHome(s.user)]);
};

/** Admin/Director pages: a doctor goes to their own first page instead. */
export const adminGuard: CanActivateFn = async () => {
  const auth = inject(Auth);
  const router = inject(Router);
  const s = await auth.status().catch(() => null);
  return isDoctor(s?.user) ? router.createUrlTree([doctorHome(s?.user)]) : true;
};

/** The Profile page: admins only, and only when the server's Auth:ProfilePage is on. */
export const profileGuard: CanActivateFn = async () => {
  const auth = inject(Auth);
  const router = inject(Router);
  const s = await auth.status().catch(() => null);
  return s?.user?.profile ? true : router.createUrlTree(['/']);
};

export const authGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(Auth);
  const router = inject(Router);
  try {
    const s = await auth.status();
    if (s.user) return true;
    if (s.tokenError) return router.createUrlTree(['/login'], { queryParams: { next: state.url, reason: s.tokenError } });
  } catch { /* not reachable: the login page says so */ }
  return router.createUrlTree(['/login'], { queryParams: { next: state.url } });
};
