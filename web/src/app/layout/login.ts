import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Auth, OtpNeeded, toApiError, NoRole, SignInError } from '../core/auth';

@Component({
  selector: 'v-login',
  imports: [FormsModule],
  template: `
    <div class="wrap">
    <div class="brand"><span class="mark" aria-hidden="true"><svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="3" width="7" height="9" rx="1.5"/><rect x="14" y="3" width="7" height="5" rx="1.5"/><rect x="14" y="12" width="7" height="9" rx="1.5"/><rect x="3" y="16" width="7" height="5" rx="1.5"/></svg></span><span>OR Tracker<small>Patient journey</small></span></div>
    @if (noRole(); as n) {
      <!-- Signed in at VIDA, but no role of theirs is listed for this app. -->
      <section class="card box" role="alert" aria-labelledby="norole-title">
        <h1 id="norole-title">You can't use OR Tracker yet</h1>
        <p class="muted lead">{{ noRoleMessage() }}</p>
        <p class="small">Signed in as <strong>{{ n.name || 'HIS user' }}</strong>&nbsp;<span class="faint">(user ID {{ n.userId }})</span>.</p>
        <div class="roles">
          <h2>Your roles for this hospital</h2>
          @if (rolesHere(n).length) {
            <ul>@for (r of rolesHere(n); track $index) { <li><span>{{ r.roleName || 'Role' }}</span><code>{{ r.roleId }}</code></li> }</ul>
          } @else { <p class="faint small">None.</p> }
          @if (rolesElsewhere(n).length) {
            <h2>Roles in other hospitals <span class="faint">(these don't count here)</span></h2>
            <ul>@for (r of rolesElsewhere(n); track $index) { <li><span>{{ r.roleName || 'Role' }} <span class="faint">· hospital {{ r.projectId }}</span></span><code>{{ r.roleId }}</code></li> }</ul>
          }
        </div>
        <p class="faint small">When you contact IT, give them your user ID and these roles.</p>
        <button class="btn primary" type="button" (click)="backFromNoRole()">Use another account</button>
      </section>
    } @else if (otp(); as o) {
      <!-- Step 2: VIDA sent a one-time code. The password stays in this page only, for "resubmit" mode and for a new code. -->
      <form class="card box" (submit)="verify($event)">
        <h1>Enter the code</h1>
        <p class="muted lead">{{ o.message || 'A one-time code was sent to you. Enter it to finish signing in.' }}</p>
        <label>One-time code
          <input name="otp" [(ngModel)]="code" autocomplete="one-time-code" inputmode="numeric" maxlength="12" required autofocus />
        </label>
        @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }
        <button class="btn primary" type="submit" [disabled]="busy()">{{ busy() ? 'Checking…' : 'Verify and sign in' }}</button>
        <div class="row links">
          <button type="button" class="link" (click)="resend()" [disabled]="busy()">Send a new code</button>
          <span class="spacer"></span>
          <button type="button" class="link" (click)="back()" [disabled]="busy()">Use another account</button>
        </div>
        <p class="faint small">Signing in as {{ userName }}.</p>
      </form>
    } @else {
      <form class="card box" (submit)="submit($event)">
        <h1>Sign in</h1>
        <p class="muted lead">Sign in with your HIS user ID and password.</p>
        @if (reason()) { <p class="notice warn" role="status">You were signed out: {{ reason() }}</p> }
        <label>User ID <input name="u" [(ngModel)]="userName" autocomplete="username" required /></label>
        <label>Password <input name="p" type="password" [(ngModel)]="password" autocomplete="current-password" required /></label>
        @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }
        <button class="btn primary" type="submit" [disabled]="busy()">{{ busy() ? 'Signing in…' : 'Sign in' }}</button>
      </form>
    }
    </div>
  `,
  styles: `
    :host { position: relative; display: grid; place-items: center; min-height: 100vh; padding: 24px; box-sizing: border-box; overflow: hidden; }
    :host::before { content: ""; position: absolute; inset: -20% -10% auto; height: 70%; pointer-events: none;
                    background: radial-gradient(600px 320px at 30% 40%, var(--accent-soft), transparent 70%), radial-gradient(520px 300px at 75% 30%, var(--bg-grad-2), transparent 70%); }
    .wrap { position: relative; width: min(420px, 100%); display: grid; gap: 18px; }
    .brand { display: flex; align-items: center; gap: 12px; justify-content: center; font-weight: 750; font-size: 16px; letter-spacing: -0.01em; }
    .brand small { display: block; font-size: 12px; font-weight: 550; color: var(--text-3); letter-spacing: .01em; }
    .mark { width: 42px; height: 42px; border-radius: 12px; display: grid; place-items: center; color: #fff; background: var(--mark-grad);
            box-shadow: inset 0 1px 0 rgba(255,255,255,.25), 0 8px 20px -8px rgba(220, 38, 38, .6); }
    .box { display: grid; gap: 16px; padding: 30px 30px 26px; margin: 0; border-radius: var(--radius-lg); box-shadow: var(--shadow-lg); }
    h1 { font-size: 22px; margin: 0; }
    p { margin: 0; }
    .lead { margin-top: -10px; }
    label { display: grid; gap: 6px; font-size: 13px; font-weight: 600; color: var(--text-2); }
    input { width: 100%; min-height: 40px; }
    .btn.primary { min-height: 40px; width: 100%; font-size: 14.5px; }
    input[name=otp] { font-size: 20px; letter-spacing: .3em; text-align: center; font-variant-numeric: tabular-nums; }
    .links { margin-top: -4px; }
    .roles { display: grid; gap: 8px; padding: 12px 14px; border: 1px solid var(--border); border-radius: 10px; background: var(--surface-2, transparent); }
    .roles h2 { font-size: 12px; font-weight: 650; text-transform: uppercase; letter-spacing: .06em; color: var(--text-3); margin: 4px 0 0; }
    .roles ul { list-style: none; margin: 0; padding: 0; display: grid; gap: 4px; }
    .roles li { display: flex; justify-content: space-between; gap: 12px; font-size: 14px; }
    .roles code { font-size: 12px; color: var(--text-3); }
    .link { all: unset; cursor: pointer; color: var(--accent-strong); font-size: 13px; font-weight: 550; border-radius: 4px; }
    .link:hover { text-decoration: underline; }
    .link:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .link[disabled] { opacity: .5; cursor: default; }
  `,
})
export class Login {
  private auth = inject(Auth);
  private router = inject(Router);
  private route = inject(ActivatedRoute);
  userName = '';
  password = '';
  code = '';
  busy = signal(false);
  error = signal<string | null>(null);
  /** VIDA's one-time code step, when it asked for one. */
  otp = signal<OtpNeeded | null>(null);
  /** Signed in at VIDA, but none of the user's roles may use this app: who they are and their roles. */
  noRole = signal<NoRole | null>(null);
  noRoleMessage = signal('');
  rolesHere = (n: NoRole) => n.roles.filter(r => r.thisHospital);
  rolesElsewhere = (n: NoRole) => n.roles.filter(r => !r.thisHospital);
  backFromNoRole(): void { this.noRole.set(null); this.userName = ''; this.password = ''; this.error.set(null); }

