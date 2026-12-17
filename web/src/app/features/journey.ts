import { Component, computed, effect, ElementRef, HostListener, inject, signal, untracked, viewChild } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { Journey, JourneyStep, StageStatus } from '../core/models';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtDateTime } from '../shared/format';
import { OrTimes } from '../shared/or-times';
import { StageStrip, StripStage } from '../shared/stage-strip';
import { StepTimeline, TimelineTarget } from '../shared/step-timeline';

/** Where the chosen journey view (list or wizard) is kept between visits. */
const VIEW_KEY = 'ortracker.journeyView';

/** Issue #4: one patient's full timeline and pre-op vs post-op comparison. */
@Component({
  selector: 'v-journey',
  host: { '[class.wiz-fill]': "view() === 'wizard' && !!data()" },
  imports: [RouterLink, StageStrip, StepTimeline, OrTimes, NgTemplateOutlet],
  template: `
    @if (!viewing.doctor()) {
      <div class="card"><p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p></div>
    } @else if (!target()) {
      <div class="card"><p class="notice warn">Open a journey from the <a routerLink="/patients">Patients</a> list or a dashboard card (needs an OR reservation id).</p></div>
    } @else {
      @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }
      @if (busy() && !data()) { <p class="muted">Loading journey from HIS…</p> }

      @if (data(); as j) {
        @if (view() === 'wizard') {
          <!-- Wizard: a one-line patient bar (details on demand), then one step at a time. -->
          <header class="pt-bar" aria-labelledby="h-patient">
            <div class="pt-line">
              <h1 id="h-patient" class="pt-name">{{ j.header.patientName || 'Patient ' + j.header.patientId }}</h1>
              <span class="faint">MRN {{ j.header.mrn || j.header.patientId }}@if (j.header.ageYears !== null || j.header.sex) { · {{ j.header.ageYears ?? '—' }}{{ j.header.sex ? ', ' + j.header.sex : '' }} }</span>
              @for (p of procs(j.header.procedures); track $index) {
                <span class="proc sm">@if (p.code) {<span class="proc-code">{{ p.code }}</span>}<strong class="proc-name">{{ p.name }}</strong></span>
              }
              <span class="faint">{{ j.header.theatre || 'Theatre not recorded' }} · {{ date(j.header.orDate) }}</span>
              @if (j.header.priority) { <span class="chip" [class.bad]="j.header.priority === 'Emergency'" [class.info]="j.header.priority !== 'Emergency'">{{ j.header.priority }}</span> }
            </div>
            <div class="pt-actions">
              <button type="button" class="btn sm" (click)="showFacts.set(!showFacts())" [attr.aria-expanded]="showFacts()" aria-controls="pt-facts">
                Patient details <span aria-hidden="true">{{ showFacts() ? '▴' : '▾' }}</span></button>
              <ng-container *ngTemplateOutlet="viewToggle" />
            </div>
            @if (showFacts()) { <div id="pt-facts"><ng-container *ngTemplateOutlet="facts; context: { $implicit: j }" /></div> }
          </header>

          <section class="card wizard" aria-labelledby="h-wiz">
            <!-- Kept in view under the top bar while the step below scrolls, as the list view's journey graph is. -->
            <div class="wiz-strip">
              <v-stage-strip [stages]="wizardStages()" [interactive]="true" [times]="true" [selected]="wizStep()?.id ?? null" (pick)="wizGo($event)" />
            </div>
            @if (wizStep(); as w) {
              <div class="wiz-head" [class]="w.status">
                <span class="num" aria-hidden="true">{{ w.step?.number ?? '' }}</span>
                <div class="body">
                  <h2 id="h-wiz">{{ w.title }}</h2>
                  @if (w.step; as s) {
                    @if (s.warning) { <span class="chip bad">{{ s.warning }}</span> }
                    <span class="status-line">
                      @if (s.status === 'missing') { <span class="chip warn">{{ s.missingMessage }}</span> }
                      @else if (s.status === 'pending') { <span class="chip info">Pending</span> <span class="muted">{{ s.what }}</span> }
                      @else { <span class="chip good">Done</span> <span class="muted">{{ s.what || 'Recorded in HIS' }}</span> }
                    </span>
                    <span class="faint small">@if (s.when) { {{ dateTime(s.when) }} } @if (s.who) { · {{ s.who }} }</span>
                  } @else {
                    <span class="faint small">After surgery: post-op vitals, labs and pre-op vs post-op</span>
                  }
                </div>
              </div>
              <div class="wiz-body">
                @if (w.step; as s) {
                  @if (s.sections.length) { <ng-container *ngTemplateOutlet="stepDetail; context: { $implicit: s }" /> }
                  @else { <p class="empty">{{ s.missingMessage || 'No details recorded in HIS for this step.' }}</p> }
                } @else {
                  <!-- Post-Op: every step after surgery, then the comparison, on one page, beside one timeline of all their events. -->
                  <div class="sdw"><div class="sd" [class.has-tl]="postOpEventCount() > 1">
                  @if (postOpEventCount() > 1) {
                    <v-step-timeline [steps]="postOpSteps()" role="region" aria-label="After surgery timeline"
                                     (hover)="hoverTarget($event)" (pick)="goSection($event.step, $event.section)" />
                  }
                  <div class="sd-main">
                  @for (s of postOpSteps(); track s.id) {
                    <section class="po" [class]="s.status" [attr.aria-labelledby]="'po-' + s.id">
                      <div class="po-head">
                        <span class="po-dot" aria-hidden="true"></span>
                        <div class="body">
                          <h3 [id]="'po-' + s.id">{{ s.title }}</h3>
                          <span class="status-line">
                            @if (s.status === 'missing') { <span class="chip warn">{{ s.missingMessage }}</span> }
                            @else if (s.status === 'pending') { <span class="chip info">Pending</span> <span class="muted">{{ s.what }}</span> }
                            @else { <span class="chip good">Done</span> <span class="muted">{{ s.what || 'Recorded in HIS' }}</span> }
                          </span>
                          <span class="faint small">@if (s.when) { {{ dateTime(s.when) }} } @if (s.who) { · {{ s.who }} }</span>
                        </div>
                      </div>
                      @if (s.sections.length) { <div class="po-detail"><ng-container *ngTemplateOutlet="stepDetail; context: { $implicit: s, tl: false }" /></div> }
                    </section>
                  }
                  <section class="po" aria-labelledby="po-compare">
                    <div class="po-head"><span class="po-dot" aria-hidden="true"></span>
                      <div class="body"><h3 id="po-compare">Pre-op vs post-op</h3><span class="faint small">Latest value on each side of surgery</span></div></div>
                    <ng-container *ngTemplateOutlet="comparison; context: { $implicit: j }" />
                  </section>
                  </div></div></div>
                }
              </div>
              <footer class="wiz-nav">
                <button type="button" class="btn" (click)="wizMove(-1)" [disabled]="wizIndex() === 0">
                  ‹ Previous<span class="nav-name">{{ navName(-1) }}</span></button>
                <span class="faint small hint">← → keys move between steps</span>
                <button type="button" class="btn primary" (click)="wizMove(1)" [disabled]="wizIndex() >= wizardStages().length - 1">
                  Next<span class="nav-name">{{ navName(1) }}</span>&nbsp;›</button>
              </footer>
            }
          </section>
        } @else {
        <header class="patient-top" aria-labelledby="h-patient">
          <div class="pt-head">
            <div>
              <h1 id="h-patient">{{ j.header.patientName || 'Patient ' + j.header.patientId }}</h1>
              <p class="faint pt-meta">MRN {{ j.header.mrn || j.header.patientId }}
                @if (j.header.ageYears !== null || j.header.sex) { · {{ j.header.ageYears ?? '—' }}{{ j.header.sex ? ', ' + j.header.sex : '' }} }
                @if (j.header.admissionNumber) { · Adm {{ j.header.admissionNumber }} }
              </p>
            </div>
            <div class="pt-actions">
              @if (j.header.priority) { <span class="chip" [class.bad]="j.header.priority === 'Emergency'" [class.info]="j.header.priority !== 'Emergency'">{{ j.header.priority }}</span> }
              <ng-container *ngTemplateOutlet="viewToggle" />
            </div>
          </div>
          <ng-container *ngTemplateOutlet="facts; context: { $implicit: j }" />
        </header>

        <!-- Pinned below the top bar while the steps scroll, so any step is one click away. -->
        <section class="card graph" #graph aria-labelledby="h-graph">
          <div class="sec-head"><h2 id="h-graph">Patient journey</h2><span class="faint">{{ j.header.patientName || 'Patient ' + j.header.patientId }} · select a step to see it below</span></div>
          <v-stage-strip [stages]="flowStages()" [interactive]="true" [times]="true" [selected]="openId()" (pick)="goTo($event)" />
        </section>

        <section class="card" aria-labelledby="h-cmp">
          <div class="sec-head"><h2 id="h-cmp">Pre-op vs post-op</h2><span class="faint">Latest value on each side of surgery</span></div>
          <ng-container *ngTemplateOutlet="comparison; context: { $implicit: j }" />
        </section>

        <section class="timeline" aria-label="Journey steps">
          <h2 class="flow-head">OR flow</h2>
          @for (s of j.steps; track s.id) {
            @if (s.id === firstAfterId()) { <h2 class="flow-head" id="step-postop">After surgery</h2> }
            <article class="card step" [id]="'step-' + s.id" [class]="s.status" [class.open]="openId() === s.id">
              <button type="button" class="step-head" (click)="toggle(s.id)" [attr.aria-expanded]="openId() === s.id">
                <span class="num">{{ s.number }}</span>
                <span class="body">
                  <strong>{{ s.title }}</strong>
                  @if (s.warning) { <span class="chip bad">{{ s.warning }}</span> }
                  <span class="status-line">
                    @if (s.status === 'missing') {
                      <span class="chip warn">{{ s.missingMessage }}</span>
                    } @else if (s.status === 'pending') {
                      <span class="chip info">Pending</span> <span class="muted">{{ s.what }}</span>
                    } @else {
                      <span class="muted">{{ s.what || 'Recorded in HIS' }}</span>
                    }
                  </span>
                  <span class="faint small">@if (s.when) { {{ dateTime(s.when) }} } @if (s.who) { · {{ s.who }} }</span>
                </span>
                <span class="chev" aria-hidden="true">{{ openId() === s.id ? '▾' : '▸' }}</span>
              </button>
              @if (openId() === s.id && s.sections.length) {
                <div class="detail"><ng-container *ngTemplateOutlet="stepDetail; context: { $implicit: s }" /></div>
              }
            </article>
          }
        </section>
        }
      }
    }

    <ng-template #viewToggle>
      <div class="seg" role="group" aria-label="Journey view">
        <button type="button" [class.on]="view() === 'list'" [attr.aria-pressed]="view() === 'list'" (click)="setView('list')" title="All steps in one list">
          <svg viewBox="0 0 24 24" width="15" height="15" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><path d="M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01"/></svg>List</button>
        <button type="button" [class.on]="view() === 'wizard'" [attr.aria-pressed]="view() === 'wizard'" (click)="setView('wizard')" title="One step at a time">
          <svg viewBox="0 0 24 24" width="15" height="15" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="5" cy="12" r="2.5"/><circle cx="19" cy="12" r="2.5"/><path d="M7.5 12h9M13 8.5l3.5 3.5-3.5 3.5"/></svg>Wizard</button>
      </div>
    </ng-template>

    <ng-template #facts let-j>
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
        @if (j.header.admissionNumber) { <div><dt>Admission</dt><dd>{{ j.header.admissionNumber }}</dd></div> }
      </dl>
    </ng-template>

    <ng-template #comparison let-j>
      @if (j.comparison.length === 0) {
        <p class="faint">No pre-op or post-op value recorded in HIS for these measures.</p>
      } @else {
      <div class="table-wrap">
        <table class="data cmp">
          <thead><tr><th>Measure</th><th>Pre-op</th><th></th><th>Post-op</th><th>Change</th></tr></thead>
          <tbody>
            @for (c of j.comparison; track c.key) {
              <tr [class.hi]="c.highlight">
                <td>{{ c.label }} @if (c.unit) { <span class="faint">{{ c.unit }}</span> }</td>
                <!-- The value only; when it was taken shows on hover. -->
                <td [attr.title]="c.preAt ? dateTime(c.preAt) : null">{{ c.preValue ?? '—' }}</td>
                <td class="arrow" aria-hidden="true">→</td>
                <td [attr.title]="c.postAt ? dateTime(c.postAt) : null">{{ c.postValue ?? '—' }}</td>
                <td [class.up]="c.direction === 'up'" [class.down]="c.direction === 'down'">
                  {{ c.change || c.detail || '—' }}
                </td>
              </tr>
            }
          </tbody>
        </table>
      </div>
      }
    </ng-template>

    <ng-template #stepDetail let-s let-tl="tl">
      <!-- The step's own timeline beside its sections (a wide step), or above them (a narrow one). Not on the Post-Op stage (tl false),
           which has one timeline for all its steps. -->
      <div class="sdw"><div class="sd" [class.has-tl]="tl !== false && (s.events?.length ?? 0) > 1">
      @if (tl !== false && (s.events?.length ?? 0) > 1) {
        <v-step-timeline [steps]="[s]" role="region" [attr.aria-label]="s.title + ' timeline'"
                         (hover)="hoverTarget($event)" (pick)="goSection($event.step, $event.section)" />
      }
      <div class="sd-main">
      @for (sec of s.sections; track sec.title) {
        <div class="block" [id]="secId(s, sec.title)" [class.hl]="hoverSec() === secId(s, sec.title)" [class.flash]="flashSec() === secId(s, sec.title)">
          <h3>{{ sec.title }}</h3>
          @if (sec.fields.length) {
            <dl class="kv small">
              @for (f of sec.fields; track f.label) {
                @if (f.value) { <dt [class.warn-f]="f.tone === 'warn'">{{ f.label }}</dt><dd [class.warn-f]="f.tone === 'warn'">@if (f.tone === 'warn') { <span class="warn-dot" aria-hidden="true"></span> }{{ f.value }}</dd> }
              }
            </dl>
          }
          @if (s.id === 'or-reception' && sec.title === 'Pre-op checklist' && sec.rows?.length) {
            <!-- The checklist as counts by answer; a count lists its items, the same count again closes the list. -->
            <div class="answers" role="group" aria-label="Checklist items by answer">
              @for (a of answerCounts(sec.rows); track a.answer) {
                <!-- A count of 0 shows, but has nothing to list: not clickable. -->
                <button type="button" class="answer" [class]="a.cls" [class.on]="checkAnswer() === a.answer" [attr.aria-pressed]="checkAnswer() === a.answer"
                        [disabled]="a.count === 0" (click)="checkAnswer.set(checkAnswer() === a.answer ? null : a.answer)">
                  {{ a.label }}: <strong>{{ a.count }}</strong>
                </button>
              }
            </div>
            @if (checkAnswer() !== null && answerRows(sec.rows, checkAnswer()!).length) {
              @let picked = checkAnswer()!;
              <ul class="answer-list" [class]="picked === 'Yes' ? 'yes' : picked === 'No' ? 'no' : 'none'">
                @for (row of answerRows(sec.rows, picked); track $index) {
                  <li><span class="item">{{ row['Item'] }}</span>@if (row['Comments']) { <span class="note">{{ row['Comments'] }}</span> }</li>
                }
              </ul>
            }
          } @else if (s.id === 'or' && sec.title === 'OR Timeline' && sec.rows?.length) {
            <!-- The OR times as a journey along the time they took. -->
            <v-or-times [rows]="sec.rows" />
          } @else if (sec.rows?.length) {
            <div class="table-wrap">
              <table class="data sec-table">
                <thead><tr>@for (k of keys(sec.rows[0]); track k) { <th>{{ k }}</th> }</tr></thead>
                <tbody>
                  @for (row of sec.rows; track $index) {
                    <tr>@for (k of keys(row); track k) {
                      <td [class.long]="(row[k]?.length ?? 0) > 40" [class.date]="isDate(row[k])">
                        <!-- A checklist answer as a tag: Yes green, No red. -->
                        @if (row[k] === 'Yes') { <span class="chip good">Yes</span> }
                        @else if (row[k] === 'No') { <span class="chip bad">No</span> }
                        @else { {{ row[k] || '—' }} }
                      </td>
                    }</tr>
                  }
                </tbody>
              </table>
            </div>
          }
        </div>
      }
      </div>
      </div></div>
    </ng-template>
  `,
  styles: `
    .patient-top { margin: 0 0 16px; }
    .pt-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; }
    .pt-head h1 { margin: 0 0 2px; }
    .pt-meta { margin: 0; }
    .pt-actions { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
    /* List / wizard switch */
    .seg button { display: inline-flex; align-items: center; gap: 6px; }
    .btn.sm { padding: 4px 10px; font-size: 12.5px; }
    /* Wizard: a compact patient bar */
    .pt-bar { display: grid; gap: 8px; margin: 0 0 12px; padding: 10px 14px; border: 1px solid var(--border); border-radius: var(--radius-sm); background: var(--surface-solid);
              grid-template-columns: 1fr auto; align-items: center; }
    .pt-bar > #pt-facts { grid-column: 1 / -1; border-top: 1px solid var(--border); }
    .pt-line { display: flex; align-items: center; gap: 6px 12px; flex-wrap: wrap; min-width: 0; font-size: 13px; }
    .pt-name { margin: 0; font-size: 17px; }
    .proc.sm { margin: 0; padding: 1px 8px; font-size: 12.5px; }
    .wizard { display: grid; gap: 14px; grid-template-columns: minmax(0, 1fr); }
    .wiz-strip { position: sticky; top: var(--ctx-h, 63px); z-index: 5; margin: -20px -22px 0; padding: 16px 22px 8px;
                 background: var(--surface-solid); border-radius: var(--radius) var(--radius) 0 0; box-shadow: 0 8px 18px -12px rgba(15, 23, 42, .35); }
    .wiz-head { display: grid; grid-template-columns: 36px 1fr; gap: 12px; align-items: start; padding-top: 12px; border-top: 1px solid var(--border); }
    .wiz-head h2 { margin: 0; }
    .wiz-head.missing .num { background: var(--surface-2); color: var(--text-3); }
    .wiz-head.done .num { background: var(--good); color: var(--on-good); }
    .wiz-head.pending .num { background: var(--warn); color: var(--on-warn); }
    .wiz-body { display: grid; gap: 14px; min-height: 120px; padding-left: 48px; grid-template-columns: minmax(0, 1fr); min-width: 0; }
    .wiz-body .block h3 { margin-top: 0; }
    /* The buttons stay in view at the bottom of the window while a long step scrolls under them. */
    .wiz-nav { display: flex; justify-content: space-between; align-items: center; gap: 10px; flex-wrap: wrap;
               position: sticky; bottom: 0; z-index: 2; margin: 0 -20px -18px; padding: 12px 20px;
               border-top: 1px solid var(--border); border-radius: 0 0 var(--radius) var(--radius);
               background: var(--surface-solid); box-shadow: 0 -6px 16px -10px rgba(0, 0, 0, .25); }
    /* A short step still has its buttons at the bottom of the window: the wizard card fills the page down to it. */
    :host(.wiz-fill) { flex: 1; margin-bottom: calc(-1 * var(--main-pad-b, 0px)); }
    :host(.wiz-fill) .wizard { flex: 1; margin-bottom: 0; display: flex; flex-direction: column; border-bottom-left-radius: 0; border-bottom-right-radius: 0; }
    :host(.wiz-fill) .wizard > * { min-width: 0; }
    :host(.wiz-fill) .wiz-body { flex: 1; align-content: start; }
    :host(.wiz-fill) .wiz-nav { margin-top: auto; border-radius: 0; }
    .wiz-nav button:disabled { opacity: .45; cursor: default; }
    .wiz-nav .btn { gap: 0; }
    .po { display: grid; grid-template-columns: minmax(0, 1fr); min-width: 0; gap: 10px; padding-bottom: 14px; border-bottom: 1px dashed var(--border); }
    .po:last-child { border-bottom: 0; padding-bottom: 0; }
    .po-head { display: grid; grid-template-columns: 36px 1fr; gap: 12px; align-items: start; margin-left: -48px; }
    .po-dot { justify-self: center; margin-top: 5px; width: 12px; height: 12px; border-radius: 50%; border: 2px solid var(--border-strong); background: var(--surface-2); }
    .po.done .po-dot { background: var(--good); border-color: var(--good); }
    .po.pending .po-dot { background: var(--warn); border-color: var(--warn); }
    .po.missing .po-dot { border-style: dashed; }
    .po-head h3 { margin: 0; }
    .po-detail { display: grid; gap: 14px; grid-template-columns: minmax(0, 1fr); min-width: 0; }
    .empty { margin: 0; padding: 12px 14px; border-radius: var(--radius-sm); background: var(--surface-2); color: var(--text-2); }
    dl.facts { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 220px), 1fr)); gap: 10px 20px; margin: 12px 0 0; }
    dl.facts > div { min-width: 0; }
    dl.facts > div.wide { grid-column: 1 / -1; }
    dl.facts dt { font-size: 11px; font-weight: 700; letter-spacing: .05em; text-transform: uppercase; color: var(--text-3); margin-bottom: 2px; }
    dl.facts dd { margin: 0; font-size: 13.5px; overflow-wrap: anywhere; }
    /* A value that needs a look (such as a surgery over its standard OR time): amber, with a dot. */
    dl.kv .warn-f { color: var(--warn); font-weight: 650; }
    .warn-dot { display: inline-block; width: 8px; height: 8px; border-radius: 50%; background: var(--warn); margin-right: 6px; vertical-align: 1px; }
    .sec-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; margin-bottom: 12px; }
    .sec-head h2 { margin: 0; }
    .graph .sec-head { margin-bottom: 4px; }
    /* Pinned just below the shell's top bar (--ctx-h, set by the shell) while the page scrolls. */
    .graph { position: sticky; top: var(--ctx-h, 63px); z-index: 5; background: var(--surface-solid); box-shadow: 0 8px 18px -10px rgba(15, 23, 42, .35); padding-top: 12px; padding-bottom: 8px; }
    .graph .sec-head h2 { font-size: 15px; }
    /* The procedure is what the journey is about: its name stands out, the HIS code stays small beside it. */
    .proc { display: inline-flex; align-items: baseline; gap: 6px; margin: 0 6px 4px 0; padding: 3px 10px; border-radius: 6px;
            background: var(--accent-soft); color: var(--accent-strong); }
    .proc-name { font-size: 1.05em; font-weight: 700; }
    .proc-code { font-size: .8em; opacity: .75; font-variant-numeric: tabular-nums; }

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
    .step.done .num { background: var(--good); color: var(--on-good); }
    .step.pending .num { background: var(--warn); color: var(--on-warn); }
    .flow-head { margin: 10px 0 0; font-size: 13px; text-transform: uppercase; letter-spacing: .04em; color: var(--text-3); }
    .body { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
    /* A warning chip (unfit, checklist No) is as wide as its text, not the column. */
    .body > .chip { align-self: flex-start; max-width: 100%; white-space: normal; }
    /* A step's status chip and its summary on one line, apart (Angular drops the space between them); the summary wraps under it. */
    .status-line { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 10px; min-width: 0; }
    .status-line > .chip { flex: none; }
    .status-line > .muted { min-width: 0; }
    .chev { color: var(--text-3); padding-top: 4px; }
    .detail { padding: 0 16px 16px 64px; display: grid; gap: 14px; border-top: 1px solid var(--border); }
    .block h3 { margin: 12px 0 8px; }
    /* A step's own timeline: beside the sections when the step is wide, above them when narrow. */
    .sdw { container-type: inline-size; min-width: 0; }
    .sd { display: grid; gap: 14px; grid-template-columns: minmax(0, 1fr); min-width: 0; }
    .sd-main { display: grid; gap: 14px; grid-template-columns: minmax(0, 1fr); align-content: start; min-width: 0; }
    @container (min-width: 820px) {
      .sd.has-tl { grid-template-columns: 330px minmax(0, 1fr); gap: 28px; align-items: start; }
      /* Beside the sections it stays in view while the page scrolls to the one picked, below the top bar and the pinned journey graph. */
      v-step-timeline { position: sticky; top: calc(var(--ctx-h, 63px) + 136px); max-height: calc(100vh - var(--ctx-h, 63px) - 220px); overflow-y: auto; scrollbar-width: thin; }
    }
    /* The section an event's detail is in: highlighted while its event is hovered, and briefly after a click scrolls to it. */
    .block { border-radius: 8px; transition: background .15s, box-shadow .15s; }
    .block.hl { background: var(--accent-softer); box-shadow: 0 0 0 8px var(--accent-softer); }
    .block.flash { animation: sec-flash 1.6s ease-out; }
    @keyframes sec-flash { 0%, 35% { background: var(--accent-soft); box-shadow: 0 0 0 8px var(--accent-soft); } 100% { background: transparent; box-shadow: 0 0 0 8px transparent; } }
    /* A wide table (the intra-op monitoring pivot, one column a time) scrolls sideways with its first column kept in view. */
    .sec-table th:first-child, .sec-table td:first-child { position: sticky; left: 0; white-space: nowrap; box-shadow: 1px 0 0 var(--border); }
    .sec-table th:first-child { z-index: 2; }
    /* A date and time stays on one line (it wraps badly at its hyphens); long text (test lists, findings) gets room to read. */
    .sec-table td.date { white-space: nowrap; }
    .answers { display: flex; flex-wrap: wrap; gap: 8px; }
    .answer { all: unset; box-sizing: border-box; cursor: pointer; padding: 6px 14px; border-radius: 999px; border: 1px solid var(--border);
              background: var(--surface-solid); font-size: 13px; font-weight: 600; }
    .answer:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .answer:disabled { cursor: default; opacity: .55; }
    .answer.yes { color: var(--good); border-color: color-mix(in srgb, var(--good) 35%, transparent); background: var(--good-soft); }
    .answer.no { color: var(--bad); border-color: color-mix(in srgb, var(--bad) 35%, transparent); background: var(--bad-soft); }
    .answer.none { color: var(--text-2); }
    .answer.yes.on { background: var(--good); border-color: var(--good); color: #fff; }
    .answer.no.on { background: var(--bad); border-color: var(--bad); color: #fff; }
    .answer.none.on { background: var(--text-2); border-color: var(--text-2); color: #fff; }
    .answer-list { list-style: none; margin: 10px 0 0; padding: 0; border: 1px solid var(--border); border-radius: var(--radius-sm); }
    .answer-list li { display: flex; flex-direction: column; gap: 2px; padding: 9px 12px 9px 14px; border-top: 1px solid var(--border); position: relative; }
    .answer-list li:first-child { border-top: 0; }
    .answer-list li::before { content: ''; position: absolute; left: 0; top: 8px; bottom: 8px; width: 3px; border-radius: 2px; background: var(--border-strong); }
    .answer-list.yes li::before { background: var(--good); }
    .answer-list.no li::before { background: var(--bad); }
    .answer-list .item { font-weight: 600; }
    .note { color: var(--text); font-size: 13px; }
    .note::before { content: 'Comment: '; color: var(--text-2); font-weight: 600; }
    .sec-table td.long { min-width: 200px; white-space: normal; } /* also a long first column (checklist item text) */
    .sec-table td:first-child { z-index: 1; background: var(--surface-solid); font-weight: 600; }
    @media (max-width: 640px) {
      .detail { padding-left: 16px; }
      .pt-bar { grid-template-columns: 1fr; }
      .wiz-body { padding-left: 0; }
      .po-head { margin-left: 0; }
      .wiz-nav .nav-name, .wiz-nav .hint { display: none; }
      .step-head { grid-template-columns: 28px 1fr auto; gap: 8px; }
      .cmp { font-size: 13px; }
    }
  `,
})
export class JourneyPage {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  viewing = inject(Viewing);

