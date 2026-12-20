import { Component, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { VidaClient, VidaTrace } from '../core/vida';
import { Icon } from '../shared/icon';

interface Field { name: string; value: string; }
interface ProfileRole { scope: 'global' | 'hospital' | 'vida'; projectId: number | null; roleId: number | null; roleName: string | null; thisHospital: boolean; matches: string[]; }
export interface Profile {
  userName: string; displayName: string; source: 'vida' | 'settings'; appRole: string; signedInAt: string | null;
  memberId: number | null; setupId: string | null; projectId: number;
  vida: Field[]; member: Field[]; roles: ProfileRole[];
  doctor: { doctorId: number; doctorName: string | null; isActive: boolean | null } | null;
  access: { wouldBe: 'admin' | 'doctor' | 'none'; enforced: boolean; adminRoles: string[]; doctorRoles: string[] };
  errors: string[];
  memberLookup: string | null;
  tokenExpires: string | null;
  tokenCheck: string | null;
  sentryParts: { part: string; elapsedMs: number; rows: number; error: string | null }[];
  sentryColumns: Record<string, string[]>;
  recentSignIns: SignInAttempt[];
  elapsedMs: number;
}
interface SignInAttempt {
  time: string; userName: string; via: string; outcome: string; memberId: number | null; memberLookup: string | null;
  trace: VidaTrace | null; remoteIp: string | null; userAgent: string | null;
}
/**
 * The signed-in user: who they are, what VIDA said at sign-in, their SENTRY record and roles, and which of the role lists in
 * settings they match. A first version, to check HIS sign-in against real users.
 */
@Component({
  selector: 'v-profile',
  imports: [Icon],
  template: `
    <div class="head">
      <div>
        <h1>Profile</h1>
        <p class="muted">Your account as OR Tracker and HIS know it.</p>
      </div>
      <div class="row">
        <button type="button" class="btn" (click)="load()" [disabled]="busy()"><v-icon name="refresh" [size]="16" /> Refresh</button>
      </div>
    </div>

    @if (error()) { <p class="notice bad" role="alert">{{ error() }} <button type="button" class="btn sm" (click)="load()">Try again</button></p> }
    @if (busy() && !p()) { <p class="faint small" role="status"><span class="spinner" aria-hidden="true"></span> Reading your profile from HIS…</p> }

    @if (p(); as p) {
      @for (e of p.errors; track e) { <p class="notice warn">{{ e }}</p> }

      <section class="card">
        <h2>Account</h2>
        <dl class="kv">
          <dt>Name</dt><dd>{{ p.displayName }}</dd>
          <dt>User name</dt><dd>{{ p.userName }}</dd>
          <dt>Signed in with</dt>
          <dd>@if (p.source === 'vida') { <span class="chip info">HIS (VIDA)</span> } @else { <span class="chip warn">Backup login (settings)</span> }</dd>
          <dt>Role in OR Tracker</dt><dd class="cap">{{ p.appRole || '—' }}</dd>
          <dt>Signed in at</dt><dd>{{ when(p.signedInAt) }}</dd>
          @if (p.tokenExpires) { <dt>VIDA token expires</dt><dd>{{ p.tokenExpires }}</dd> }
          @if (p.source === 'vida') {
            <dt>HIS member id</dt><dd>{{ p.memberId ?? 'Not found' }}</dd>
            <dt>Hospital</dt><dd>Setup {{ p.setupId || '—' }}, project {{ p.projectId || '—' }}</dd>
            <dt>HIS doctor</dt>
            <dd>@if (p.doctor; as d) { {{ d.doctorName }} <span class="faint">(doctor {{ d.doctorId }}{{ d.isActive === false ? ', inactive' : '' }})</span> } @else { <span class="faint">Not linked to a HIS doctor</span> }</dd>
          }
        </dl>
        @if (p.source === 'settings') {
          <p class="faint small">A login from appsettings.json (<code>Auth</code>), not a HIS user: its role comes from the settings, and there is no HIS record to show.</p>
        }
      </section>

      @if (p.source === 'vida') {
        <section class="card">
          <h2>Access by role</h2>
          <p class="muted small">
            By the role lists in settings (<code>Vida:AdminRoles</code>, <code>Vida:DoctorRoles</code>) you are
            <strong class="cap">{{ p.access.wouldBe === 'none' ? 'neither admin nor doctor' : p.access.wouldBe }}</strong>.
            Only roles that are global or for this hospital count; admin wins over doctor.
            @if (p.access.enforced) { Users with neither role cannot sign in. Role changes in HIS apply within 5 minutes. }
            @else { Not enforced (<code>Vida:EnforceRoles</code> is off): everyone who signs in with HIS is an admin. }
          </p>
          <p class="faint small">Admin roles: {{ list(p.access.adminRoles) }} · Doctor roles: {{ list(p.access.doctorRoles) }}</p>

          @if (p.roles.length) {
            <div class="table-wrap">
              <table class="data">
                <thead><tr><th>Kind</th><th>Hospital</th><th class="num">Role id</th><th>Role</th><th>Matches</th></tr></thead>
                <tbody>
                  @for (r of p.roles; track $index) {
                    <tr [class.other]="!r.thisHospital">
                      <td>{{ scope(r.scope) }}</td>
                      <td>{{ r.scope === 'hospital' ? (r.projectId ?? '—') + (r.thisHospital ? ' (this one)' : '') : '—' }}</td>
                      <td class="num">{{ r.roleId ?? '—' }}</td>
                      <td>{{ r.roleName || '—' }}</td>
                      <td>
                        @for (m of r.matches; track m) { <span class="chip good cap">{{ m }}</span> }
                        @if (!r.matches.length) { <span class="faint">—</span> }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          } @else {
            <p class="faint small">No roles found.</p>
          }
        </section>

        <div class="grid two">
          <section class="card">
            <h2>HIS user record</h2>
            <p class="faint small">SENTRY <code>SEC_Member</code>, read now. Passwords, PINs and similar fields are never shown.</p>
            @if (p.member.length) {
              <dl class="kv fields">
                @for (f of p.member; track f.name) { <dt>{{ f.name }}</dt><dd>{{ f.value || '—' }}</dd> }
              </dl>
            } @else { <p class="faint small">Nothing found.</p> }
          </section>

          <section class="card">
            <h2>VIDA token</h2>
            <p class="faint small">The claims of the VIDA token this browser sends, as the server read them. The token itself is never shown.</p>
            @if (p.vida.length) {
              <dl class="kv fields">
                @for (f of p.vida; track $index) { <dt>{{ f.name }}</dt><dd>{{ f.value || '—' }}</dd> }
              </dl>
            } @else { <p class="faint small">The token has no claims to show.</p> }
          </section>
        </div>
      }

      <h2 class="section">Diagnostics</h2>
      <p class="faint small">For investigating sign-in and HIS problems. Built in {{ p.elapsedMs }} ms.</p>

      <section class="card">
        <div class="row between">
          <h2>Sign-in at VIDA</h2>
          <button type="button" class="btn sm" (click)="checkVida()" [disabled]="vidaChecking()">{{ vidaChecking() ? 'Checking…' : 'Check VIDA from the server' }}</button>
        </div>
        <p class="faint small">The server signs HIS users in at VIDA; the browser never calls VIDA. Your last sign-in there since the app started (no password, code or token).</p>
        <dl class="kv fields">
          @if (p.source === 'vida') { <dt>Member found by</dt><dd>{{ p.memberLookup || '—' }}</dd> }
          <dt>Token check on the server</dt><dd [class.bad]="p.tokenCheck === 'expiry only' || p.tokenCheck === 'off'">{{ p.tokenCheck || '—' }}</dd>
        </dl>
        @if (lastVidaCall(p); as t) {
          <dl class="trace">@for (f of traceFields(t); track f.name) { <dt>{{ f.name }}</dt><dd [class.bad]="f.bad">{{ f.value || '—' }}</dd> }</dl>
        } @else { <p class="faint small">None since the app started.</p> }
        @if (vidaCheck(); as b) { <p class="notice" [class.bad]="!b.ok" [class.good]="b.ok">{{ b.text }}</p> }
      </section>

      @if (p.sentryParts.length || objectKeys(p.sentryColumns).length) {
        <section class="card">
          <h2>SENTRY reads</h2>
          @if (p.sentryParts.length) {
            <div class="table-wrap">
              <table class="data">
                <thead><tr><th>Read</th><th class="num">Time</th><th class="num">Rows</th><th>Error</th></tr></thead>
                <tbody>
                  @for (x of p.sentryParts; track x.part) {
                    <tr><td>{{ x.part }}</td><td class="num">{{ x.elapsedMs }} ms</td><td class="num">{{ x.rows }}</td><td [class.bad]="x.error">{{ x.error || '—' }}</td></tr>
                  }
                </tbody>
              </table>
            </div>
          }
          <details>
            <summary>Columns the app's SQL login can see</summary>
            <dl class="kv fields">@for (t of objectKeys(p.sentryColumns); track t) { <dt>{{ t }}</dt><dd>{{ p.sentryColumns[t].join(', ') }}</dd> }</dl>
          </details>
        </section>
      }

      @if (p.recentSignIns.length) {
        <section class="card">
          <h2>Recent sign-ins on this server</h2>
          <p class="faint small">The last {{ p.recentSignIns.length }} attempts since the app started, newest first. Every attempt is also in the log file (AUDIT sign-in).</p>
          <div class="table-wrap">
            <table class="data attempts">
              <thead><tr><th>Time</th><th>User</th><th>Via</th><th>Outcome</th><th class="num">HTTP</th><th class="num">Time</th><th>Member</th><th>VIDA message / error</th><th>From</th></tr></thead>
              <tbody>
                @for (a of p.recentSignIns; track $index) {
                  <tr>
                    <td class="nowrap">{{ when(a.time) }}</td>
                    <td>{{ a.userName || '—' }}</td>
                    <td>{{ a.via }}</td>
                    <td><span class="chip" [class.good]="a.outcome === 'signed-in'" [class.info]="a.outcome === 'otp-required' || a.outcome === 'signed-in-at-vida'"
                              [class.bad]="a.outcome !== 'signed-in' && a.outcome !== 'otp-required' && a.outcome !== 'signed-in-at-vida'">{{ a.outcome }}</span></td>
                    <td class="num">{{ a.trace?.status ?? '—' }}</td>
                    <td class="num">{{ a.trace ? a.trace.elapsedMs + ' ms' : '—' }}</td>
                    <td [title]="a.memberLookup || ''">{{ a.memberId ?? '—' }}</td>
                    <td class="msg" [class.bad]="a.trace?.error">{{ a.trace?.error || a.trace?.message || '—' }}</td>
                    <td [title]="a.userAgent || ''">{{ a.remoteIp || '—' }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </section>
      }
    }
  `,
  styles: `
    .head { display: flex; justify-content: space-between; align-items: flex-start; gap: 16px; margin-bottom: 18px; flex-wrap: wrap; }
    .head .btn { display: inline-flex; align-items: center; gap: 6px; }
    .kv { display: grid; grid-template-columns: minmax(140px, max-content) minmax(0, 1fr); gap: 8px 20px; margin: 0; font-size: 14px; }
    .kv dt { color: var(--text-3); font-weight: 550; }
    .kv dd { margin: 0; overflow-wrap: anywhere; }
    .kv.fields { font-size: 13px; gap: 6px 16px; }
    .kv.fields dt { font-family: var(--mono, ui-monospace, monospace); font-size: 12.5px; }
    .cap { text-transform: capitalize; }
    .chip + .chip { margin-left: 6px; }
    tr.other td { color: var(--text-3); }
    h2.section { margin: 28px 0 4px; font-size: 18px; }
    .between { justify-content: space-between; margin-bottom: 4px; }
    .between h2 { margin: 0; }
    .trace { display: grid; grid-template-columns: minmax(140px, max-content) minmax(0, 1fr); gap: 6px 16px; font-size: 13px; margin-top: 6px; }
    .trace dt { color: var(--text-3); font-weight: 550; font-family: var(--mono, ui-monospace, monospace); font-size: 12.5px; }
    .trace dd { margin: 0; overflow-wrap: anywhere; }
    dd.bad, td.bad { color: var(--bad); }
    details { margin-top: 12px; }
    summary { cursor: pointer; font-size: 13px; color: var(--text-2); margin-bottom: 8px; }
    table.attempts { font-size: 13px; }
    .nowrap { white-space: nowrap; }
    td.msg { max-width: 360px; overflow-wrap: anywhere; }
    code { font-size: 12.5px; }
  `,
})
export class ProfilePage {
  private api = inject(Api);
  private vida = inject(VidaClient);
  readonly vidaCheck = signal<{ ok: boolean; text: string } | null>(null);
  readonly vidaChecking = signal(false);
  readonly p = signal<Profile | null>(null);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  constructor() { void this.load(); }

  async load(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try { this.p.set(await firstValueFrom(this.api.get<Profile>('auth/profile'))); }
    catch (e) { this.error.set(toApiError(e).message); }
    finally { this.busy.set(false); }
  }


  /** The user's last sign-in call to VIDA: the recent sign-ins are newest first. */
  lastVidaCall(p: Profile): VidaTrace | null {
    return p.recentSignIns.find(a => a.via === 'vida' && a.userName === p.userName && a.trace)?.trace ?? null;
  }

  /** Can the server call VIDA's login? It posts no user and no password (so no account is touched): any answer means it can. */
  async checkVida(): Promise<void> {
    this.vidaChecking.set(true); this.vidaCheck.set(null);
    try {
      const t = await this.vida.check();
      this.vidaCheck.set(t.status
        ? { ok: t.status < 500, text: `VIDA answered the server with HTTP ${t.status} in ${t.elapsedMs} ms at ${t.url}.` }
        : { ok: false, text: `The server could not call ${t.url}: ${t.error}` });
    } catch (e) { this.vidaCheck.set({ ok: false, text: toApiError(e).message }); }
    finally { this.vidaChecking.set(false); }
  }

  traceFields(t: VidaTrace): { name: string; value: string; bad?: boolean }[] {
    return [
      { name: 'Step', value: t.step },
      { name: 'POST', value: t.url },
      { name: 'Sent', value: t.sent.join(', ') },
      { name: 'HTTP', value: t.status ? `${t.status} ${t.reason ?? ''}` : '', bad: !t.status },
      { name: 'Time', value: `${t.elapsedMs} ms` },
      { name: 'Answer', value: t.bytes ? `${t.bytes} characters, ${t.contentType ?? 'no content type'}` : 'empty' },
      { name: 'VIDA message', value: t.message ?? '' },
      ...(t.error ? [{ name: 'Error', value: t.error, bad: true }] : []),
    ];
  }

  objectKeys(o: Record<string, unknown>): string[] { return Object.keys(o ?? {}); }

  scope(s: ProfileRole['scope']): string { return s === 'global' ? 'Global' : s === 'hospital' ? 'Hospital' : 'From VIDA'; }
  list(l: string[]): string { return l.length ? l.join(', ') : 'none set'; }
  when(iso: string | null): string { return iso ? new Date(iso).toLocaleString() : '—'; }
}
