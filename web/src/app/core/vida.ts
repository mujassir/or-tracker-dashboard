import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Api } from './api';

/** VIDA's login settings, from this app's server (/api/auth/config). Nothing secret. */
export interface VidaConfig {
  enabled: boolean;
  loginUrl: string | null;
  userNameField: string; passwordField: string; userNameAsNumber: boolean;
  setupIdField: string; setupId: string; projectIdField: string; projectId: number;
  extraFields: Record<string, string>;
  tokenField: string;
  timeoutSeconds: number;
  /** How the server checks VIDA tokens: signature, VIDA check, expiry only (unsafe), off (refused). */
  tokenCheck: string;
  otp: { enabled: boolean; mode: string; verifyUrl: string | null; otpField: string; requiredFlags: string[]; carryFields: string[] };
}

/** One call to VIDA from this browser, for the profile and the server log. No password, code or token in it. */
export interface VidaTrace {
  step: string; url: string; sent: string[]; status: number | null; reason: string | null; contentType: string | null;
  bytes: number; elapsedMs: number; answerFields: string[]; message: string | null; error: string | null; at?: string;
}

export type VidaOutcome =
  | { kind: 'token'; token: string; trace: VidaTrace }
  | { kind: 'otp'; carry: Record<string, string>; message: string | null; trace: VidaTrace }
  | { kind: 'refused'; message: string | null; trace: VidaTrace }
  | { kind: 'unreachable'; message: string; trace: VidaTrace };

const TRACE_KEY = 'ortracker.vidaTrace';
const MESSAGE_NAMES = ['message', 'errorMessage', 'error', 'msg', 'description', 'errorDescription', 'title', 'detail'];
const FAIL_FLAGS = ['isSuccess', 'success', 'succeeded', 'isAuthenticated', 'authenticated', 'isValid', 'valid', 'isValidUser'];
const TOKEN_NAMES = ['access_token', 'accessToken', 'token'];

/** A name never shown: tokens, passwords, keys, sessions. */
function isSecret(name: string): boolean {
  return /token|password|passwd|secret|hash|session|finger|(^|[^a-z])(pin|key|pwd|salt)([^a-z]|$)/i.test(name);
}

/** Every value of a JSON answer as "a.b[0].c" → text. */
function flatten(v: unknown, path = '', out: [string, string][] = [], depth = 0): [string, string][] {
  if (depth > 6) return out;
  if (Array.isArray(v)) v.slice(0, 100).forEach((x, i) => flatten(x, `${path}[${i}]`, out, depth + 1));
  else if (v !== null && typeof v === 'object') for (const [k, x] of Object.entries(v)) flatten(x, path ? `${path}.${k}` : k, out, depth + 1);
  else out.push([path, v === null || v === undefined ? '' : String(v)]);
  return out;
}
const leaf = (path: string) => path.slice(path.lastIndexOf('.') + 1).replace(/\[\d+\]$/, '');

/**
 * Signs in at VIDA from this browser: the login (user id, password, hospital) and VIDA's one-time code step. Every call keeps a
 * trace (the last one is shown on the profile) and is reported to this app's server for its log, without the password, code or token.
 */
@Injectable({ providedIn: 'root' })
export class VidaClient {
  private api = inject(Api);
  private cfg: Promise<VidaConfig> | null = null;

  config(): Promise<VidaConfig> {
    if (!this.cfg) {
      this.cfg = firstValueFrom(this.api.get<{ vida: VidaConfig }>('auth/config')).then(r => r.vida);
      this.cfg.catch(() => { this.cfg = null; });
    }
    return this.cfg;
  }

  /** The login request, as VIDA wants it: extra fields, the hospital, the user (a number when it is one) and the password. */
  private body(c: VidaConfig, userId: string, password: string | null): Record<string, unknown> {
    const b: Record<string, unknown> = { ...c.extraFields };
    if (c.setupIdField && c.setupId) b[c.setupIdField] = c.setupId;
    if (c.projectIdField && c.projectId > 0) b[c.projectIdField] = c.projectId;
    b[c.userNameField] = c.userNameAsNumber && /^\d{1,15}$/.test(userId) ? Number(userId) : userId;
    if (password !== null) b[c.passwordField] = password;
    return b;
  }

  async login(userId: string, password: string): Promise<VidaOutcome> {
    const c = await this.config();
    return this.send(c, 'sign-in', c.loginUrl!, this.body(c, userId, password), userId);
  }

  /** The one-time code: to VIDA's verify URL with the first answer's references, or (mode "resubmit") the login again plus the code. */
  async verifyOtp(userId: string, password: string, code: string, carry: Record<string, string>): Promise<VidaOutcome> {
    const c = await this.config();
    const resubmit = c.otp.mode.toLowerCase() === 'resubmit';
    const body = { ...this.body(c, userId, resubmit ? password : null), ...carry, [c.otp.otpField]: code };
    return this.send(c, 'OTP check', resubmit ? c.loginUrl! : c.otp.verifyUrl!, body, userId);
  }