  reservationId = signal<number | null>(null);
  /** A surgery request with no OR reservation (?request=, from Missed opportunities): its journey up to the booking. */
  requestNo = signal<number | null>(null);
  /** What the URL asks for: the reservation, else the request (the API's parameters), with a key that says which. */
  target = computed(() => {
    const r = this.reservationId(), q = this.requestNo();
    return r ? { key: `r${r}`, params: { reservationId: r } } : q ? { key: `q${q}`, params: { admissionRequestNo: q } } : null;
  });
  busy = signal(false);
  error = signal<string | null>(null);
  data = signal<Journey | null>(null);
  openId = signal<string | null>(null);

  /** List: every step on one page. Wizard: one step at a time. The choice is kept for the next visit. */
  view = signal<'list' | 'wizard'>(localStorage.getItem(VIEW_KEY) === 'wizard' ? 'wizard' : 'list');
  /** Wizard: the full patient details under the one-line bar. */
  showFacts = signal(false);
  wizIndex = signal(0);

  /** The steps after surgery (recovery, post-op vitals and labs). */
  postOpSteps = computed(() => (this.data()?.steps ?? []).filter(s => s.afterSurgery));
  /** How many events the Post-Op stage's one timeline has. */
  postOpEventCount = computed(() => this.postOpSteps().reduce((n, s) => n + (s.events?.length ?? 0), 0));
  /** The first step after the OR flow, where the list puts its "After surgery" heading. */
  firstAfterId = computed(() => this.postOpSteps()[0]?.id ?? null);

