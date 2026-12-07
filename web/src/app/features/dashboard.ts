import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { AttentionItem, Dashboard, OrTimeGroup, RecoveryPatient, RecoveryPoint, SurgeryCard } from '../core/models';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtDateTime, fmtDiff, fmtMinutes, fmtTime, iso, parseLocal } from '../shared/format';
import { Trend, TrendSeries } from '../shared/trend';

const KIND_LABEL: Record<AttentionItem['kind'], string> = { labs: 'Labs', readiness: 'Pre-op', booking: 'OR booking', hews: 'Post-op' };

/**
 * The doctor's landing dashboard (issue #1): what needs attention, post-op recovery, recent surgeries, cancellations and reschedules,
 * booked against actual OR time. All of it is read from HIS for the doctor being viewed.
 */
@Component({
  selector: 'v-dashboard',
  imports: [FormsModule, RouterLink, Trend],
  template: `
    <div class="head">
      <div>
        <h1>Dashboard</h1>
        @if (viewing.doctor(); as d) {
          <p class="muted">The surgical patients of <strong>{{ d.name }}</strong>, read from HIS.
            @if (data(); as x) { <span class="faint">Updated {{ time(x.generatedAt) }}.</span> }</p>
        }
      </div>
    </div>

    @if (!viewing.doctor()) {
      <div class="card"><p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p></div>
    } @else {
      <form class="card filters" (submit)="$event.preventDefault(); load()">
        <label class="field">From <input type="date" name="from" [(ngModel)]="from" required /></label>
        <label class="field">To <input type="date" name="to" [(ngModel)]="to" required /></label>
        <button class="btn primary" type="submit" [disabled]="busy()">{{ busy() ? 'Loading…' : 'Show' }}</button>
        <span class="faint note">The period covers recent surgeries, cancellations and OR time. The rest is as of now.</span>
      </form>

      @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }

      @if (data(); as d) {
        <!-- 1. Needs my attention -->
        <section class="card" aria-labelledby="h-attn">
          <div class="sec-head">
            <h2 id="h-attn">Needs my attention</h2>
            <span class="row">
              @if (d.attention.critical) { <span class="chip bad">{{ d.attention.critical }} critical</span> }
              @if (d.attention.high) { <span class="chip warn">{{ d.attention.high }} high</span> }
              @if (d.attention.normal) { <span class="chip info">{{ d.attention.normal }} to review</span> }
            </span>
          </div>
          @if (attention().length === 0) {
            <p class="empty">Nothing needs your attention right now: no unreviewed abnormal labs, no surgery in the next {{ d.settings.surgeryWindowHours }} h that is not ready, no unconfirmed OR booking, no post-op HEWS to act on.</p>
          } @else {
            <div class="filter-row" role="group" aria-label="Show">
              <button type="button" class="chip pick" [class.on]="kindFilter() === null" (click)="kindFilter.set(null)">All {{ d.attention.items.length }}</button>
              @for (k of kinds(); track k.kind) {
                <button type="button" class="chip pick" [class.on]="kindFilter() === k.kind" (click)="kindFilter.set(k.kind)">{{ k.label }} {{ k.count }}</button>
              }
            </div>
            <ul class="attn">
              @for (a of shownAttention(); track $index) {
                <li [class]="'u-' + a.urgency">
                  <span class="tag">{{ kindLabel(a.kind) }}</span>
                  <div class="body">
                    <strong>{{ a.title }}</strong>
                    <span class="who">{{ a.patientName || 'Patient ' + a.patientId }} <span class="faint">· MRN {{ a.patientId }}</span></span>
                    <span class="muted">{{ a.detail }}</span>
                  </div>
                  <div class="side">
                    @if (a.at) { <span class="faint">{{ dateTime(a.at) }}</span> }
                    <a class="btn" routerLink="/journey" [queryParams]="journeyParams(a)">Open journey</a>
                  </div>
                </li>
              }
            </ul>
            @if (attention().length > ATTENTION_SHOWN) {
              <button type="button" class="btn more" (click)="showAll.set(!showAll())">{{ showAll() ? 'Show fewer' : 'Show all ' + attention().length }}</button>
            }
            <p class="faint foot">Sorted by urgency. Lab results are those resulted in the last {{ d.settings.attentionLookbackDays }} days with a flag and no review in HIS. HEWS threshold: {{ d.settings.hewsThreshold }}.</p>
          }
        </section>

        <!-- 2. Post-op recovery trend -->
        <section class="card" aria-labelledby="h-rec">
          <div class="sec-head"><h2 id="h-rec">Post-op recovery trend</h2><span class="faint">First {{ d.settings.recoveryHours }} h after surgery</span></div>
          @if (d.recovery.length === 0) {
            <p class="empty">No patient of this doctor is within {{ d.settings.recoveryHours }} h of the end of surgery.</p>
          } @else {
            <div class="rec-grid">
              @for (r of d.recovery; track r.reservationId) {
                <article class="rec" [class.alert-above]="r.alert === 'above'" [class.alert-rising]="r.alert === 'rising'">
                  <header>
                    <div>
                      <strong>{{ r.patientName || 'Patient ' + r.patientId }}</strong>
                      <span class="faint"> · MRN {{ r.patientId }}</span>
                      <div class="muted small">{{ r.procedures || 'Procedure not recorded' }}</div>
                      <div class="faint small">Surgery ended {{ dateTime(r.surgeryEnd) }} · {{ hoursText(r.hoursSinceSurgery) }} ago</div>
                    </div>
                    <div class="rec-flags">
                      @if (r.alert === 'above') { <span class="chip bad">HEWS {{ r.latestHews }}, above {{ d.settings.hewsThreshold }}</span> }
                      @else if (r.alert === 'rising') { <span class="chip warn">HEWS rising ({{ r.latestHews }})</span> }
                      @else if (r.latestHews !== null) { <span class="chip good">HEWS {{ r.latestHews }}</span> }
                    </div>
                  </header>
                  @if (postOpCount(r) === 0) {
                    <p class="notice warn small">No vitals recorded in HIS since the end of surgery.</p>
                  }
                  <div class="charts-row">
                    @for (c of chartData().get(r.reservationId) ?? []; track c.label) {
                      <v-trend [label]="c.label" [unit]="c.unit" [series]="c.series" [domain]="c.domain" [marker]="c.marker"
                               [threshold]="c.threshold" [latest]="c.latest" [decimals]="c.decimals" [floor]="c.floor" />
                    }
                  </div>
                  <a class="btn" routerLink="/journey" [queryParams]="{ reservation: r.reservationId, admission: r.admissionNo, patient: r.patientId }">Open journey</a>
                </article>
              }
            </div>
          }
        </section>

        <!-- 3. Surgery summary cards -->
        <section class="card" aria-labelledby="h-sum">
          <div class="sec-head"><h2 id="h-sum">Recent surgeries</h2><span class="faint">{{ d.from }} to {{ d.to }} · latest {{ d.surgeries.length }}</span></div>
          @if (d.surgeries.length === 0) {
            <p class="empty">No surgery of this doctor's patients took place in this period.</p>
          } @else {
            <div class="sum-grid">
              @for (s of d.surgeries; track s.reservationId) {
                <article class="sum">
                  <header>
                    <div>
                      <strong>{{ s.patientName || 'Patient ' + s.patientId }}</strong> <span class="faint">· MRN {{ s.patientId }}</span>
                      <div class="muted small">{{ s.procedures || 'Procedure not recorded' }}</div>
                    </div>
                    <span class="faint small right">{{ date(s.operationDate) }}<br />{{ s.theatre || 'Theatre not recorded' }}</span>
                  </header>
                  <dl class="kv small">
                    <dt>Surgeon</dt><dd>{{ s.surgeon || 'Not recorded' }}</dd>
                    <dt>Planned</dt><dd>{{ span(s.plannedStart, s.plannedEnd, s.plannedMinutes) }}</dd>
                    <dt>Actual</dt>
                    <dd>{{ span(s.actualStart, s.actualEnd, s.actualMinutes) }}
                      @if (s.startDelayMinutes !== null) {
                        <span class="chip" [class.warn]="s.startDelayMinutes > d.settings.lateStartMinutes" [class.good]="s.startDelayMinutes <= d.settings.lateStartMinutes">
                          {{ s.startDelayMinutes > d.settings.lateStartMinutes ? 'started ' + s.startDelayMinutes + ' min late' : 'started on time' }}</span>
                      }
                    </dd>
                    <dt>Anaesthesia</dt><dd>{{ s.anesthesiaType || 'Type not recorded' }} · ASA {{ s.asa || 'not recorded' }}</dd>
                    <dt>Blood loss</dt><dd>{{ s.bloodLoss || 'Not recorded' }}</dd>
                    <dt>Complications</dt><dd>{{ s.complications || 'Not recorded' }}</dd>
                    <dt>Specimens</dt>
                    <dd>{{ specimenText(s) }} <span class="chip" [class.good]="s.histopathology === 'back'" [class.warn]="s.histopathology === 'pending' || s.histopathology === 'no-order'">{{ histoText(s) }}</span></dd>
                  </dl>
                  <a class="btn" routerLink="/journey" [queryParams]="{ reservation: s.reservationId, admission: s.admissionNo, patient: s.patientId }">Open journey</a>
                </article>
              }
            </div>
          }
        </section>

        <!-- 4. Cancellations and reschedules -->
        <section class="card" aria-labelledby="h-can">
          <div class="sec-head"><h2 id="h-can">Cancellations and reschedules</h2><span class="faint">{{ d.from }} to {{ d.to }}</span></div>
          <div class="grid tiles stats">
            <div class="stat"><span class="faint">Cancelled</span><strong class="val">{{ d.disruptions.cancelled }}</strong></div>
            <div class="stat"><span class="faint">Rescheduled</span><strong class="val">{{ d.disruptions.rescheduled }}</strong></div>
            <div class="stat">
              <span class="faint">Caused by missing pre-op work</span>
              <strong class="val">{{ d.disruptions.preOpShare === null ? '—' : pct(d.disruptions.preOpShare) }}</strong>
              <span class="faint small">{{ d.disruptions.preOp }} of {{ d.disruptions.total }}</span>
            </div>
          </div>
          @if (d.disruptions.total === 0) {
            <p class="empty">No surgery of this doctor's patients was cancelled or rescheduled in this period.</p>
          } @else {
            <h3>By reason</h3>
            <div class="table-wrap">
              <table class="data">
                <thead><tr><th>Reason</th><th class="num">Cancelled</th><th class="num">Rescheduled</th><th class="num">Total</th><th>Share</th></tr></thead>
                <tbody>
                  @for (r of d.disruptions.byReason; track r.reason) {
                    <tr>
                      <td>{{ r.reason }} @if (r.preOp) { <span class="chip info">pre-op work</span> }</td>
                      <td class="num">{{ r.cancelled }}</td><td class="num">{{ r.rescheduled }}</td><td class="num"><strong>{{ r.total }}</strong></td>
                      <td class="bar-cell"><div class="bar"><span [style.width.%]="(r.total / d.disruptions.total) * 100"></span></div></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
            <details class="events">
              <summary>List ({{ d.disruptions.items.length }}{{ d.disruptions.total > d.disruptions.items.length ? ' of ' + d.disruptions.total : '' }}, latest first)</summary>
              <div class="table-wrap">
                <table class="data">
                  <thead><tr><th>What</th><th>Date</th><th>Patient</th><th>Reason</th><th></th></tr></thead>
                  <tbody>
                    @for (e of d.disruptions.items; track $index) {
                      <tr>
                        <td><span class="chip" [class.bad]="e.kind === 'Cancelled'" [class.warn]="e.kind === 'Rescheduled'">{{ e.kind }}</span></td>
                        <td>{{ date(e.when) }}</td>
                        <td>{{ e.patientName || 'Patient ' + e.patientId }} <span class="faint">· MRN {{ e.patientId }}</span></td>
                        <td [class.faint]="!e.reasonRecorded">{{ e.reason }}</td>
                        <td>@if (e.reservationId) { <a routerLink="/journey" [queryParams]="{ reservation: e.reservationId, patient: e.patientId }">Journey</a> }</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            </details>
            <p class="faint foot">A reason counts as missing pre-op work when its text in HIS has a word starting with: {{ d.disruptions.preOpKeywords.join(', ') }}. A reason HIS does not hold shows as "No reason recorded".</p>
          }
        </section>

        <!-- 5. Booked against actual OR time -->
        <section class="card" aria-labelledby="h-or">
          <div class="sec-head"><h2 id="h-or">Booked against actual OR time</h2><span class="faint">{{ d.from }} to {{ d.to }}</span></div>
          @if (d.orTime.overall.cases === 0) {
            <p class="empty">No surgery of this doctor's patients took place in this period.</p>
          } @else {
            <div class="grid tiles stats">
              <div class="stat"><span class="faint">Surgeries</span><strong class="val">{{ d.orTime.overall.cases }}</strong></div>
              <div class="stat"><span class="faint">Average planned</span><strong class="val">{{ minutes(d.orTime.overall.avgPlannedMinutes) }}</strong></div>
              <div class="stat"><span class="faint">Average actual</span><strong class="val">{{ minutes(d.orTime.overall.avgActualMinutes) }}</strong>
                <span class="small" [class.bad]="(d.orTime.overall.avgDifferenceMinutes ?? 0) > 0" [class.good]="(d.orTime.overall.avgDifferenceMinutes ?? 0) < 0">{{ diff(d.orTime.overall.avgDifferenceMinutes) }}</span></div>
              <div class="stat"><span class="faint">Late starts (over {{ d.settings.lateStartMinutes }} min)</span>
                <strong class="val">{{ d.orTime.overall.lateStarts }} <span class="faint small">of {{ d.orTime.overall.startsMeasured }}</span></strong></div>
            </div>
            <div class="grid two">
              <div>
                <h3>By surgeon</h3>
                <div class="table-wrap">
                  <table class="data">
                    <thead><tr><th>Surgeon</th><th class="num">Cases</th><th class="num">Planned</th><th class="num">Actual</th><th class="num">Over / under</th><th class="num">Late starts</th></tr></thead>
                    <tbody>
                      @for (g of d.orTime.bySurgeon; track g.key) {
                        <tr>
                          <td>{{ g.key }}</td><td class="num">{{ g.cases }}</td><td class="num">{{ minutes(g.avgPlannedMinutes) }}</td><td class="num">{{ minutes(g.avgActualMinutes) }}</td>
                          <td class="num" [class.bad]="(g.avgDifferenceMinutes ?? 0) > 0" [class.good]="(g.avgDifferenceMinutes ?? 0) < 0">{{ diff(g.avgDifferenceMinutes) }}</td>
                          <td class="num">{{ lateText(g) }}</td>
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              </div>
              <div>
                <h3>By procedure</h3>
                <div class="table-wrap">
                  <table class="data">
                    <thead><tr><th>Main procedure</th><th class="num">Cases</th><th class="num">Planned</th><th class="num">Actual</th><th class="num">Over / under</th><th class="num">Late starts</th></tr></thead>
                    <tbody>
                      @for (g of d.orTime.byProcedure; track g.key) {
                        <tr>
                          <td>{{ g.key }}</td><td class="num">{{ g.cases }}</td><td class="num">{{ minutes(g.avgPlannedMinutes) }}</td><td class="num">{{ minutes(g.avgActualMinutes) }}</td>
                          <td class="num" [class.bad]="(g.avgDifferenceMinutes ?? 0) > 0" [class.good]="(g.avgDifferenceMinutes ?? 0) < 0">{{ diff(g.avgDifferenceMinutes) }}</td>
                          <td class="num">{{ lateText(g) }}</td>
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              </div>
            </div>
            <p class="faint foot">Planned is TimeStart to TimeEnd of the OR reservation, actual is the recorded surgery start to end. A case without both counts in "Cases" but not in the averages.</p>
          }
        </section>
      } @else if (busy()) {
        <p class="muted">Loading from HIS…</p>
      }
    }
  `,
  styles: `
    h1 { margin: 0 0 4px; }
    .head { margin-bottom: 16px; }
    .filters { display: flex; flex-wrap: wrap; gap: 12px; align-items: flex-end; margin-bottom: 16px; }
    .filters .note { flex: 1; min-width: 220px; }
    .sec-head { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; margin-bottom: 12px; }
    .sec-head h2 { margin: 0; }
    .empty { margin: 0; padding: 12px 14px; border-radius: var(--radius-sm); background: var(--surface-2); color: var(--text-2); }
    .small { font-size: 12.5px; }
    .right { text-align: right; }
    .foot { margin: 12px 0 0; font-size: 12.5px; }
    .more { margin-top: 10px; }
    .filter-row { display: flex; gap: 6px; flex-wrap: wrap; margin-bottom: 12px; }
    .chip.pick { cursor: pointer; font: inherit; font-size: 12px; font-weight: 600; }
    .chip.pick::before { display: none; }
    .chip.pick.on { background: var(--accent-soft); color: var(--accent-strong); border-color: var(--accent); }

    ul.attn { list-style: none; margin: 0; padding: 0; display: grid; gap: 8px; }
    ul.attn li { display: grid; grid-template-columns: 84px 1fr auto; gap: 12px; align-items: start; padding: 10px 12px; border-radius: var(--radius-sm);
                 border: 1px solid var(--border); border-left: 4px solid var(--border-strong); background: var(--surface-solid); }
    ul.attn li.u-critical { border-left-color: var(--bad); background: linear-gradient(90deg, var(--bad-soft), transparent 40%), var(--surface-solid); }
    ul.attn li.u-high { border-left-color: var(--warn); }
    ul.attn li.u-normal { border-left-color: var(--accent); }
    .tag { font-size: 11px; font-weight: 700; letter-spacing: .05em; text-transform: uppercase; color: var(--text-3); padding-top: 2px; }
    .body { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
    .who { font-size: 13px; }
    .side { display: flex; flex-direction: column; align-items: flex-end; gap: 6px; text-align: right; font-size: 12.5px; white-space: nowrap; }

    .rec-grid, .sum-grid { display: grid; gap: 14px; grid-template-columns: repeat(auto-fill, minmax(min(100%, 420px), 1fr)); }
    .rec, .sum { display: flex; flex-direction: column; gap: 10px; padding: 14px; border: 1px solid var(--border); border-radius: var(--radius-sm); background: var(--surface-solid); min-width: 0; }
    .rec.alert-above { border-color: var(--bad); }
    .rec.alert-rising { border-color: var(--warn); }
    .rec header, .sum header { display: flex; justify-content: space-between; gap: 10px; align-items: flex-start; }
    .rec-flags { display: flex; flex-direction: column; gap: 4px; align-items: flex-end; }
    .charts-row { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 180px), 1fr)); gap: 12px; }
    .rec .btn, .sum .btn { align-self: flex-start; margin-top: auto; }
    .sum dl.kv { grid-template-columns: max-content 1fr; }
    .sum dd .chip { margin-left: 4px; }

    .stats { margin-bottom: 14px; }
    .stat { display: flex; flex-direction: column; gap: 2px; padding: 12px 14px; border: 1px solid var(--border); border-radius: var(--radius-sm); background: var(--surface-solid); }
    .stat strong { font-size: 24px; letter-spacing: -.02em; font-variant-numeric: tabular-nums; }
    .bar-cell { width: 28%; min-width: 80px; }
    .events { margin-top: 12px; }
    .events summary { margin-bottom: 10px; color: var(--accent-strong); font-weight: 600; }
    h3 { margin-top: 14px; }

    @media (max-width: 640px) {
      ul.attn li { grid-template-columns: 1fr; gap: 6px; }
      .side { flex-direction: row; align-items: center; justify-content: space-between; text-align: left; }
      .rec header, .sum header { flex-direction: column; }
      .rec-flags { align-items: flex-start; }
      .right { text-align: left; }
    }
  `,
})
export class DashboardPage {
  private api = inject(Api);
  viewing = inject(Viewing);