  /** The last VIDA call of this browser, for the profile. */
  lastTrace(): VidaTrace | null {
    try { return JSON.parse(localStorage.getItem(TRACE_KEY) ?? 'null'); } catch { return null; }
  }

  /** Tells this app's server what happened at VIDA (its log and recent sign-ins). Never fails the sign-in. */
  report(userId: string, outcome: string, trace: VidaTrace | null): void {
    firstValueFrom(this.api.post('auth/attempt', { userName: userId, outcome, trace })).catch(() => { /* the log is best effort */ });
  }

  private async send(c: VidaConfig, step: string, url: string, body: Record<string, unknown>, userId: string): Promise<VidaOutcome> {
    const masked = new Set([c.passwordField, c.otp.otpField]);
    const trace: VidaTrace = {
      step, url, status: null, reason: null, contentType: null, bytes: 0, elapsedMs: 0, answerFields: [], message: null, error: null,
      at: new Date().toISOString(),
      sent: Object.entries(body).map(([k, v]) => masked.has(k) ? `${k}=(${String(v).length} characters)` : isSecret(k) ? `${k}=(hidden)` : `${k}=${JSON.stringify(v)}`),
    };
    const done = <T extends VidaOutcome>(o: T): T => { localStorage.setItem(TRACE_KEY, JSON.stringify(o.trace)); return o; };
    const unreachable = (message: string) => {
      trace.error = message;
      this.report(userId, 'vida-unreachable', trace);
      return done({ kind: 'unreachable', message, trace } as const);
    };

    // A page on HTTPS may not call an HTTP address: the browser blocks it before it leaves.
    if (location.protocol === 'https:' && url.startsWith('http:'))
      return unreachable(`This site is on HTTPS and VIDA's login is on HTTP (${url}): the browser blocks it (mixed content). VIDA needs an HTTPS address.`);

    const started = performance.now();
    const abort = new AbortController();
    const timer = setTimeout(() => abort.abort(), Math.max(1, c.timeoutSeconds) * 1000);
    let res: Response;
    try {
      res = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body),
                               mode: 'cors', credentials: 'omit', cache: 'no-store', signal: abort.signal });
    } catch (e) {
      trace.elapsedMs = Math.round(performance.now() - started);
      return unreachable(abort.signal.aborted
        ? `VIDA did not answer within ${c.timeoutSeconds} s (${url}).`
        : `The browser could not reach VIDA at ${url}. The network, VIDA not allowing this site (CORS, for ${location.origin}), or its certificate. (${e instanceof Error ? e.message : String(e)})`);
    } finally { clearTimeout(timer); }

    const text = await res.text().catch(() => '');
    let json: unknown = undefined;
    try { json = text ? JSON.parse(text) : undefined; } catch { /* not JSON */ }
    const fields = json === undefined ? [] : flatten(json);
    const find = (names: string[]) => fields.find(([k, v]) => names.some(n => n.toLowerCase() === leaf(k).toLowerCase()) && v !== '')?.[1] ?? null;
    Object.assign(trace, {
      status: res.status, reason: res.statusText || null, contentType: res.headers.get('content-type'), bytes: text.length,
      elapsedMs: Math.round(performance.now() - started), answerFields: fields.map(([k]) => k), message: find(MESSAGE_NAMES),
    });

    if (res.status >= 500) return unreachable(`VIDA failed (HTTP ${res.status}${trace.message ? ': ' + trace.message : ''}).`);
    if (!res.ok || json === undefined) {
      this.report(userId, 'vida-refused', trace);
      return done({ kind: 'refused', message: trace.message, trace } as const);
    }

    // A one-time code wanted: checked first, as such an answer often also says "not successful (yet)".
    const isTrue = (k: string, v: string) => c.otp.requiredFlags.some(f => f.toLowerCase() === leaf(k).toLowerCase()) && v.toLowerCase() === 'true';
    if (c.otp.enabled && fields.some(([k, v]) => isTrue(k, v))) {
      const carry: Record<string, string> = {};
      for (const [k, v] of fields) if (v && c.otp.carryFields.some(f => f.toLowerCase() === leaf(k).toLowerCase())) carry[leaf(k)] ??= v;
      this.report(userId, 'otp-required', trace);
      return done({ kind: 'otp', carry, message: trace.message, trace } as const);
    }
    if (fields.some(([k, v]) => FAIL_FLAGS.some(f => f.toLowerCase() === leaf(k).toLowerCase()) && v.toLowerCase() === 'false')) {
      this.report(userId, step === 'OTP check' ? 'otp-wrong' : 'vida-refused', trace);
      return done({ kind: 'refused', message: trace.message, trace } as const);
    }
    const token = find([c.tokenField, ...TOKEN_NAMES]);
    if (!token || token.split('.').length !== 3) {
      trace.error = `VIDA answered without a token in "${c.tokenField}".`;
      this.report(userId, 'token-missing', trace);
      return done({ kind: 'refused', message: trace.error, trace } as const);
    }
    this.report(userId, 'signed-in-at-vida', trace);
    return done({ kind: 'token', token, trace } as const);
  }
}