  /** The OR flow steps, then one "Post-Op" step for everything after surgery; the same dots in the list graph and the wizard. */
  wizardStages = computed<(StripStage & { title: string; step: JourneyStep | null })[]>(() => {
    const j = this.data();
    if (!j) return [];
    const flow = j.steps.filter(s => !s.afterSurgery).map(s => ({ id: s.id, label: s.title, title: s.title, status: s.status,
      when: s.when, who: s.who, detail: s.what ?? s.missingMessage, warning: s.warning ?? null, step: s as JourneyStep | null }));
    const post = this.postOpSteps();
    const status: StageStatus = post.every(s => s.status === 'missing') ? 'missing' : post.some(s => s.status === 'pending') ? 'pending' : 'done';
    const latest = post.filter(s => s.when).sort((a, b) => (a.when! < b.when! ? 1 : -1))[0];
    const recorded = post.filter(s => s.status !== 'missing').map(s => s.title);
    return [...flow, { id: 'postop', label: 'Post-Op', title: 'Post-Op', status, when: latest?.when ?? null, who: latest?.who ?? null,
      detail: recorded.length ? recorded.join(', ') : 'Nothing recorded in HIS after surgery yet', step: null }];
  });
  wizStep = computed(() => this.wizardStages()[this.wizIndex()] ?? null);

