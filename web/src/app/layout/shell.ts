import { afterNextRender, Component, computed, DestroyRef, effect, ElementRef, inject, signal, untracked, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { Auth, doctorHome, erBoardName, hasModule, isDoctor, Module } from '../core/auth';
import { Period } from '../core/period';
import { Preload } from '../core/preload';
import { Theme } from '../core/theme';
import { Viewing } from '../core/viewing';
import { Icon } from '../shared/icon';

interface NavItem { path: string; label: string; icon: string; }
interface NavGroup { label: string; module: Module; items: NavItem[]; }

const ER_BOARD: NavItem = { path: '/er-board', label: 'ER Doctor Board', icon: 'er-dashboard' };

/** Admin/Director: every doctor (their surgeries, their missed opportunities). Doctor: the pages of the doctor being viewed. */
const NAV: NavGroup[] = [
  {
    label: 'Admin/Director', module: 'or', items: [
      { path: '/management', label: 'KPI Dashboard', icon: 'profitability' },
      { path: '/doctors', label: 'Surgeries', icon: 'doctors' },
      { path: '/or-book', label: 'OR Book', icon: 'calendar' },
      { path: '/missed-doctors', label: 'Missed Opportunities', icon: 'bars' },
    ],
  },
  {
    label: 'Doctor', module: 'or', items: [
      { path: '/dashboard', label: 'Dashboard', icon: 'dashboard' },
      { path: '/doctor-or-book', label: 'OR Book', icon: 'calendar' },
      { path: '/missed', label: 'Missed opportunities', icon: 'eye-off' },
      { path: '/patients', label: 'Patients', icon: 'list' },
    ],
  },
  { label: 'Emergency', module: 'er', items: [{ path: '/er-kpi', label: 'ER Dashboard', icon: 'profitability' }, { path: '/er-doctors', label: 'ER Summary', icon: 'doctors' }, ER_BOARD] },
];

/** The app frame: menu on the left, and a "viewing as" banner when the admin has picked a doctor. */
@Component({
  selector: 'v-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, Icon],
  host: { '(document:keydown.escape)': 'menuOpen.set(false)' },
  template: `
    <a class="skip" href="#main">Skip to content</a>
    <div class="layout" [class.open]="menuOpen()" [class.rail]="rail()">
      <nav class="side" aria-label="Menu">
        <div class="brand-row">
          <a class="brand" [routerLink]="doctor() ? home() : '/doctors'" [attr.title]="rail() ? 'OR Tracker' : null">
            <span class="mark" aria-hidden="true"><v-icon name="or-dashboard" [size]="18" [stroke]="2" /></span>
            <span class="word">OR Tracker<small>Patient journey</small></span>
          </a>
          <button class="icon-btn close" type="button" (click)="menuOpen.set(false)" aria-label="Close menu"><v-icon name="close" /></button>
        </div>
        <div class="nav-scroll">
          @for (g of nav(); track g.label) {
            <div class="group" role="presentation"><span>{{ g.label }}</span></div>
            @for (i of g.items; track i.path) {
              <a [routerLink]="i.path" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="rail() ? i.label : null" (click)="menuOpen.set(false)">
                <v-icon [name]="i.icon" /><span class="lbl">{{ i.label }}</span>
              </a>
            }
          }
        </div>
        <div class="me">
          @if (!auth.user()?.profile) {
            <!-- The Profile page is for admins (and can be turned off): otherwise who is signed in, without a link. -->
            <div class="profile" [attr.title]="rail() ? auth.user()?.displayName : null">
              <span class="avatar" aria-hidden="true">{{ initials() }}</span>
              <span class="who"><strong>{{ auth.user()?.displayName }}</strong><small>{{ auth.user()?.userName }}</small></span>
            </div>
          } @else {
            <a class="profile" routerLink="/profile" routerLinkActive="active" ariaCurrentWhenActive="page" (click)="menuOpen.set(false)"
               [attr.title]="rail() ? auth.user()?.displayName + ' · Profile' : 'Your profile'">
              <span class="avatar" aria-hidden="true">{{ initials() }}</span>
              <span class="who"><strong>{{ auth.user()?.displayName }}</strong><small>{{ auth.user()?.userName }}</small></span>
            </a>
          }
          <button class="icon-btn quiet" type="button" (click)="logout()" aria-label="Sign out" title="Sign out"><v-icon name="logout" /></button>
        </div>
      </nav>
      <div class="scrim" (click)="menuOpen.set(false)" aria-hidden="true"></div>

      <div class="main-col">
        <header class="ctx" #ctx>
          <button class="icon-btn menu" type="button" (click)="menuOpen.set(!menuOpen())" [attr.aria-expanded]="menuOpen()" aria-label="Menu"><v-icon name="menu" /></button>
          <span class="mtitle" aria-hidden="true"><span class="mark sm"><v-icon name="or-dashboard" [size]="14" [stroke]="2" /></span>OR Tracker</span>
          <button class="icon-btn quiet collapse" type="button" (click)="toggleRail()" [attr.aria-pressed]="rail()"
                  [attr.aria-label]="rail() ? 'Expand the menu' : 'Collapse the menu'" [title]="rail() ? 'Expand the menu' : 'Collapse the menu'"><v-icon name="panel-left" /></button>
          <div class="scope">
            @if (noDoctorBar()) {
              <!-- Admin/Director pages cover every doctor, and Profile is about the user: no "viewing as". -->
            } @else if (doctor()) {
              <!-- A doctor sees their own data: nothing to switch. -->
            } @else if (viewing.doctor(); as d) {
              @if (self()) {
                <span class="viewing" role="status"><v-icon name="eye" [size]="16" /> Your own data</span>
              } @else {
                <span class="viewing" role="status"><v-icon name="eye" [size]="16" /> Viewing as <strong>{{ d.name }}</strong></span>
              }
            } @else {
              <span class="faint">No doctor selected. Pick one on the <a routerLink="/doctors">Doctors</a> page.</span>
            }
            @if (showPeriod()) {
              <div class="period" role="group" aria-label="Period" [class.invalid]="periodError()">
                <v-icon name="calendar" [size]="16" />
                <label>From <input #f type="date" [value]="period.range().from" (change)="apply(f.value, t.value)" [attr.aria-invalid]="periodError() ? true : null" /></label>
                <label>To <input #t type="date" [value]="period.range().to" (change)="apply(f.value, t.value)" [attr.aria-invalid]="periodError() ? true : null" /></label>
                @if (periodError(); as e) { <span class="bad err" role="alert">{{ e }}</span> }
              </div>
            }
            @if (viewing.doctor() && !noDoctorBar() && !doctor()) {
              <a class="btn" routerLink="/doctors">Switch doctor</a>
              @if (auth.user()?.doctorId) {
                @if (!self()) { <button class="btn ghost" type="button" (click)="auth.viewSelf()">Back to my data</button> }
              } @else {
                <button class="btn ghost" type="button" (click)="viewing.clear()">Stop viewing</button>
              }
            }
          </div>
          <button class="icon-btn quiet theme" type="button" (click)="theme.toggle()" [attr.aria-label]="theme.mode() === 'dark' ? 'Switch to light theme' : 'Switch to dark theme'"
                  [title]="theme.mode() === 'dark' ? 'Light theme' : 'Dark theme'">
            <v-icon [name]="theme.mode() === 'dark' ? 'sun' : 'moon'" />
          </button>
        </header>
        <main id="main" tabindex="-1"><router-outlet /></main>
      </div>
    </div>
  `,
  styles: `
    .skip { position: absolute; left: -999px; } .skip:focus { left: 8px; top: 8px; z-index: 40; background: var(--surface-solid); padding: 8px 12px; border-radius: 8px; box-shadow: var(--shadow); }
    .layout { --side-w: 248px; display: grid; grid-template-columns: var(--side-w) minmax(0, 1fr); min-height: 100vh; transition: grid-template-columns .2s var(--ease); }
    .layout.rail { --side-w: 72px; }
    .side { position: sticky; top: 0; height: 100vh; display: flex; flex-direction: column; padding: 14px 12px 12px; overflow: hidden;
            background: var(--sidebar); border-right: 1px solid var(--border); z-index: 20; }
    .brand-row { display: flex; align-items: center; gap: 8px; padding: 2px 4px 8px; }
    .brand { display: flex; align-items: center; gap: 11px; min-width: 0; flex: 1; color: var(--text); border-radius: 10px; }
    .brand:hover { text-decoration: none; }
    .mark { width: 36px; height: 36px; border-radius: 10px; display: grid; place-items: center; color: #fff; background: var(--mark-grad); flex: none;
            box-shadow: inset 0 1px 0 rgba(255,255,255,.25), 0 4px 12px -4px rgba(220, 38, 38, .55); }
    .word { font-size: 15px; font-weight: 750; letter-spacing: -0.01em; line-height: 1.1; white-space: nowrap; }
    .word small { display: block; font-size: 11px; font-weight: 550; letter-spacing: .02em; color: var(--text-3); margin-top: 3px; }
    .nav-scroll { flex: 1; overflow-y: auto; overflow-x: hidden; margin: 0 -6px; padding: 0 6px; }
    .group { font-size: 11px; font-weight: 650; text-transform: uppercase; letter-spacing: .08em; color: var(--text-3); padding: 16px 10px 6px; white-space: nowrap; }
    .nav-scroll a { position: relative; display: flex; align-items: center; gap: 11px; height: 38px; padding: 0 10px; margin: 2px 0; border-radius: 8px;
                    color: var(--text-2); font-weight: 520; white-space: nowrap; transition: background var(--fast), color var(--fast); }
    .nav-scroll a v-icon { color: var(--text-3); transition: color var(--fast); }
    .nav-scroll a:hover { background: var(--surface-hover); color: var(--text); text-decoration: none; }
    .nav-scroll a:hover v-icon { color: var(--text-2); }
    .nav-scroll a.active { background: var(--accent-soft); color: var(--accent-strong); font-weight: 620; }
    .nav-scroll a.active v-icon { color: var(--accent); }
    .nav-scroll a.active::before { content: ""; position: absolute; left: -6px; top: 8px; bottom: 8px; width: 3px; border-radius: 0 3px 3px 0; background: var(--accent); }
    .nav-scroll a:focus-visible { outline-offset: -2px; }
    .lbl { overflow: hidden; text-overflow: ellipsis; }
    .me { display: flex; align-items: center; gap: 10px; padding: 10px; margin-top: 10px; border: 1px solid var(--border); border-radius: 12px; background: var(--surface); }
    .profile { display: flex; align-items: center; gap: 10px; flex: 1; min-width: 0; color: inherit; border-radius: 8px; margin: -4px; padding: 4px; }
    a.profile:hover { text-decoration: none; background: var(--surface-hover); }
    .profile.active .who strong { color: var(--accent-strong); }
    .avatar { width: 32px; height: 32px; border-radius: 50%; display: grid; place-items: center; flex: none; font-weight: 700; font-size: 12.5px; color: #fff;
              background: linear-gradient(140deg, #14b8a6, #0f766e); }
    .who { display: flex; flex-direction: column; min-width: 0; flex: 1; line-height: 1.3; }
    .who strong { font-size: 13.5px; font-weight: 620; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .who small { color: var(--text-3); font-size: 12px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .icon-btn { width: 36px; height: 36px; flex: none; display: grid; place-items: center; border-radius: 8px; border: 1px solid var(--border); background: var(--surface-solid);
                color: var(--text-2); cursor: pointer; transition: background var(--fast), color var(--fast), border-color var(--fast); }
    .icon-btn.quiet { border-color: transparent; background: transparent; }
    .icon-btn:hover { color: var(--text); background: var(--surface-hover); border-color: var(--border); }
    .icon-btn:focus-visible { outline: none; box-shadow: var(--ring); }
    .layout.rail .word, .layout.rail .group span, .layout.rail .lbl, .layout.rail .who, .layout.rail .me .icon-btn { display: none; }
    .layout.rail .group { height: 1px; padding: 0; margin: 12px 8px; background: var(--border); }
    .layout.rail .nav-scroll a { justify-content: center; padding: 0; }
    .layout.rail .brand-row { justify-content: center; padding-inline: 0; }
    .layout.rail .brand { flex: none; }
    .layout.rail .me { justify-content: center; padding: 6px; border-color: transparent; background: none; }
    /* A column the height of the window, so a page can fill it down to the bottom (the journey wizard does). */
    .main-col { min-width: 0; display: flex; flex-direction: column; min-height: 100vh; }
    .ctx { position: sticky; top: 0; z-index: 10; display: flex; gap: 10px; align-items: center; padding: 10px 28px; min-height: 60px; box-sizing: border-box;
           background: var(--header); backdrop-filter: saturate(1.6) blur(14px); -webkit-backdrop-filter: saturate(1.6) blur(14px); border-bottom: 1px solid var(--border); }
    .scope { display: flex; gap: 10px; flex-wrap: wrap; align-items: center; flex: 1; min-width: 0; }
    .viewing { display: inline-flex; align-items: center; gap: 7px; padding: 6px 12px; border-radius: 10px; background: var(--accent-soft); color: var(--accent-strong); font-size: 13px;
               border: 1px solid color-mix(in srgb, var(--accent) 25%, transparent); }
    .period { display: inline-flex; align-items: center; gap: 10px; flex-wrap: wrap; padding: 3px 4px 3px 11px; border: 1px solid var(--border-strong); border-radius: 10px;
              background: var(--surface-solid); box-shadow: var(--shadow-sm); }
    .period > v-icon { color: var(--text-3); }
    .period label { display: inline-flex; align-items: center; gap: 6px; font-size: 12.5px; font-weight: 550; color: var(--text-3); }
    .period input { min-height: 28px; padding: 2px 6px; font-size: 13px; border-color: transparent; box-shadow: none; border-radius: 6px; background: var(--surface-2); }
    .period input:hover { border-color: var(--border-strong); }
    .period.invalid { border-color: var(--bad); }
    .period .err { font-size: 12px; padding-right: 8px; }
    main { flex: 1; display: flex; flex-direction: column; --main-pad-b: 56px; padding: 28px 32px var(--main-pad-b); }
    .menu, .scrim, .close, .mtitle { display: none; }
    .mtitle { align-items: center; gap: 8px; font-weight: 700; font-size: 15px; letter-spacing: -0.01em; }
    .mark.sm { width: 26px; height: 26px; border-radius: 7px; }
    @media (max-width: 900px) {
      .layout, .layout.rail { grid-template-columns: minmax(0, 1fr); }
      .side { position: fixed; left: 0; width: min(280px, 86vw); transform: translateX(-100%); transition: transform .22s var(--ease); box-shadow: var(--shadow-lg); }
      .layout.open .side { transform: none; }
      .layout.open .scrim { display: block; position: fixed; inset: 0; background: var(--scrim); z-index: 15; }
      .layout.rail .word, .layout.rail .group span, .layout.rail .lbl, .layout.rail .who, .layout.rail .me .icon-btn { display: revert; }
      .layout.rail .group { height: auto; padding: 16px 10px 6px; margin: 0; background: none; }
      .layout.rail .nav-scroll a { justify-content: flex-start; padding: 0 10px; }
      .layout.rail .me { justify-content: flex-start; padding: 10px; border-color: var(--border); background: var(--surface); }
      .layout.rail .brand { flex: 1; }
      .menu, .close { display: grid; }
      .mtitle { display: inline-flex; }
      .collapse { display: none; }
      .ctx { flex-wrap: wrap; padding: 10px 16px; }
      .scope { order: 3; flex-basis: 100%; }
      .theme { margin-left: auto; }
      main { padding: 20px 16px; --main-pad-b: 16px; }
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
  /** The menu shrunk to icons (wide screens), remembered per browser. */
  rail = signal(Shell.savedRail());
  private static savedRail(): boolean { try { return localStorage.getItem('ortracker.rail') === '1'; } catch { return false; } }
  toggleRail(): void {
    this.rail.set(!this.rail());
    try { localStorage.setItem('ortracker.rail', this.rail() ? '1' : '0'); } catch { /* storage unavailable */ }
  }
  /** The doctor viewed is the user's own (an admin who is also a doctor). */
  self = computed(() => !!this.auth.user()?.doctorId && this.viewing.doctor()?.doctorId === this.auth.user()?.doctorId);
  /** A doctor's menu: the Doctor pages only. */
  doctor = computed(() => isDoctor(this.auth.user()));
  home = computed(() => doctorHome(this.auth.user()));
  nav = computed(() => this.doctor() ? [NAV[1], this.erDoctor()].filter(g => hasModule(this.auth.user(), g.module)) : NAV);
  /** An ER doctor's menu: their dashboard, as the OR doctors' (beside it for a doctor with both). */
  private erDoctor = (): NavGroup => ({ label: hasModule(this.auth.user(), 'or') ? 'Emergency' : 'Doctor', module: 'er', items: [{ path: '/er-board', label: erBoardName(this.auth.user()), icon: 'dashboard' }] });
  private ctx = viewChild<ElementRef<HTMLElement>>('ctx');

  constructor() {
    // Signed in: keep the dashboard and Missed opportunities of the doctor viewed loaded in the background.
    inject(Preload);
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

  /** The period applies to the Doctors, Dashboard, Patients and ER Summary screens; a journey is one patient's whole story. */
  private url = toSignal(this.router.events.pipe(filter(e => e instanceof NavigationEnd), map(() => this.router.url)), { initialValue: this.router.url });
  showPeriod = computed(() => (this.doctor() && /^\/er-board(\/|\?|$)/.test(this.url())) || /^\/(doctors|dashboard|patients|er-doctors)(\/|\?|$)/.test(this.url()));
  /** An Admin/Director page (every doctor, not the one viewed): the menu's first group. */
  adminPage = computed(() => {
    const path = this.url().split(/[?#]/)[0];
    return NAV[0].items.some(i => path === i.path || path.startsWith(i.path + '/'));
  });
  /** Pages without the doctor bar (viewing as, switch, stop): the Admin/Director pages, the ER's and Profile. */
  noDoctorBar = computed(() => this.adminPage() || /^\/(profile|er-board|er-doctors|er-journey|er-kpi)(\/|\?|#|$)/.test(this.url()));
  periodError = signal<string | null>(null);
  private clearError = effect(() => { this.url(); untracked(() => this.periodError.set(null)); });

  apply(from: string, to: string): void { this.periodError.set(this.period.set(from, to)); }

  logout(): void {
    this.viewing.clear();
    void this.auth.logout();
  }
}
