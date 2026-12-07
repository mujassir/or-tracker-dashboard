import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { AttentionItem, AttentionSection, DashboardHeader, DisruptionSection, OrTimeGroup, OrTimeSection, RecoveryPatient, RecoveryPoint, SurgeryCard } from '../core/models';
import { Period } from '../core/period';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtDateTime, fmtDiff, fmtMinutes, fmtTime, parseLocal } from '../shared/format';
import { Trend, TrendSeries } from '../shared/trend';

/** One part of the dashboard, read from HIS on its own request so a slow query holds up only its own section. */
class Section<T> {
  readonly data = signal<T | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  private seq = 0;

  /** Loads the section; a response that arrives after a newer load (or a reset) is ignored. Keeps the old data on screen while it reloads. */
  async load(fetch: () => Promise<T>): Promise<void> {
    const mine = ++this.seq;
    this.loading.set(true); this.error.set(null);
    try {
      const d = await fetch();
      if (mine === this.seq) this.data.set(d);
    } catch (e) {
      if (mine === this.seq) { this.error.set(toApiError(e).message); this.data.set(null); }
    } finally {
      if (mine === this.seq) this.loading.set(false);
    }
  }

  reset(): void { this.seq++; this.data.set(null); this.loading.set(false); this.error.set(null); }
}

type SectionKey = 'attention' | 'recovery' | 'surgeries' | 'disruptions' | 'orTime';

const KIND_LABEL: Record<AttentionItem['kind'], string> = { labs: 'Labs', readiness: 'Pre-op', booking: 'OR booking', hews: 'Post-op' };

/**
 * The doctor's landing dashboard (issue #1): what needs attention, post-op recovery, recent surgeries, cancellations and reschedules,
 * booked against actual OR time. All of it is read from HIS for the doctor being viewed.
 */
