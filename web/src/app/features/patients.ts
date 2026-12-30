import { Component, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { PatientList, PatientRow, StageMarker } from '../core/models';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtDateTime, fmtTime, iso } from '../shared/format';

type Tab = 'all' | 'today' | 'upcoming' | 'in-hospital' | 'discharged';

const TABS: { id: Tab; label: string }[] = [
  { id: 'all', label: 'All' },
  { id: 'today', label: 'Today' },
  { id: 'upcoming', label: 'Upcoming' },
  { id: 'in-hospital', label: 'In hospital (post-op)' },
  { id: 'discharged', label: 'Discharged (30 days)' },
];

/** Issue #3: the doctor's surgical patients with a stage strip and time since the last step. */
@Component({
  selector: 'v-patients',
  imports: [FormsModule, RouterLink],
  template: `
    <div class="head">
      <div>
        <h1>Patients</h1>
        @if (viewing.doctor(); as d) {
          <p class="muted">Surgical patients of <strong>{{ d.name }}</strong>, with where each one is in the journey.</p>
        }
      </div>
    </div>

    @if (!viewing.doctor()) {
      <div class="card"><p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p></div>
    } @else {
      <div class="tabs" role="tablist" aria-label="Quick filters">
        @for (t of tabs; track t.id) {
          <button type="button" role="tab" [class.active]="tab() === t.id" [attr.aria-selected]="tab() === t.id" (click)="setTab(t.id)">{{ t.label }}</button>
        }
      </div>

      <form class="card filters" (submit)="$event.preventDefault(); load()">
        <label class="field">From <input type="date" name="from" [(ngModel)]="from" /></label>
        <label class="field">To <input type="date" name="to" [(ngModel)]="to" /></label>
        <label class="field">Theatre
          <select name="theatre" [ngModel]="theatre()" (ngModelChange)="theatre.set($event)">
            <option value="">All theatres</option>
            @for (t of data()?.theatres ?? []; track t) { <option [value]="t">{{ t }}</option> }
          </select>
        </label>
        <label class="field">Stage
          <select name="stage" [ngModel]="stage()" (ngModelChange)="stage.set($event)">
            <option value="">Any stage</option>
            @for (s of stageOptions; track s.id) { <option [value]="s.id">{{ s.label }}</option> }
          </select>
        </label>
        <label class="field check"><input type="checkbox" name="emergency" [ngModel]="emergency()" (ngModelChange)="emergency.set($event)" /> Emergency only</label>
        <label class="field grow">Search <input type="search" name="q" [ngModel]="query()" (ngModelChange)="query.set($event)" placeholder="MRN or name" /></label>
        <button class="btn primary" type="submit" [disabled]="busy()">{{ busy() ? 'Loading…' : 'Show' }}</button>
      </form>

      @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }

      @if (data(); as d) {
        <p class="faint">{{ d.patients.length }} patient{{ d.patients.length === 1 ? '' : 's' }} · {{ d.from }} to {{ d.to }}</p>
        <div class="list">
          @for (p of d.patients; track p.reservationId) {
            <article class="card patient" [class.warn]="p.waitWarning" (click)="open(p)" (keyup.enter)="open(p)" tabindex="0" role="link"
                     [attr.aria-label]="'Open journey for ' + (p.patientName || 'patient ' + p.patientId)">
              <header>
                <div>
                  <strong>{{ p.patientName || 'Patient ' + p.patientId }}</strong>
                  <span class="faint"> · MRN {{ p.mrn || p.patientId }}</span>
                  @if (p.ageYears !== null || p.sex) {
                    <span class="faint"> · {{ p.ageYears ?? '—' }}{{ p.sex ? ', ' + p.sex : '' }}</span>
                  }
                  <div class="muted small">{{ p.procedures || 'Procedure not recorded' }}</div>
                </div>
                <div class="meta">
                  <span>{{ date(p.orDate) }} {{ time(p.orTime) }}</span>
                  <span class="faint">{{ p.theatre || 'Theatre not recorded' }}</span>
                  @if (p.emergency) { <span class="chip bad">Emergency</span> }
                  @else if (p.priority) { <span class="chip info">{{ p.priority }}</span> }
                </div>
              </header>

              <div class="strip" role="list" aria-label="Journey stages">
                @for (s of p.stages; track s.id) {
                  <div class="mark" role="listitem" [class]="s.status" [title]="tip(s)">
                    <span class="dot" aria-hidden="true"></span>
                    <span class="lbl">{{ short(s.id) }}</span>
                  </div>
                  @if (!$last) { <span class="join" aria-hidden="true"></span> }
                }
              </div>

              <footer>
                <span [class.warn]="p.waitWarning" [class.muted]="!p.waitWarning">{{ p.waitText || '—' }}</span>
                <a class="btn" routerLink="/journey" [queryParams]="{ reservation: p.reservationId, patient: p.patientId, admission: p.admissionNo }"
                   (click)="$event.stopPropagation()">Open journey</a>
              </footer>
            </article>
          } @empty {
            <div class="card"><p class="empty">No surgical patients match these filters.</p></div>
          }
        </div>
      } @else if (busy()) {
        <p class="muted">Loading from HIS…</p>
      }
    }
  `,
  styles: `
    h1 { margin: 0 0 4px; }
    .head { margin-bottom: 12px; }
    .filters { display: flex; flex-wrap: wrap; gap: 12px; align-items: flex-end; margin-bottom: 16px; }
    .filters .grow { flex: 1; min-width: 180px; }
    .filters .check { flex-direction: row; align-items: center; gap: 8px; padding-bottom: 8px; }
    .list { display: grid; gap: 12px; }
    .patient { cursor: pointer; display: grid; gap: 12px; transition: border-color .15s, box-shadow .15s; }
    .patient:hover, .patient:focus-visible { border-color: var(--accent); box-shadow: var(--shadow); outline: none; }
    .patient.warn { border-color: var(--warn); }
    header { display: flex; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
    .meta { display: flex; flex-direction: column; align-items: flex-end; gap: 4px; text-align: right; font-size: 13px; }
    .small { font-size: 12.5px; }
    .strip { display: flex; align-items: center; gap: 0; overflow-x: auto; padding: 4px 0; }
    .mark { display: flex; flex-direction: column; align-items: center; gap: 4px; min-width: 52px; }
    .dot { width: 12px; height: 12px; border-radius: 50%; border: 2px solid var(--border-strong); background: var(--surface-2); }
    .mark.done .dot { background: var(--good); border-color: var(--good); }
    .mark.pending .dot { background: var(--warn); border-color: var(--warn); }
    .mark.missing .dot { background: transparent; border-style: dashed; }
    .lbl { font-size: 10px; color: var(--text-3); letter-spacing: .02em; text-transform: uppercase; white-space: nowrap; }
    .join { flex: 1; height: 2px; min-width: 8px; background: var(--border); margin: 0 2px 14px; }
    footer { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; }
    footer .warn { color: var(--warn); font-weight: 600; }
    .empty { margin: 0; padding: 12px 14px; border-radius: var(--radius-sm); background: var(--surface-2); color: var(--text-2); }
    @media (max-width: 640px) {
      .meta { align-items: flex-start; text-align: left; }
      .mark { min-width: 40px; }
      .lbl { font-size: 9px; }
    }
  `,
})
export class PatientsPage {
  private api = inject(Api);
  private router = inject(Router);
  viewing = inject(Viewing);