  from = iso(new Date(Date.now() - 6 * 86_400_000)); // default period: the last 7 days, today included
  to = iso(new Date());
  busy = signal(false);
  error = signal<string | null>(null);
  data = signal<Dashboard | null>(null);
  kindFilter = signal<AttentionItem['kind'] | null>(null);

  attention = computed(() => {
    const k = this.kindFilter();
    return (this.data()?.attention.items ?? []).filter(a => k === null || a.kind === k);
  });
  readonly ATTENTION_SHOWN = 8;
  showAll = signal(false);
  shownAttention = computed(() => (this.showAll() ? this.attention() : this.attention().slice(0, this.ATTENTION_SHOWN)));
  kinds = computed(() => {
    const items = this.data()?.attention.items ?? [];
    return (Object.keys(KIND_LABEL) as AttentionItem['kind'][])
      .map(kind => ({ kind, label: KIND_LABEL[kind], count: items.filter(a => a.kind === kind).length }))
      .filter(k => k.count > 0);
  });

  /** The charts of every recovering patient, built once per load. */
  chartData = computed(() => new Map((this.data()?.recovery ?? []).map(r => [r.reservationId, this.charts(r)] as const)));

  constructor() {
    // Load again whenever the admin switches to another doctor.
    effect(() => {
      const doctor = this.viewing.doctor();
      untracked(() => {
        this.data.set(null);
        this.kindFilter.set(null);
        if (doctor) void this.load();
      });
    });
  }