  /** The graph's dots: the same as the wizard's (Post-Op leads to the steps after surgery in the list). */
  flowStages = computed<StripStage[]>(() => this.wizardStages());

  /** The viewed doctor's id: a new object for the same doctor does not reload the journey. */
  private viewedDoctorId = computed(() => this.viewing.doctor()?.doctorId ?? null);
  /** The latest load: an earlier one that answers late is dropped (it would send the wizard back to step 1). */
  private loadSeq = 0;

  constructor() {
    // The URL sets the reservation; the effect below loads it, once per doctor and reservation.
    this.route.queryParamMap.subscribe(p => {
      const id = Number(p.get('reservation')), req = Number(p.get('request'));
      this.reservationId.set(Number.isFinite(id) && id > 0 ? id : null);
      this.requestNo.set(Number.isFinite(req) && req > 0 ? req : null);
    });
    effect(() => {
      const doctorId = this.viewedDoctorId();
      const id = this.target()?.key;
      untracked(() => {
        this.data.set(null);
        this.openId.set(null);
        if (doctorId && id) void this.load();
      });
    });
  }

  async load(): Promise<void> {
    const doctor = this.viewing.doctor();
    const t = this.target();
    if (!doctor || !t) return;
    const seq = ++this.loadSeq;
    this.busy.set(true); this.error.set(null);
    try {
      const j = await firstValueFrom(this.api.get<Journey>('journey', { doctorId: doctor.doctorId, ...t.params }));
      if (seq === this.loadSeq && this.viewing.doctor()?.doctorId === doctor.doctorId && this.target()?.key === t.key) {
        this.data.set(j);
        // Open the step the patient is waiting on, else the last one done.
        const flow = j.steps.filter(s => !s.afterSurgery);
        const lastDone = [...flow].reverse().find(s => s.status === 'done');
        const first = flow.find(s => s.status === 'pending' && s.sections.length) ?? lastDone;
        this.openId.set(first?.id ?? null);
        this.wizIndex.set(0); // the wizard always starts on step 1
      }
    } catch (e) { if (seq === this.loadSeq) this.error.set(toApiError(e).message); }
    finally { if (seq === this.loadSeq) this.busy.set(false); }
  }