@Component({
  selector: 'v-dashboard',
  imports: [RouterLink, Trend, NgTemplateOutlet],
  template: `
    <div class="head">
      <div>
        <h1>Dashboard</h1>
        @if (viewing.doctor(); as d) {
          <p class="muted">The surgical patients of <strong>{{ d.name }}</strong>, read from HIS.
            @if (head.data(); as x) { <span class="faint">Updated {{ time(x.generatedAt) }}.</span> }</p>
        }
      </div>
    </div>

    @if (!viewing.doctor()) {
      <div class="card"><p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p></div>
    } @else {
      <p class="faint period-note">The period in the header covers recent surgeries, cancellations and OR time. The rest is as of now.</p>

      @if (head.error()) {
        <p class="notice bad" role="alert">{{ head.error() }} <button type="button" class="btn small-btn" (click)="load()">Try again</button></p>
      } @else {
        <!-- 1. Needs my attention -->
        <section class="card" aria-labelledby="h-attn" [attr.aria-busy]="attn.loading()" [class.stale]="attn.loading() && attn.data()">
          <div class="sec-head">
            <h2 id="h-attn">Needs my attention</h2>
            <span class="row">
              @if (attn.loading() && attn.data()) { <span class="refresh" role="status"><span class="spinner" aria-hidden="true"></span> Refreshing…</span> }
              @if (attn.data(); as a) {
                @if (a.critical) { <span class="chip bad">{{ a.critical }} critical</span> }
                @if (a.high) { <span class="chip warn">{{ a.high }} high</span> }
                @if (a.normal) { <span class="chip info">{{ a.normal }} to review</span> }
              }
            </span>
          </div>
          @if (attn.error()) {
            <ng-container *ngTemplateOutlet="failed; context: { msg: attn.error(), key: 'attention' }" />
          } @else if (ready(attn); as at) {
            @if (attention().length === 0) {
              <p class="empty">Nothing needs your attention right now: no unreviewed abnormal labs, no surgery in the next {{ hd()!.settings.surgeryWindowHours }} h that is not ready, no unconfirmed OR booking, no post-op HEWS to act on.</p>
            } @else {
              <div class="filter-row" role="group" aria-label="Show">
                <button type="button" class="chip pick" [class.on]="kindFilter() === null" (click)="kindFilter.set(null)">All {{ at.items.length }}</button>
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
              <p class="faint foot">Sorted by urgency. Lab results are those resulted in the last {{ hd()!.settings.attentionLookbackDays }} days with a flag and no review in HIS. HEWS threshold: {{ hd()!.settings.hewsThreshold }}.</p>
            }
          } @else {
            <ng-container *ngTemplateOutlet="skeleton; context: { rows: [1,1,1], label: 'what needs attention' }" />
          }
        </section>

        <!-- 2. Post-op recovery trend -->
        <section class="card" aria-labelledby="h-rec" [attr.aria-busy]="recovery.loading()" [class.stale]="recovery.loading() && recovery.data()">
          <div class="sec-head"><h2 id="h-rec">Post-op recovery trend</h2><span class="faint">@if (recovery.loading() && recovery.data()) { <span class="refresh" role="status"><span class="spinner" aria-hidden="true"></span> Refreshing…</span> } @if (hd(); as h) { First {{ h.settings.recoveryHours }} h after surgery }</span></div>
          @if (recovery.error()) {
            <ng-container *ngTemplateOutlet="failed; context: { msg: recovery.error(), key: 'recovery' }" />
          } @else if (ready(recovery); as rec) {
            @if (rec.length === 0) {
              <p class="empty">No patient of this doctor is within {{ hd()!.settings.recoveryHours }} h of the end of surgery.</p>
            } @else {
              <div class="rec-grid">
                @for (r of rec; track r.reservationId) {
                  <article class="rec" [class.alert-above]="r.alert === 'above'" [class.alert-rising]="r.alert === 'rising'">
                    <header>
                      <div>
                        <strong>{{ r.patientName || 'Patient ' + r.patientId }}</strong>
                        <span class="faint"> · MRN {{ r.patientId }}</span>
                        <div class="muted small">{{ r.procedures || 'Procedure not recorded' }}</div>
                        <div class="faint small">Surgery ended {{ dateTime(r.surgeryEnd) }} · {{ hoursText(r.hoursSinceSurgery) }} ago</div>
                      </div>
                      <div class="rec-flags">
                        @if (r.alert === 'above') { <span class="chip bad">HEWS {{ r.latestHews }}, above {{ hd()!.settings.hewsThreshold }}</span> }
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
          } @else {
            <ng-container *ngTemplateOutlet="skeleton; context: { rows: [1,1], label: 'post-op recovery' }" />
          }
        </section>

        <!-- 3. Surgery summary cards -->
        <section class="card" aria-labelledby="h-sum" [attr.aria-busy]="surgeries.loading()" [class.stale]="surgeries.loading() && surgeries.data()">
          <div class="sec-head"><h2 id="h-sum">Recent surgeries</h2><span class="faint">@if (surgeries.loading() && surgeries.data()) { <span class="refresh" role="status"><span class="spinner" aria-hidden="true"></span> Refreshing…</span> } {{ periodText() }}@if (surgeries.data(); as l) { · latest {{ l.length }} }</span></div>
          @if (surgeries.error()) {
            <ng-container *ngTemplateOutlet="failed; context: { msg: surgeries.error(), key: 'surgeries' }" />
          } @else if (ready(surgeries); as list) {
            @if (list.length === 0) {
              <p class="empty">No surgery of this doctor's patients took place in this period.</p>
            } @else {
              <div class="sum-grid">
                @for (s of list; track s.reservationId) {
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
                          <span class="chip" [class.warn]="s.startDelayMinutes > hd()!.settings.lateStartMinutes" [class.good]="s.startDelayMinutes <= hd()!.settings.lateStartMinutes">
                            {{ s.startDelayMinutes > hd()!.settings.lateStartMinutes ? 'started ' + s.startDelayMinutes + ' min late' : 'started on time' }}</span>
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
          } @else {
            <ng-container *ngTemplateOutlet="skeleton; context: { rows: [1,1], label: 'recent surgeries' }" />
          }
        </section>

        <!-- 4. Cancellations and reschedules -->
        <section class="card" aria-labelledby="h-can" [attr.aria-busy]="disruptions.loading()" [class.stale]="disruptions.loading() && disruptions.data()">
          <div class="sec-head"><h2 id="h-can">Cancellations and reschedules</h2><span class="faint">@if (disruptions.loading() && disruptions.data()) { <span class="refresh" role="status"><span class="spinner" aria-hidden="true"></span> Refreshing…</span> } {{ periodText() }}</span></div>
          @if (disruptions.error()) {
            <ng-container *ngTemplateOutlet="failed; context: { msg: disruptions.error(), key: 'disruptions' }" />
          } @else if (ready(disruptions); as x) {
            <div class="grid tiles stats">
              <div class="stat"><span class="faint">Cancelled</span><strong class="val">{{ x.cancelled }}</strong></div>
              <div class="stat"><span class="faint">Rescheduled</span><strong class="val">{{ x.rescheduled }}</strong></div>
              <div class="stat">
                <span class="faint">Caused by missing pre-op work</span>
                <strong class="val">{{ x.preOpShare === null ? '—' : pct(x.preOpShare) }}</strong>
                <span class="faint small">{{ x.preOp }} of {{ x.total }}</span>
              </div>
            </div>
            @if (x.total === 0) {
              <p class="empty">No surgery of this doctor's patients was cancelled or rescheduled in this period.</p>
            } @else {
              <h3>By reason</h3>
              <div class="table-wrap">
                <table class="data">
                  <thead><tr><th>Reason</th><th class="num">Cancelled</th><th class="num">Rescheduled</th><th class="num">Total</th><th>Share</th></tr></thead>
                  <tbody>
                    @for (r of x.byReason; track r.reason) {
                      <tr>
                        <td>{{ r.reason }} @if (r.preOp) { <span class="chip info">pre-op work</span> }</td>
                        <td class="num">{{ r.cancelled }}</td><td class="num">{{ r.rescheduled }}</td><td class="num"><strong>{{ r.total }}</strong></td>
                        <td class="bar-cell"><div class="bar"><span [style.width.%]="(r.total / x.total) * 100"></span></div></td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
              <details class="events">
                <summary>List ({{ x.items.length }}{{ x.total > x.items.length ? ' of ' + x.total : '' }}, latest first)</summary>
                <div class="table-wrap">
                  <table class="data">
                    <thead><tr><th>What</th><th>Date</th><th>Patient</th><th>Reason</th><th></th></tr></thead>
                    <tbody>
                      @for (e of x.items; track $index) {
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
              <p class="faint foot">A reason counts as missing pre-op work when its text in HIS has a word starting with: {{ x.preOpKeywords.join(', ') }}. A reason HIS does not hold shows as "No reason recorded".</p>
            }
          } @else {
            <ng-container *ngTemplateOutlet="skeleton; context: { rows: [1,1], label: 'cancellations and reschedules' }" />
          }
        </section>

        <!-- 5. Booked against actual OR time -->
        <section class="card" aria-labelledby="h-or" [attr.aria-busy]="orTime.loading()" [class.stale]="orTime.loading() && orTime.data()">
          <div class="sec-head"><h2 id="h-or">Booked against actual OR time</h2><span class="faint">@if (orTime.loading() && orTime.data()) { <span class="refresh" role="status"><span class="spinner" aria-hidden="true"></span> Refreshing…</span> } {{ periodText() }}</span></div>
          @if (orTime.error()) {
            <ng-container *ngTemplateOutlet="failed; context: { msg: orTime.error(), key: 'orTime' }" />
          } @else if (ready(orTime); as o) {
            @if (o.overall.cases === 0) {
              <p class="empty">No surgery of this doctor's patients took place in this period.</p>
            } @else {
              <div class="grid tiles stats">
                <div class="stat"><span class="faint">Surgeries</span><strong class="val">{{ o.overall.cases }}</strong></div>
                <div class="stat"><span class="faint">Average planned</span><strong class="val">{{ minutes(o.overall.avgPlannedMinutes) }}</strong></div>
                <div class="stat"><span class="faint">Average actual</span><strong class="val">{{ minutes(o.overall.avgActualMinutes) }}</strong>
                  <span class="small" [class.bad]="(o.overall.avgDifferenceMinutes ?? 0) > 0" [class.good]="(o.overall.avgDifferenceMinutes ?? 0) < 0">{{ diff(o.overall.avgDifferenceMinutes) }}</span></div>
                <div class="stat"><span class="faint">Late starts (over {{ hd()!.settings.lateStartMinutes }} min)</span>
                  <strong class="val">{{ o.overall.lateStarts }} <span class="faint small">of {{ o.overall.startsMeasured }}</span></strong></div>
              </div>
              <div class="grid two">
                <div>
                  <h3>By surgeon</h3>
                  <div class="table-wrap">
                    <table class="data">
                      <thead><tr><th>Surgeon</th><th class="num">Cases</th><th class="num">Planned</th><th class="num">Actual</th><th class="num">Over / under</th><th class="num">Late starts</th></tr></thead>
                      <tbody>
                        @for (g of o.bySurgeon; track g.key) {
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
                        @for (g of o.byProcedure; track g.key) {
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
          } @else {
            <ng-container *ngTemplateOutlet="skeleton; context: { rows: [1,1], label: 'OR time' }" />
          }
        </section>
      }
    }

    <ng-template #skeleton let-rows="rows" let-label="label">
      <div class="skel" role="status" aria-live="polite">
        <div class="skel-line w40"></div>
        @for (i of rows; track $index) { <div class="skel-block"></div> }
        <p class="faint small skel-note"><span class="spinner" aria-hidden="true"></span> Loading {{ label }} from HIS…</p>
      </div>
    </ng-template>
    <ng-template #failed let-msg="msg" let-key="key">
      <p class="notice bad" role="alert">{{ msg }} <button type="button" class="btn small-btn" (click)="reload(key)">Try again</button></p>
    </ng-template>
  `,
  styles: `
    h1 { margin: 0 0 4px; }
    .head { margin-bottom: 16px; }
    .period-note { margin: 0 0 16px; }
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

    /* Loading state of one section */
    section.stale > :not(.sec-head) { opacity: .55; transition: opacity .2s; }
    .refresh { display: inline-flex; align-items: center; gap: 6px; font-size: 12.5px; color: var(--text-3); }
    .small-btn { margin-left: 8px; padding: 2px 10px; font-size: 12.5px; }
    .skel { display: grid; gap: 10px; }
    .skel-line, .skel-block { border-radius: var(--radius-sm); background: linear-gradient(90deg, var(--surface-2) 25%, var(--border) 50%, var(--surface-2) 75%);
                              background-size: 200% 100%; animation: shimmer 1.3s ease-in-out infinite; }
    .skel-line { height: 14px; }
    .skel-line.w40 { width: 40%; }
    .skel-block { height: 56px; }
    .skel-note { display: inline-flex; align-items: center; gap: 8px; margin: 0; }
    .spinner { width: 12px; height: 12px; border-radius: 50%; border: 2px solid var(--border-strong); border-top-color: var(--accent); animation: spin .8s linear infinite; display: inline-block; }
    @keyframes shimmer { from { background-position: 200% 0; } to { background-position: -200% 0; } }
    @keyframes spin { to { transform: rotate(360deg); } }
    @media (prefers-reduced-motion: reduce) { .skel-line, .skel-block, .spinner { animation: none; } }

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

  period = inject(Period);
  /** Doctor, period and settings: a quick request, logged on the server as a dashboard view. */
  head = new Section<DashboardHeader>();
  attn = new Section<AttentionSection>();
  recovery = new Section<RecoveryPatient[]>();
  surgeries = new Section<SurgeryCard[]>();
  disruptions = new Section<DisruptionSection>();
  orTime = new Section<OrTimeSection>();
  kindFilter = signal<AttentionItem['kind'] | null>(null);

  hd = () => this.head.data();
  periodText = () => { const h = this.head.data(); return h ? `${h.from} to ${h.to}` : ''; };
  /** A section's data once the header (settings, period) is in too. */
  ready = <T,>(sec: Section<T>): T | null => (this.head.data() ? sec.data() : null);

  attention = computed(() => {
    const k = this.kindFilter();
    return (this.attn.data()?.items ?? []).filter(a => k === null || a.kind === k);
  });
  readonly ATTENTION_SHOWN = 8;
  showAll = signal(false);
  shownAttention = computed(() => (this.showAll() ? this.attention() : this.attention().slice(0, this.ATTENTION_SHOWN)));
  kinds = computed(() => {
    const items = this.attn.data()?.items ?? [];
    return (Object.keys(KIND_LABEL) as AttentionItem['kind'][])
      .map(kind => ({ kind, label: KIND_LABEL[kind], count: items.filter(a => a.kind === kind).length }))
      .filter(k => k.count > 0);
  });

  /** The charts of every recovering patient, built once per load. */
  chartData = computed(() => new Map((this.recovery.data() ?? []).map(r => [r.reservationId, this.charts(r)] as const)));

  private readonly all = [this.head, this.attn, this.recovery, this.surgeries, this.disruptions, this.orTime];

  constructor() {
    // Load again whenever the admin switches to another doctor.
    effect(() => {
      const doctor = this.viewing.doctor();
      untracked(() => {
        this.all.forEach(s => s.reset());
        this.kindFilter.set(null);
        this.showAll.set(false);
        if (doctor) this.load();
      });
    });
    // When the period in the header changes, only the sections that depend on it load again (the first run is the load above).
    let first = true;
    effect(() => {
      this.period.range();
      if (first) { first = false; return; }
      untracked(() => {
        if (!this.viewing.doctor()) return;
        void this.head.load(() => this.get<DashboardHeader>('dashboard', true));
        (['surgeries', 'disruptions', 'orTime'] as const).forEach(k => this.reload(k));
      });
    });
  }

  /** Every section at once, each on its own request, so each shows as soon as its own data is in. */
  load(): void {
    void this.head.load(() => this.get<DashboardHeader>('dashboard', true));
    (['attention', 'recovery', 'surgeries', 'disruptions', 'orTime'] as const).forEach(k => this.reload(k));
  }

  reload(key: SectionKey): void {
    switch (key) {
      case 'attention': void this.attn.load(() => this.get<AttentionSection>('dashboard/attention', false)); break;
      case 'recovery': void this.recovery.load(() => this.get<RecoveryPatient[]>('dashboard/recovery', false)); break;
      case 'surgeries': void this.surgeries.load(() => this.get<SurgeryCard[]>('dashboard/surgeries', true)); break;
      case 'disruptions': void this.disruptions.load(() => this.get<DisruptionSection>('dashboard/disruptions', true)); break;
      case 'orTime': void this.orTime.load(() => this.get<OrTimeSection>('dashboard/or-time', true)); break;
    }
  }

  private get<T>(path: string, withPeriod: boolean): Promise<T> {
    const doctor = this.viewing.doctor();
    if (!doctor) return Promise.reject(new Error('Pick a doctor first.'));
    const params = withPeriod ? { doctorId: doctor.doctorId, ...this.period.range() } : { doctorId: doctor.doctorId };
    return firstValueFrom(this.api.get<T>(path, params));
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
    const threshold = this.head.data()?.settings.hewsThreshold ?? null;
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