  async load(): Promise<void> {
    const doctor = this.viewing.doctor();
    if (!doctor) return;
    this.busy.set(true); this.error.set(null);
    try {
      const d = await firstValueFrom(this.api.get<Dashboard>('dashboard', { doctorId: doctor.doctorId, from: this.from, to: this.to }));
      if (this.viewing.doctor()?.doctorId === doctor.doctorId) this.data.set(d);
    } catch (e) { this.error.set(toApiError(e).message); }
    finally { this.busy.set(false); }
  }

  // ── Formatting for the template ──
  time = fmtTime;
  date = (v: string | null) => fmtDate(v, true);
  dateTime = fmtDateTime;
  minutes = fmtMinutes;
  diff = fmtDiff;
  pct = (v: number) => `${Math.round(v * 100)}%`;
  kindLabel = (k: AttentionItem['kind']) => KIND_LABEL[k];
  hoursText = (h: number) => (h < 1 ? `${Math.round(h * 60)} min` : `${Math.round(h * 10) / 10} h`);

  journeyParams(a: AttentionItem): Record<string, number> {
    const p: Record<string, number> = { patient: a.patientId };
    if (a.reservationId) p['reservation'] = a.reservationId;
    if (a.admissionNo) p['admission'] = a.admissionNo;
    if (a.bookingNo) p['booking'] = a.bookingNo;
    return p;
  }