  /** A dot of the graph: open that step and bring it into view. */
  goTo(id: string): void {
    if (id !== 'postop') this.openId.set(id);
    // Bring the step to just below the pinned top bar and graph, not under them.
    setTimeout(() => {
      const el = document.getElementById('step-' + id);
      if (!el) return;
      // Where the graph sits once pinned: below the top bar (--ctx-h), its own height tall.
      const bar = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--ctx-h')) || 63;
      const top = bar + (this.graph()?.nativeElement.offsetHeight ?? 0);
      window.scrollTo({ top: window.scrollY + el.getBoundingClientRect().top - top - 12, behavior: 'smooth' });
    });
  }
  private graph = viewChild<ElementRef<HTMLElement>>('graph');

  setView(v: 'list' | 'wizard'): void {
    if (v === this.view()) return;
    // The wizard always starts on step 1; back in the list, the wizard's step is the open one.
    if (v === 'wizard') {
      this.wizIndex.set(0);
    } else {
      const id = this.wizStep()?.id;
      if (id && id !== 'postop') this.openId.set(id);
    }
    this.view.set(v);
    localStorage.setItem(VIEW_KEY, v);
  }

  wizGo(id: string): void {
    const i = this.wizardStages().findIndex(s => s.id === id);
    if (i >= 0) this.wizIndex.set(i);
  }

