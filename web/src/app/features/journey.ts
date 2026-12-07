import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { Journey } from '../core/models';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtDateTime } from '../shared/format';
import { StageStrip, StripStage } from '../shared/stage-strip';

/** Issue #4: one patient's full timeline and pre-op vs post-op comparison. */
@Component({
  selector: 'v-journey',
  imports: [RouterLink, StageStrip],
  template: `
    @if (!viewing.doctor()) {
      <div class="card"><p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p></div>
    } @else if (!reservationId()) {
      <div class="card"><p class="notice warn">Open a journey from the <a routerLink="/patients">Patients</a> list or a dashboard card (needs an OR reservation id).</p></div>
    } @else {
      @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }
      @if (busy() && !data()) { <p class="muted">Loading journey from HIS…</p> }

      @if (data(); as j) {
        <header class="patient-top" aria-labelledby="h-patient">
          <div class="pt-head">
            <div>
              <h1 id="h-patient">{{ j.header.patientName || 'Patient ' + j.header.patientId }}</h1>
              <p class="faint pt-meta">MRN {{ j.header.mrn || j.header.patientId }}
                @if (j.header.ageYears !== null || j.header.sex) { · {{ j.header.ageYears ?? '—' }}{{ j.header.sex ? ', ' + j.header.sex : '' }} }
                @if (j.header.admissionNumber) { · Adm {{ j.header.admissionNumber }} }
              </p>
            </div>
            @if (j.header.priority) { <span class="chip" [class.bad]="j.header.priority === 'Emergency'" [class.info]="j.header.priority !== 'Emergency'">{{ j.header.priority }}</span> }
          </div>
          <dl class="facts">
            <div class="wide"><dt>Procedure(s)</dt>
            <dd>
              @for (p of procs(j.header.procedures); track $index) {
                <span class="proc">@if (p.code) {<span class="proc-code">{{ p.code }}</span>}<strong class="proc-name">{{ p.name }}</strong></span>
              } @empty { Not recorded }
            </dd></div>
            <div><dt>Diagnosis</dt><dd>{{ j.header.diagnosis || 'Not recorded' }}</dd></div>
            <div><dt>Theatre</dt><dd>{{ j.header.theatre || 'Not recorded' }} · {{ date(j.header.orDate) }}</dd></div>
            <div><dt>Ward / bed</dt><dd>{{ wardBed(j.header.ward, j.header.bed) }}</dd></div>
            <div><dt>Surgeon</dt><dd>{{ j.header.primarySurgeon || 'Not recorded' }}</dd></div>
            <div><dt>Anaesthetist</dt><dd>{{ j.header.anaesthetist || 'Not recorded' }} · ASA {{ j.header.asa || '—' }}</dd></div>
            <div><dt>Allergies</dt><dd>{{ j.header.allergies || 'Not recorded in pre-anaesthesia' }}</dd></div>
            <div><dt>Surgery</dt><dd>{{ dateTime(j.header.surgeryStart) }} – {{ dateTime(j.header.surgeryEnd) }}</dd></div>
          </dl>
        </header>

        <section class="card graph" aria-labelledby="h-graph">
          <div class="sec-head"><h2 id="h-graph">Patient journey</h2><span class="faint">Select a step to see it below</span></div>
          <v-stage-strip [stages]="flowStages()" [interactive]="true" [selected]="openId()" (pick)="goTo($event)" />
        </section>

        <section class="card" aria-labelledby="h-cmp">
          <div class="sec-head"><h2 id="h-cmp">Pre-op vs post-op</h2><span class="faint">Latest value on each side of surgery</span></div>
          <div class="table-wrap">
            <table class="data cmp">
              <thead><tr><th>Measure</th><th>Pre-op</th><th></th><th>Post-op</th><th>Change</th></tr></thead>
              <tbody>
                @for (c of j.comparison; track c.key) {
                  <tr [class.hi]="c.highlight">
                    <td>{{ c.label }} @if (c.unit) { <span class="faint">{{ c.unit }}</span> }</td>
                    <td>{{ c.preValue ?? '—' }}
                      @if (c.preAt) { <div class="faint small">{{ dateTime(c.preAt) }}</div> }
                    </td>
                    <td class="arrow" aria-hidden="true">→</td>
                    <td>{{ c.postValue ?? '—' }}
                      @if (c.postAt) { <div class="faint small">{{ dateTime(c.postAt) }}</div> }
                    </td>
                    <td [class.up]="c.direction === 'up'" [class.down]="c.direction === 'down'">
                      {{ c.change || c.detail || '—' }}
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </section>

        <section class="timeline" aria-label="Journey steps">
          <h2 class="flow-head">OR flow</h2>
          @for (s of j.steps; track s.id) {
            @if (s.number === afterSurgeryFrom) { <h2 class="flow-head">After surgery</h2> }
            <article class="card step" [id]="'step-' + s.id" [class]="s.status" [class.open]="openId() === s.id">
              <button type="button" class="step-head" (click)="toggle(s.id)" [attr.aria-expanded]="openId() === s.id">
                <span class="num">{{ s.number }}</span>
                <span class="body">
                  <strong>{{ s.title }}</strong>
                  @if (s.status === 'missing') {
                    <span class="chip warn">{{ s.missingMessage }}</span>
                  } @else if (s.status === 'pending') {
                    <span class="chip info">Pending</span> <span class="muted">{{ s.what }}</span>
                  } @else {
                    <span class="muted">{{ s.what || 'Recorded in HIS' }}</span>
                  }
                  <span class="faint small">@if (s.when) { {{ dateTime(s.when) }} } @if (s.who) { · {{ s.who }} }</span>
                </span>
                <span class="chev" aria-hidden="true">{{ openId() === s.id ? '▾' : '▸' }}</span>
              </button>
              @if (openId() === s.id && s.sections.length) {
                <div class="detail">
                  @for (sec of s.sections; track sec.title) {
                    <div class="block">
                      <h3>{{ sec.title }}</h3>
                      @if (sec.fields.length) {
                        <dl class="kv small">
                          @for (f of sec.fields; track f.label) {
                            @if (f.value) { <dt>{{ f.label }}</dt><dd>{{ f.value }}</dd> }
                          }
                        </dl>
                      }
                      @if (sec.rows?.length) {
                        <div class="table-wrap">
                          <table class="data">
                            <thead><tr>@for (k of keys(sec.rows![0]); track k) { <th>{{ k }}</th> }</tr></thead>
                            <tbody>
                              @for (row of sec.rows!; track $index) {
                                <tr>@for (k of keys(row); track k) { <td>{{ row[k] || '—' }}</td> }</tr>
                              }
                            </tbody>
                          </table>
                        </div>
                      }
                    </div>
                  }
                </div>
              }
            </article>
          }
        </section>
      }
    }
  `,
  styles: `
    .patient-top { margin: 0 0 16px; }
    .pt-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; }
    .pt-head h1 { margin: 0 0 2px; }
    .pt-meta { margin: 0; }
    dl.facts { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 220px), 1fr)); gap: 10px 20px; margin: 12px 0 0; }
    dl.facts > div { min-width: 0; }
    dl.facts > div.wide { grid-column: 1 / -1; }
    dl.facts dt { font-size: 11px; font-weight: 700; letter-spacing: .05em; text-transform: uppercase; color: var(--text-3); margin-bottom: 2px; }
    dl.facts dd { margin: 0; font-size: 13.5px; overflow-wrap: anywhere; }
    .sec-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; margin-bottom: 12px; }
    .sec-head h2 { margin: 0; }
    .graph .sec-head { margin-bottom: 8px; }
    /* The procedure is what the journey is about: its name stands out, the HIS code stays small beside it. */
    .proc { display: inline-flex; align-items: baseline; gap: 6px; margin: 0 6px 4px 0; padding: 3px 10px; border-radius: 6px;
            background: var(--accent-soft); color: var(--accent-strong); }
    .proc-name { font-size: 1.05em; font-weight: 700; }
    .proc-code { font-size: .8em; opacity: .75; font-variant-numeric: tabular-nums; }
    .step { scroll-margin-top: 72px; }
    .small { font-size: 12.5px; }
    .cmp tr.hi td { background: var(--warn-soft); }
    .cmp .arrow { color: var(--text-3); width: 2rem; text-align: center; }
    .cmp .up { color: var(--bad); }
    .cmp .down { color: var(--warn); }
    .timeline { display: grid; gap: 10px; position: relative; }
    .step { padding: 0; overflow: hidden; }
    .step.missing { opacity: .92; }
    .step-head { all: unset; display: grid; grid-template-columns: 36px 1fr auto; gap: 12px; align-items: start; width: 100%; padding: 14px 16px; cursor: pointer; box-sizing: border-box; }
    .step-head:hover { background: var(--accent-soft); }
    .step-head:focus-visible { outline: 2px solid var(--focus); outline-offset: -2px; }
    .num { width: 28px; height: 28px; border-radius: 50%; display: grid; place-items: center; font-weight: 700; font-size: 12px;
           background: var(--accent-soft); color: var(--accent-strong); }
    .step.missing .num { background: var(--surface-2); color: var(--text-3); }
    .step.done .num { background: var(--good); color: #fff; }
    .step.pending .num { background: var(--warn); color: #fff; }
    .flow-head { margin: 10px 0 0; font-size: 13px; text-transform: uppercase; letter-spacing: .04em; color: var(--text-3); }
    .body { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
    .chev { color: var(--text-3); padding-top: 4px; }
    .detail { padding: 0 16px 16px 64px; display: grid; gap: 14px; border-top: 1px solid var(--border); }
    .block h3 { margin: 12px 0 8px; }
    @media (max-width: 640px) {
      .detail { padding-left: 16px; }
      .step-head { grid-template-columns: 28px 1fr auto; gap: 8px; }
      .cmp { font-size: 13px; }
    }
  `,
})
export class JourneyPage {
  /** Steps 1–15 are the OR flow; from here on, what happens after surgery. */
  /** The number of the first step after the OR flow (the 11 OrFlow steps, then recovery). */
  readonly afterSurgeryFrom = 12;
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  viewing = inject(Viewing);