  /** Shows the no-role panel for a NO_ROLE refusal; true when it did. */
  private showNoRole(err: unknown): boolean {
    if (!(err instanceof SignInError) || err.code !== 'NO_ROLE' || !err.noRole) return false;
    this.otp.set(null); this.password = ''; this.code = '';
    this.noRoleMessage.set(err.message);
    this.noRole.set(err.noRole);
    return true;
  }

  /** Why the last session ended, when the server said (a refused VIDA token). */
  reason = signal<string | null>(this.route.snapshot.queryParamMap.get('reason'));

  async submit(e: Event): Promise<void> {
    e.preventDefault();
    this.busy.set(true); this.error.set(null); this.reason.set(null);
    try {
      const step = await this.auth.login(this.userName.trim(), this.password);
      if (step) { this.code = ''; this.otp.set(step); return; }
      await this.done();
    } catch (err) { if (!this.showNoRole(err)) { this.error.set(toApiError(err).message); this.password = ''; } }
    finally { this.busy.set(false); }
  }

  async verify(e: Event): Promise<void> {
    e.preventDefault();
    const o = this.otp();
    if (!o) return;
    if (!this.code.trim()) { this.error.set('Enter the code you received.'); return; }
    this.busy.set(true); this.error.set(null);
    try {
      const again = await this.auth.verifyOtp(this.userName.trim(), this.password, this.code.trim(), o);
      if (again) { this.otp.set(again); this.error.set('VIDA asked for a new code.'); this.code = ''; return; }
      await this.done();
    } catch (err) {
      if (this.showNoRole(err)) return;
      const a = toApiError(err);
      this.code = '';
      if (a.code !== 'OTP_INVALID') { this.back(); }
      this.error.set(a.message);
    } finally { this.busy.set(false); }
  }

  /** A new code: the first step again, with the password kept on this page. */
  async resend(): Promise<void> {
    this.busy.set(true); this.error.set(null);
    try {
      const step = await this.auth.login(this.userName.trim(), this.password);
      if (step) { this.otp.set(step); this.code = ''; return; }
      await this.done();
    } catch (err) { this.error.set(toApiError(err).message); }
    finally { this.busy.set(false); }
  }

  back(): void { this.otp.set(null); this.password = ''; this.code = ''; this.error.set(null); }


  private async done(): Promise<void> {
    this.password = ''; this.code = ''; this.otp.set(null);
    const next = this.route.snapshot.queryParamMap.get('next');
    await this.router.navigateByUrl(next && next.startsWith('/') && !next.startsWith('//') ? next : '/doctors');
  }
}