  /** ": OT booking request", the step a nav button leads to. */
  navName(by: number): string {
    const s = this.wizardStages()[this.wizIndex() + by];
    return s ? `: ${s.title}` : '';
  }

  wizMove(by: number): void {
    this.wizIndex.set(Math.min(Math.max(0, this.wizIndex() + by), this.wizardStages().length - 1));
  }

  /** Wizard: the arrow keys move between steps (not while typing or with a modifier). */
  @HostListener('document:keydown', ['$event'])
  onKey(e: KeyboardEvent): void {
    if (this.view() !== 'wizard' || !this.data() || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey) return;
    const t = e.target as HTMLElement | null;
    if (t && (t.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(t.tagName))) return;
    if (e.key === 'ArrowRight') { this.wizMove(1); e.preventDefault(); }
    else if (e.key === 'ArrowLeft') { this.wizMove(-1); e.preventDefault(); }
  }

  toggle(id: string): void {
    this.openId.set(this.openId() === id ? null : id);
  }

  /**
   * A row's columns in the order the API sent them. A browser lists all-digit keys ("1555") before the others whatever their order,
   * so those go after the named columns: a pivot's name column (Criterion, Type) stays first. The API avoids such keys anyway.
   */
  keys = (row: Record<string, string | null>) => {
    const all = Object.keys(row);
    const digits = all.filter(k => /^\d+$/.test(k));
    return digits.length ? [...all.filter(k => !/^\d+$/.test(k)), ...digits] : all;
  };

