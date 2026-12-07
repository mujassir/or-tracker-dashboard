import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { PatientList, PatientRow } from '../core/models';
import { Period } from '../core/period';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtTime } from '../shared/format';
import { StageStrip } from '../shared/stage-strip';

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
  imports: [FormsModule, RouterLink, StageStrip],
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

      <form class="card filters" (submit)="$event.preventDefault(); applyFilters()">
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
        <label class="field grow">Search
          <input type="search" name="q" inputmode="numeric" [ngModel]="query()" (ngModelChange)="search($event)" placeholder="MRN, admission request or admission no." aria-describedby="q-hint" />
        </label>
        <button class="btn primary" type="submit" [disabled]="busy()">{{ busy() ? 'Loading…' : 'Show' }}</button>
      </form>

      @if (badQuery()) { <p class="notice warn" id="q-hint" role="alert">Search by MRN, admission request number or admission number: digits only.</p> }
      @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }

      @if (data(); as d) {
        <p class="faint">
          @if (d.total === 0) { No patients }
          @else { {{ first() }}–{{ last() }} of {{ d.total }} patient{{ d.total === 1 ? '' : 's' }} }
          @if (applied() && tab() === 'all') { · any date · MRN or admission {{ applied() }} }
          @else { · {{ d.from }} to {{ d.to }} @if (applied()) { · MRN or admission {{ applied() }} } }
          @if (busy()) { · <span role="status">Loading…</span> }
        </p>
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

              <v-stage-strip [stages]="p.stages" />

              <footer>
                <span [class.warn]="p.waitWarning" [class.muted]="!p.waitWarning">{{ p.waitText || '—' }}</span>
                <a class="btn" routerLink="/journey" [queryParams]="{ reservation: p.reservationId, patient: p.patientId, admission: p.admissionNo }"
                   (click)="$event.stopPropagation()">Open journey</a>
              </footer>
            </article>
          } @empty {
            <div class="card"><p class="empty">No surgical patients match these filters@if (applied()) { and MRN or admission {{ applied() }}}.</p></div>
          }
        </div>
        @if (d.total > 0) {
          <nav class="pager" aria-label="Pages of patients">
            <label class="size">Rows
              <select name="pageSize" [ngModel]="pageSize()" (ngModelChange)="setPageSize($event)">
                @for (n of sizes; track n) { <option [ngValue]="n">{{ n }}</option> }
              </select>
            </label>
            <span class="grow"></span>
            <button class="btn" type="button" (click)="goPage(1)" [disabled]="page() <= 1" aria-label="First page">«</button>
            <button class="btn" type="button" (click)="goPage(page() - 1)" [disabled]="page() <= 1" aria-label="Previous page">‹ Prev</button>
            @for (n of pages(); track $index) {
              @if (n === 0) { <span class="gap">…</span> }
              @else { <button class="btn num-btn" type="button" [class.on]="n === page()" [attr.aria-current]="n === page() ? 'page' : null" (click)="goPage(n)">{{ n }}</button> }
            }
            <button class="btn" type="button" (click)="goPage(page() + 1)" [disabled]="page() >= pageCount()" aria-label="Next page">Next ›</button>
            <button class="btn" type="button" (click)="goPage(pageCount())" [disabled]="page() >= pageCount()" aria-label="Last page">»</button>
          </nav>
        }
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
    footer { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; }
    footer .warn { color: var(--warn); font-weight: 600; }
    .pager { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; margin-top: 12px; }
    .pager .grow { flex: 1; }
    .pager .size { display: flex; align-items: center; gap: 6px; color: var(--text-3); font-size: 13px; }
    .pager .gap { padding: 0 4px; color: var(--text-3); }
    .pager .num-btn { min-width: 36px; justify-content: center; }
    .pager .num-btn.on { background: var(--accent); border-color: var(--accent); color: #fff; }
    .pager button:disabled { opacity: .45; cursor: default; }
    .empty { margin: 0; padding: 12px 14px; border-radius: var(--radius-sm); background: var(--surface-2); color: var(--text-2); }
    @media (max-width: 640px) {
      .meta { align-items: flex-start; text-align: left; }
    }
  `,
})
export class PatientsPage {
  private api = inject(Api);
  private router = inject(Router);
  viewing = inject(Viewing);

  tabs = TABS;
  /** The OR flow, as the API's OrFlow.Steps. */
  stageOptions = [
    { id: 'admission-request', label: 'Admission request' },
    { id: 'booking-request', label: 'OT booking request' },
    { id: 'approval', label: 'Approval status' },
    { id: 'admitted', label: 'Patient admitted' },
    { id: 'or-scheduled', label: 'OR scheduled' },
    { id: 'anaesthesia-eval', label: 'Anaesthesia evaluation' },
    { id: 'or-labs', label: 'OR lab results' },
    { id: 'or-arrived', label: 'OR arrived' },
    { id: 'or-started', label: 'OR started' },
    { id: 'or-ended', label: 'OR ended' },
    { id: 'postop-note', label: 'Post-operative note' },
  ];

  period = inject(Period);
  tab = signal<Tab>('all');
  theatre = signal('');
  stage = signal('');
  emergency = signal(false);
  query = signal('');
  /** The search sent to the server: an MRN or admission request number, applied 300 ms after typing stops. */
  applied = signal('');
  badQuery = computed(() => this.query().trim() !== '' && !/^\d+$/.test(this.query().trim()));
  page = signal(1);
  pageSize = signal(10);
  readonly sizes = [10, 25, 50, 100];
  busy = signal(false);
  error = signal<string | null>(null);
  data = signal<PatientList | null>(null);
  private typing?: ReturnType<typeof setTimeout>;
  private seq = 0;

  pageCount = computed(() => Math.max(1, Math.ceil((this.data()?.total ?? 0) / this.pageSize())));
  first = computed(() => (this.page() - 1) * this.pageSize() + 1);
  last = computed(() => Math.min(this.page() * this.pageSize(), this.data()?.total ?? 0));
  /** Page numbers around the current one, with the first and last; 0 marks a gap. */
  pages = computed<number[]>(() => {
    const n = this.pageCount(), p = this.page();
    const set = [...new Set([1, p - 2, p - 1, p, p + 1, p + 2, n])].filter(x => x >= 1 && x <= n).sort((a, b) => a - b);
    return set.flatMap((x, i) => (i > 0 && x - set[i - 1] > 1 ? [0, x] : [x]));
  });

  constructor() {
    effect(() => {
      const doctor = this.viewing.doctor();
      untracked(() => {
        this.data.set(null);
        this.page.set(1);
        if (doctor) void this.load();
      });
    });
    // And when the period in the header changes (the first run is the load above).
    let first = true;
    effect(() => {
      this.period.range();
      if (first) { first = false; return; }
      untracked(() => { this.page.set(1); void this.load(); });
    });
  }

  setTab(t: Tab): void {
    this.tab.set(t);
    this.applyFilters();
  }

  /** New filters start at the first page. */
  applyFilters(): void {
    this.page.set(1);
    void this.load();
  }

  search(text: string): void {
    this.query.set(text);
    clearTimeout(this.typing);
    const t = text.trim();
    if (t !== '' && !/^\d+$/.test(t)) return; // the hint asks for digits; nothing is sent
    this.typing = setTimeout(() => { this.applied.set(t); this.applyFilters(); }, 300);
  }

  goPage(n: number): void { this.page.set(Math.min(Math.max(1, n), this.pageCount())); void this.load(); }
  setPageSize(n: number): void { this.pageSize.set(Number(n)); this.applyFilters(); }

  async load(): Promise<void> {
    const doctor = this.viewing.doctor();
    if (!doctor) return;
    const seq = ++this.seq;
    this.busy.set(true); this.error.set(null);
    try {
      const d = await firstValueFrom(this.api.get<PatientList>('patients', {
        doctorId: doctor.doctorId, ...this.period.range(), tab: this.tab(),
        theatre: this.theatre() || undefined, stage: this.stage() || undefined,
        emergency: this.emergency() || undefined, q: this.applied() || undefined,
        page: this.page(), pageSize: this.pageSize(),
      }));
      if (seq !== this.seq) return; // a newer request is on its way
      this.data.set(d);
      if (d.page !== this.page()) this.page.set(d.page);
    } catch (e) { if (seq === this.seq) this.error.set(toApiError(e).message); }
    finally { if (seq === this.seq) this.busy.set(false); }
  }

  open(p: PatientRow): void {
    void this.router.navigate(['/journey'], { queryParams: { reservation: p.reservationId, patient: p.patientId, admission: p.admissionNo } });
  }

  date = (v: string | null) => fmtDate(v, true);
  time = fmtTime;
}
