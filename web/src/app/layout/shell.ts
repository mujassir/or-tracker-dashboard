import { afterNextRender, Component, computed, DestroyRef, effect, ElementRef, inject, signal, untracked, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { Auth } from '../core/auth';
import { Period } from '../core/period';
import { Theme } from '../core/theme';
import { Viewing } from '../core/viewing';
import { Icon } from '../shared/icon';

interface NavItem { path: string; label: string; icon: string; }

const NAV: NavItem[] = [
  { path: '/doctors', label: 'Doctors', icon: 'doctors' },
  { path: '/dashboard', label: 'Dashboard', icon: 'dashboard' },
  { path: '/patients', label: 'Patients', icon: 'list' },
  { path: '/journey', label: 'Journey', icon: 'periods' },
];

/** The app frame: menu on the left, and a "viewing as" banner when the admin has picked a doctor. */
@Component({
  selector: 'v-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, Icon],
  template: `
    <a class="skip" href="#main">Skip to content</a>
    <div class="layout" [class.open]="menuOpen()">
      <nav class="side" aria-label="Menu">
        <a class="brand" routerLink="/doctors">
          <span class="mark" aria-hidden="true"><v-icon name="or-dashboard" [size]="20" /></span>
          <span class="word">OR Tracker<small>Patient journey</small></span>
        </a>
        <div class="nav-scroll">
          @for (i of nav; track i.path) {
            <a [routerLink]="i.path" routerLinkActive="active" (click)="menuOpen.set(false)">
              <v-icon [name]="i.icon" /><span>{{ i.label }}</span>
            </a>
          }
        </div>
        <div class="me">
          <span class="avatar" aria-hidden="true">{{ initials() }}</span>
          <span class="who"><strong>{{ auth.user()?.displayName }}</strong><small>{{ auth.user()?.userName }}</small></span>
          <button class="icon-btn" type="button" (click)="logout()" aria-label="Sign out" title="Sign out"><v-icon name="logout" /></button>
        </div>
      </nav>
      <div class="scrim" (click)="menuOpen.set(false)" aria-hidden="true"></div>

      <div class="main-col">
        <header class="ctx" #ctx>
          <button class="icon-btn menu" type="button" (click)="menuOpen.set(!menuOpen())" [attr.aria-expanded]="menuOpen()" aria-label="Menu"><v-icon name="menu" /></button>
          <div class="scope">
            @if (viewing.doctor(); as d) {
              <span class="viewing" role="status"><v-icon name="eye" [size]="16" /> Viewing as <strong>{{ d.name }}</strong></span>
            } @else {
              <span class="faint">No doctor selected. Pick one on the <a routerLink="/doctors">Doctors</a> page.</span>
            }
            @if (showPeriod()) {
              <div class="period" role="group" aria-label="Period" [class.invalid]="periodError()">
                <label>From <input #f type="date" [value]="period.range().from" (change)="apply(f.value, t.value)" [attr.aria-invalid]="periodError() ? true : null" /></label>
                <label>To <input #t type="date" [value]="period.range().to" (change)="apply(f.value, t.value)" [attr.aria-invalid]="periodError() ? true : null" /></label>
                @if (periodError(); as e) { <span class="bad err" role="alert">{{ e }}</span> }
              </div>
            }
            @if (viewing.doctor()) {
              <a class="btn" routerLink="/doctors">Switch doctor</a>
              <button class="btn" type="button" (click)="viewing.clear()">Stop viewing</button>
            }
          </div>
          <button class="icon-btn" type="button" (click)="theme.toggle()" [attr.aria-label]="theme.mode() === 'dark' ? 'Switch to light theme' : 'Switch to dark theme'">
            <v-icon [name]="theme.mode() === 'dark' ? 'sun' : 'moon'" />
          </button>
        </header>
        <main id="main" tabindex="-1"><router-outlet /></main>
      </div>
    </div>
  `,
  styles: `
    .skip { position: absolute; left: -999px; } .skip:focus { left: 8px; top: 8px; z-index: 30; background: var(--surface-solid); padding: 6px 10px; border-radius: 8px; }
    .layout { display: grid; grid-template-columns: 232px 1fr; min-height: 100vh; }
    .side { position: sticky; top: 0; height: 100vh; display: flex; flex-direction: column; padding: 16px 12px; box-sizing: border-box;
            background: var(--surface); backdrop-filter: blur(18px); border-right: 1px solid var(--border); z-index: 20; }
    .brand { display: flex; align-items: center; gap: 10px; padding: 4px 8px 12px; color: var(--text); text-decoration: none; }
    .brand:hover { text-decoration: none; }
    .mark { width: 36px; height: 36px; border-radius: 11px; display: grid; place-items: center; color: #dc2626; background: #fef2f2; border: 1px solid #fecaca; flex: none; }
    .word { font-size: 16px; font-weight: 800; letter-spacing: .02em; line-height: 1; }
    .word small { display: block; font-size: 10px; font-weight: 600; letter-spacing: .12em; text-transform: uppercase; color: var(--text-3); margin-top: 4px; }
    .nav-scroll { flex: 1; overflow-y: auto; margin: 8px -4px 0; padding: 0 4px; }
    .nav-scroll a { display: flex; align-items: center; gap: 10px; padding: 7px 10px; margin: 1px 0; border-radius: 10px; color: var(--text-2); font-weight: 500; text-decoration: none; }
    .nav-scroll a v-icon { color: var(--text-3); }
    .nav-scroll a:hover { background: var(--surface-2); color: var(--text); }
    .nav-scroll a.active { background: var(--accent-soft); color: var(--accent-strong); font-weight: 600; }
    .nav-scroll a.active v-icon { color: var(--accent); }
    .me { display: flex; align-items: center; gap: 10px; padding: 12px 8px 4px; margin-top: 8px; border-top: 1px solid var(--border); }
    .avatar { width: 34px; height: 34px; border-radius: 50%; display: grid; place-items: center; flex: none; font-weight: 700; font-size: 13px; color: #fff;
              background: linear-gradient(135deg, var(--accent), #6366f1); }
    .who { display: flex; flex-direction: column; min-width: 0; flex: 1; line-height: 1.25; }
    .who strong { font-size: 13.5px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .who small { color: var(--text-3); font-size: 12px; }
    .icon-btn { width: 36px; height: 36px; flex: none; display: grid; place-items: center; border-radius: 10px; border: 1px solid var(--border); background: var(--surface-solid);
                color: var(--text-2); cursor: pointer; }
    .icon-btn:hover { color: var(--accent); border-color: var(--accent); }
    /* A column the height of the window, so a page can fill it down to the bottom (the journey wizard does). */
    .main-col { min-width: 0; display: flex; flex-direction: column; min-height: 100vh; }
    .ctx { position: sticky; top: 0; z-index: 10; display: flex; gap: 12px; align-items: center; padding: 12px 28px; min-height: 38px;
           background: var(--surface); backdrop-filter: blur(18px); border-bottom: 1px solid var(--border); }
    .scope { display: flex; gap: 8px; flex-wrap: wrap; align-items: center; flex: 1; min-width: 0; }
    .viewing { display: inline-flex; align-items: center; gap: 6px; padding: 6px 12px; border-radius: 999px; background: var(--accent-soft); color: var(--accent-strong); font-size: 13px; }
    .period { display: inline-flex; align-items: center; gap: 10px; flex-wrap: wrap; padding: 3px 10px; border: 1px solid var(--border); border-radius: 999px; background: var(--surface-solid); }
    .period label { display: inline-flex; align-items: center; gap: 6px; font-size: 12.5px; font-weight: 500; color: var(--text-3); }
    .period input { padding: 3px 6px; font-size: 13px; border-width: 1px; border-radius: 8px; }
    .period.invalid { border-color: var(--bad); }
    .period .err { font-size: 12px; }
    main { flex: 1; display: flex; flex-direction: column; --main-pad-b: 48px; padding: 24px 28px var(--main-pad-b); }
    .menu, .scrim { display: none; }
    @media (max-width: 900px) {
      .layout { grid-template-columns: 1fr; }
      .side { position: fixed; left: 0; width: 240px; transform: translateX(-100%); transition: transform .2s; }
      .layout.open .side { transform: none; }
      .layout.open .scrim { display: block; position: fixed; inset: 0; background: rgba(0,0,0,.3); z-index: 15; }
      .menu { display: grid; }
      main { padding: 16px; --main-pad-b: 16px; }
      .ctx { padding: 10px 16px; }
    }
  `,
})
export class Shell {
  auth = inject(Auth);
  theme = inject(Theme);
  viewing = inject(Viewing);
  period = inject(Period);
  private router = inject(Router);
  menuOpen = signal(false);
  nav = NAV;
  private ctx = viewChild<ElementRef<HTMLElement>>('ctx');

  constructor() {
    // The top bar's height as --ctx-h, so a page can pin something just below it (the journey graph). It grows when the bar wraps.
    afterNextRender(() => {
      const el = this.ctx()?.nativeElement;
      if (!el || typeof ResizeObserver === 'undefined') return;
      const set = () => document.documentElement.style.setProperty('--ctx-h', `${el.offsetHeight}px`);
      const ro = new ResizeObserver(set);
      ro.observe(el);
      set();
      this.destroyRef.onDestroy(() => ro.disconnect());
    });
  }
  private destroyRef = inject(DestroyRef);
  initials = computed(() => (this.auth.user()?.displayName ?? '?').split(' ').map(p => p[0]).slice(0, 2).join('').toUpperCase());

  /** The period applies to the Doctors, Dashboard and Patients screens; a journey is one patient's whole story. */
  private url = toSignal(this.router.events.pipe(filter(e => e instanceof NavigationEnd), map(() => this.router.url)), { initialValue: this.router.url });
  showPeriod = computed(() => /^\/(doctors|dashboard|patients)(\/|\?|$)/.test(this.url()));
  periodError = signal<string | null>(null);
  private clearError = effect(() => { this.url(); untracked(() => this.periodError.set(null)); });

  apply(from: string, to: string): void { this.periodError.set(this.period.set(from, to)); }

  logout(): void {
    this.viewing.clear();
    void this.auth.logout();
  }
}