  span(start: string | null, end: string | null, minutes: number | null): string {
    if (!start && !end) return 'Not recorded';
    return `${fmtTime(start)} – ${fmtTime(end)}${minutes !== null ? ` (${fmtMinutes(minutes)})` : ''}`;
  }

  specimenText(s: SurgeryCard): string {
    return s.specimens === 0 ? 'None sent' : `${s.specimens} sent`;
  }

  histoText(s: SurgeryCard): string {
    switch (s.histopathology) {
      case 'none': return 'no histopathology';
      case 'no-order': return 'no histopathology order in HIS';
      case 'pending': return 'histopathology pending';
      default: return 'histopathology back';
    }
  }

  lateText(g: OrTimeGroup): string {
    return g.startsMeasured === 0 ? '—' : `${g.lateStarts} of ${g.startsMeasured}`;
  }

  postOpCount(r: RecoveryPatient): number {
    const end = parseLocal(r.surgeryEnd)?.getTime() ?? 0;
    return r.points.filter(p => (parseLocal(p.at)?.getTime() ?? 0) >= end).length;
  }

  /** The five trend charts of one patient, on a shared time axis with the end of surgery marked. */
  charts(r: RecoveryPatient): { label: string; unit: string; series: TrendSeries[]; domain: [number, number]; marker: number; threshold: number | null; latest: string; decimals: number; floor: number | null }[] {
    const end = parseLocal(r.surgeryEnd)!.getTime();
    const times = r.points.map(p => parseLocal(p.at)!.getTime());
    const domain: [number, number] = [Math.min(end, ...times), Math.max(end + 3_600_000, ...times)];
    const series = (name: string, color: string, pick: (p: RecoveryPoint) => number | null): TrendSeries =>
      ({ name, color, points: r.points.map(p => ({ t: parseLocal(p.at)!.getTime(), v: pick(p) })) });
    const last = <T,>(pick: (p: RecoveryPoint) => T | null): T | null => {
      for (let i = r.points.length - 1; i >= 0; i--) { const v = pick(r.points[i]); if (v !== null) return v; }
      return null;
    };
    const text = (v: number | null, d = 0) => (v === null ? '' : v.toFixed(d));
    const threshold = this.data()?.settings.hewsThreshold ?? null;
    const sys = last(p => p.systolic), dia = last(p => p.diastolic);
    return [
      { label: 'Blood pressure', unit: 'mmHg', series: [series('Systolic', 'var(--chart-1)', p => p.systolic), series('Diastolic', 'var(--chart-3)', p => p.diastolic)],
        domain, marker: end, threshold: null, latest: sys !== null && dia !== null ? `${sys}/${dia}` : '', decimals: 0, floor: null },
      { label: 'Pulse', unit: 'bpm', series: [series('Pulse', 'var(--chart-2)', p => p.pulse)], domain, marker: end, threshold: null, latest: text(last(p => p.pulse)), decimals: 0, floor: null },
      { label: 'Temperature', unit: '°C', series: [series('Temperature', 'var(--chart-4)', p => p.temperature)], domain, marker: end, threshold: null, latest: text(last(p => p.temperature), 1), decimals: 1, floor: null },
      { label: 'SpO2', unit: '%', series: [series('SpO2', 'var(--chart-5)', p => p.spo2)], domain, marker: end, threshold: null, latest: text(last(p => p.spo2)), decimals: 0, floor: null },
      { label: 'HEWS', unit: 'score', series: [series('HEWS', 'var(--chart-6)', p => p.hews)], domain, marker: end, threshold, latest: text(last(p => p.hews)), decimals: 0, floor: 0 },
    ];
  }
}