  reservationId = signal<number | null>(null);
  busy = signal(false);
  error = signal<string | null>(null);
  data = signal<Journey | null>(null);
  openId = signal<string | null>(null);

  /** The OR flow steps as the graph's dots (the steps after surgery are listed below, not drawn). */
  flowStages = computed<StripStage[]>(() =>
    (this.data()?.steps ?? []).filter(s => s.number < this.afterSurgeryFrom)
      .map(s => ({ id: s.id, label: s.title, status: s.status, when: s.when, who: s.who, detail: s.what ?? s.missingMessage })));

  constructor() {
    this.route.queryParamMap.subscribe(p => {
      const id = Number(p.get('reservation'));
      this.reservationId.set(Number.isFinite(id) && id > 0 ? id : null);
      this.data.set(null);
      this.openId.set(null);
      if (this.viewing.doctor() && this.reservationId()) void this.load();
    });
    effect(() => {
      const doctor = this.viewing.doctor();
      const id = this.reservationId();
      untracked(() => {
        this.data.set(null);
        if (doctor && id) void this.load();
      });
    });
  }

  async load(): Promise<void> {
    const doctor = this.viewing.doctor();
    const id = this.reservationId();
    if (!doctor || !id) return;
    this.busy.set(true); this.error.set(null);
    try {
      const j = await firstValueFrom(this.api.get<Journey>('journey', { doctorId: doctor.doctorId, reservationId: id }));
      if (this.viewing.doctor()?.doctorId === doctor.doctorId && this.reservationId() === id) {
        this.data.set(j);
        // Open the step the patient is waiting on, else the last one done.
        const flow = j.steps.filter(s => s.number < this.afterSurgeryFrom);
        const lastDone = [...flow].reverse().find(s => s.status === 'done');
        const first = flow.find(s => s.status === 'pending' && s.sections.length) ?? lastDone;
        this.openId.set(first?.id ?? null);
      }
    } catch (e) { this.error.set(toApiError(e).message); }
    finally { this.busy.set(false); }
  }

  /** A dot of the graph: open that step and bring it into view. */
  goTo(id: string): void {
    this.openId.set(id);
    setTimeout(() => document.getElementById('step-' + id)?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  toggle(id: string): void {
    this.openId.set(this.openId() === id ? null : id);
  }

  keys = (row: Record<string, string | null>) => Object.keys(row);
  date = (v: string | null) => fmtDate(v, true);
  dateTime = fmtDateTime;
  /** "030202 - Arthroscopic meniscectomy; ..." (code - name, as HIS lists them) into code and name. */
  procs = (s: string | null) => (s ?? '').split(';').map(p => p.trim()).filter(p => !!p).map(p => {
    const i = p.indexOf(' - ');
    return i > 0 ? { code: p.slice(0, i).trim(), name: p.slice(i + 3).trim() } : { code: '', name: p };
  });
  wardBed = (ward: string | null, bed: string | null) => [ward, bed].filter(v => !!v).join(', ') || 'Not recorded';
}
