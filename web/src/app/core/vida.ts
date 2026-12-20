import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Api } from './api';

/** What the sign-in page needs to know about VIDA, from this app's server. */
export interface VidaConfig {
  enabled: boolean;
  /** How the server checks VIDA tokens: signature, VIDA check, expiry only (unsafe), off (refused). */
  tokenCheck: string;
}

/** One call the server made to VIDA, for the profile. No password, code or token in it. */
export interface VidaTrace {
  step: string; url: string; sent: string[]; status: number | null; reason: string | null; contentType: string | null;
  bytes: number; elapsedMs: number; answerFields: string[]; message: string | null; error: string | null;
}

/** VIDA's token, or the one-time code step (carry: what to send back with the code). */
export interface VidaSignIn { token: string | null; otpRequired: boolean; message: string | null; carry: Record<string, string> | null; }

/**
 * Sign-in at VIDA, through this app's API: the server calls VIDA, never this browser, so an HTTPS page works with an HTTP VIDA.
 * A refusal (REFUSED, OTP_INVALID) or VIDA not reachable (VIDA_UNAVAILABLE) is an API error.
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

  login(userName: string, password: string): Promise<VidaSignIn> {
    return firstValueFrom(this.api.post<VidaSignIn>('auth/vida/login', { userName, password }));
  }

  verifyOtp(userName: string, password: string, code: string, carry: Record<string, string>): Promise<VidaSignIn> {
    return firstValueFrom(this.api.post<VidaSignIn>('auth/vida/otp', { userName, password, code, carry }));
  }

  /** Can the server reach VIDA? Any answer (a status) means yes. Admins only. */
  check(): Promise<VidaTrace> { return firstValueFrom(this.api.post<VidaTrace>('auth/vida/check', {})); }
}