  /** A table cell holding a date (yyyy-MM-dd, with or without a time), kept on one line. */
  /** The pre-op checklist answer whose items are listed (Yes, No, or '' for not answered); null lists none. */
  checkAnswer = signal<string | null>(null);

  /** Checklist items by answer: Yes and No always, Not answered only when some are. */
  answerCounts(rows: Record<string, string | null>[]) {
    const of = (a: string) => rows.filter(r => (r['Answer'] ?? '') === a);
    const make = (answer: string, label: string, cls: string) =>
      ({ answer, label, cls, count: of(answer).length });
    const list = [make('Yes', 'Yes', 'yes'), make('No', 'No', 'no')];
    return of('').length ? [...list, make('', 'Not answered', 'none')] : list;
  }

  answerRows = (rows: Record<string, string | null>[], answer: string) => rows.filter(r => (r['Answer'] ?? '') === answer);

  isDate = (v: string | null | undefined) => !!v && /^\d{4}-\d{2}-\d{2}( \d{2}:\d{2})?$/.test(v);
  date = (v: string | null) => fmtDate(v, true);
  dateTime = fmtDateTime;
  /** "030202 - Arthroscopic meniscectomy; ..." (code - name, as HIS lists them) into code and name. */
  procs = (s: string | null) => (s ?? '').split(';').map(p => p.trim()).filter(p => !!p).map(p => {
    const i = p.indexOf(' - ');
    return i > 0 ? { code: p.slice(0, i).trim(), name: p.slice(i + 3).trim() } : { code: '', name: p };
  });
  /** The section highlighted while its event in the step's timeline is hovered or focused; the one flashed after a click. */
  hoverSec = signal<string | null>(null);
  flashSec = signal<string | null>(null);
  private flashTimer: ReturnType<typeof setTimeout> | undefined;