  tabs = TABS;
  stageOptions = [
    { id: 'request', label: 'Admission request' }, { id: 'labs', label: 'Pre-op labs' }, { id: 'vitals', label: 'Pre-op vitals' },
    { id: 'booking', label: 'OR booking' }, { id: 'anaesthesia', label: 'Anaesthesia' }, { id: 'surgery', label: 'Surgery' },
    { id: 'postop-vitals', label: 'Post-op vitals' }, { id: 'postop-labs', label: 'Post-op labs' },
  ];

  from = iso(new Date(Date.now() - 29 * 86_400_000));
  to = iso(new Date());
  tab = signal<Tab>('all');
  theatre = signal('');
  stage = signal('');
  emergency = signal(false);
  query = signal('');
  busy = signal(false);
  error = signal<string | null>(null);
  data = signal<PatientList | null>(null);

  constructor() {
    effect(() => {
      const doctor = this.viewing.doctor();
      untracked(() => {
        this.data.set(null);
        if (doctor) void this.load();
      });
    });
  }

  setTab(t: Tab): void {
    this.tab.set(t);
    void this.load();
  }

  async load(): Promise<void> {
    const doctor = this.viewing.doctor();
    if (!doctor) return;
    this.busy.set(true); this.error.set(null);
    try {
      const d = await firstValueFrom(this.api.get<PatientList>('patients', {
        doctorId: doctor.doctorId, from: this.from, to: this.to, tab: this.tab(),
        theatre: this.theatre() || undefined, stage: this.stage() || undefined,
        emergency: this.emergency() || undefined, q: this.query() || undefined,
      }));
      if (this.viewing.doctor()?.doctorId === doctor.doctorId) this.data.set(d);
    } catch (e) { this.error.set(toApiError(e).message); }
    finally { this.busy.set(false); }
  }

  open(p: PatientRow): void {
    void this.router.navigate(['/journey'], { queryParams: { reservation: p.reservationId, patient: p.patientId, admission: p.admissionNo } });
  }

  date = (v: string | null) => fmtDate(v, true);
  time = fmtTime;
  tip = (s: StageMarker) => {
    const bits = [s.label, s.status, s.when ? fmtDateTime(s.when) : null, s.who, s.detail].filter(Boolean);
    return bits.join(' · ');
  };
  short = (id: string) => ({
    request: 'Request', labs: 'Labs', vitals: 'Vitals', booking: 'Book',
    anaesthesia: 'Anesth', surgery: 'Surgery', 'postop-vitals': 'Post V', 'postop-labs': 'Post L',
  } as Record<string, string>)[id] ?? id;
}