  /** The element id of a step's section ("sec-or-times"). */
  secId(s: JourneyStep, title: string | null): string | null {
    return title ? 'sec-' + (s.id + '-' + title).toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '') : null;
  }
  /** Highlights the section of the timeline event hovered or focused; none when it leaves. */
  hoverTarget(t: TimelineTarget | null): void {
    this.hoverSec.set(t ? this.secId(t.step, t.section) : null);
  }
  /** Scrolls to an event's section, below the top bar and the pinned journey graph, and flashes it. */
  goSection(s: JourneyStep, title: string | null): void {
    const id = this.secId(s, title);
    const el = id ? document.getElementById(id) : null;
    if (!el) return;
    const bar = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--ctx-h')) || 63;
    const pinned = (document.querySelector('.wiz-strip, .graph') as HTMLElement | null)?.offsetHeight ?? 0;
    window.scrollTo({ top: window.scrollY + el.getBoundingClientRect().top - bar - pinned - 16, behavior: 'smooth' });
    this.flashSec.set(null);
    clearTimeout(this.flashTimer);
    // A new animation each click, even on the same section.
    requestAnimationFrame(() => {
      this.flashSec.set(id);
      this.flashTimer = setTimeout(() => this.flashSec.set(null), 1700);
    });
  }

  wardBed = (ward: string | null, bed: string | null) => [ward, bed].filter(v => !!v).join(', ') || 'Not recorded';
}
