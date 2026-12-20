import { Component, computed, DestroyRef, effect, ElementRef, inject, signal, untracked, viewChild } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { PageCache } from '../core/page-cache';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtDateTime, fmtMinutes, iso } from '../shared/format';
import { Icon } from '../shared/icon';

export interface OrTheatre { theatreId: number; name: string; bookings: number; }
export type BookingStatus = 'booked' | 'confirmed' | 'in-progress' | 'done' | 'cancelled';
export interface OrBooking {
  reservationId: number; theatreId: number; date: string; start: string | null; end: string | null;
  startMinute: number | null; endMinute: number | null; actualStart: string | null; actualEnd: string | null;
  status: BookingStatus; emergency: boolean; patientId: number; mrn: string; patientName: string | null; ageYears: number | null;
  sex: string | null; admissionNo: number; surgeonId: number | null; surgeon: string | null; anaesthetist: string | null;
  anaesthesia: string | null; asa: string | null; procedures: string | null; remarks: string | null;
  bookedOn: string | null; confirmedOn: string | null;
  /** The procedures' standard OR time, the booked slot, and how far the slot passes the standard (beyond the tolerance). */
  standardMinutes: number | null; bookedMinutes: number | null; overStandardMinutes: number | null;
}
export interface OrBookData { from: string; to: string; doctor: { doctorId: number; name: string } | null; theatres: OrTheatre[]; bookings: OrBooking[]; }

type Mode = 'day' | 'week';
/** What the page showed, to come back to it. */
interface OrBookViewState { mode: Mode; anchor: string; picked: number[] | null; hideCancelled: boolean; }

/** A booking laid out in a time-grid column: lane and lane count side by side where bookings overlap. */
interface Placed { b: OrBooking; top: number; height: number; lane: number; lanes: number; }
interface Column { key: string; label: string; sub?: string; today?: boolean; placed: Placed[]; untimed: OrBooking[]; }

const STATUS_LABEL: Record<BookingStatus, string> = {
  booked: 'Booked', confirmed: 'Confirmed', 'in-progress': 'In surgery', done: 'Done', cancelled: 'Cancelled',
};
const PX_PER_HOUR = 56;
const DAY_NAMES = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

function parseDay(s: string): Date { const [y, m, d] = s.split('-').map(Number); return new Date(y, m - 1, d); }
function addDays(d: Date, n: number): Date { return new Date(d.getFullYear(), d.getMonth(), d.getDate() + n); }
function sundayOf(d: Date): Date { return addDays(d, -d.getDay()); }

/**
 * OR Book: every operating room of the hospital and its reservations, as a calendar. Read-only: nothing is booked or changed here.
 * Day: one column per room. Week, one room: one column per day. Week, all rooms: a room-by-day board.
 * A booking opens its details; from there, its journey (viewed as its surgeon).
 */
@Component({
  selector: 'v-or-book',
  imports: [Icon, RouterLink],
  host: { '(document:keydown.escape)': 'selected.set(null); roomMenu.set(false)', '(document:click)': 'closeRoomMenu($event)' },
  template: `
    <div class="head">
      <div>
        <h1>OR Book</h1>
        @if (mine()) {
          @if (viewing.doctor(); as v) { <p class="muted">Bookings of <strong>{{ v.name }}</strong> from HIS, in the rooms they are booked in. View only: bookings are made and changed in HIS.</p> }
        } @else {
          <p class="muted">Every operating room's bookings from HIS. View only: bookings are made and changed in HIS.</p>
        }
      </div>
    </div>

    @if (mine() && !viewing.doctor()) {
      <div class="card"><p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p></div>
    } @else {
    <div class="card toolbar">
      <div class="tabs" role="tablist" aria-label="Calendar view">
        <button type="button" role="tab" [class.active]="mode() === 'day'" [attr.aria-selected]="mode() === 'day'" (click)="mode.set('day')">Day</button>
        <button type="button" role="tab" [class.active]="mode() === 'week'" [attr.aria-selected]="mode() === 'week'" (click)="mode.set('week')">Week</button>
      </div>
      <div class="nav" role="group" aria-label="Move the calendar">
        <button class="btn" type="button" (click)="step(-1)" [attr.aria-label]="mode() === 'day' ? 'Previous day' : 'Previous week'">‹</button>
        <button class="btn" type="button" (click)="goToday()">Today</button>
        <button class="btn" type="button" (click)="step(1)" [attr.aria-label]="mode() === 'day' ? 'Next day' : 'Next week'">›</button>
      </div>
      <label class="date"><v-icon name="calendar" [size]="16" /><span class="sr-only">Go to date</span>
        <input type="date" [value]="anchor()" (change)="goTo($any($event.target).value)" /></label>
      <strong class="range">{{ rangeLabel() }}</strong>
      <span class="spacer"></span>
      <!-- Rooms: all, one or several. None ticked is all. -->
      <div class="room" #roomPicker>
        <span aria-hidden="true">Rooms</span>
        <button type="button" class="btn room-btn" [attr.aria-label]="'Rooms: ' + roomLabel()" aria-haspopup="true" [attr.aria-expanded]="roomMenu()"
                (click)="roomMenu.set(!roomMenu())">
          <span>{{ roomLabel() }}</span><v-icon name="chevron" [size]="14" />
        </button>
        @if (roomMenu()) {
          <div class="room-menu" role="group" aria-label="Rooms to show">
            <label class="opt all"><input type="checkbox" [checked]="allRooms()" [indeterminate]="someRooms()" (change)="pickAll($any($event.target))" /> All ORs</label>
            @for (t of pickable(); track t.theatreId) {
              <label class="opt"><input type="checkbox" [checked]="isPicked(t.theatreId)" (change)="toggleRoom(t.theatreId, $any($event.target))" /> {{ t.name }}</label>
            } @empty { <p class="faint opt-none">No rooms {{ mine() ? 'with bookings ' : '' }}in this {{ mode() }}.</p> }
          </div>
        }
      </div>
      <label class="check"><input type="checkbox" [checked]="hideCancelled()" (change)="hideCancelled.set($any($event.target).checked)" /> Hide cancelled</label>
    </div>

    @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }

    @if (busy()) {
      <!-- Loading a period not kept yet: a loader in the calendar's place, not the last period's calendar -->
      <div class="card loader" role="status" aria-live="polite">
        <span class="v-spin" aria-hidden="true"></span>
        <span class="muted">Loading the OR book from HIS…</span>
      </div>
    } @else if (data(); as d) {
      <div class="summary">
        <span><strong>{{ shown().length - cancelledCount() }}</strong> {{ shown().length - cancelledCount() === 1 ? 'booking' : 'bookings' }}</span>
        @if (cancelledCount()) { <span class="faint">· {{ cancelledCount() }} cancelled</span> }
        <span class="spacer"></span>
        <ul class="legend" aria-label="Legend">
          @for (s of statuses; track s) { <li><span class="sw" [class]="'s-' + s"></span>{{ label(s) }}</li> }
          <li><span class="sw emerg"></span>Emergency</li>
          <li><span class="ovr in-legend"><v-icon name="clock" [size]="11" [stroke]="2.4" /></span>Booked over standard time</li>
        </ul>
      </div>

      @if (d.theatres.length === 0) {
        <p class="card muted">HIS has no operating rooms set up (INP_OTMain).</p>
      } @else if (mine() && shown().length === 0) {
        <!-- A doctor's book with nothing in view: one line, not a grid of empty rooms -->
        <p class="card muted nothing">No bookings of {{ viewing.doctor()?.name ?? 'this doctor' }} {{ mode() === 'day' ? 'this day' : 'this week' }}{{ inRooms() }}.</p>
      } @else if (rooms().length === 0) {
        <p class="card muted nothing">No rooms picked. Tick rooms under Rooms, or All ORs.</p>
      } @else if (board(); as rows) {
        <!-- Week, all rooms: rooms down, days across -->
        <div class="card board-wrap">
          <table class="board">
            <thead><tr>
              <th class="room-h" scope="col">OR</th>
              @for (day of days(); track day.key) { <th scope="col" [class.today]="day.today">{{ day.label }}<span>{{ day.sub }}</span></th> }
            </tr></thead>
            <tbody>
              @for (r of rows; track r.theatre.theatreId) {
                <tr>
                  <th scope="row" class="room-h"><button type="button" class="link" (click)="openRoom(r.theatre.theatreId)">{{ r.theatre.name }}</button></th>
                  @for (cell of r.cells; track $index) {
                    <td [class.today]="days()[$index].today">
                      @for (b of cell; track b.reservationId) {
                        <button type="button" class="chipb" [class]="'chipb s-' + b.status" [class.emerg]="b.emergency" (click)="selected.set(b)"
                          [attr.aria-label]="aria(b)">
                          <span class="t">{{ b.start ?? 'No time' }}{{ b.end ? '–' + b.end : '' }}</span>
                          <!-- Week: the slot, then the hospital's book the surgeon, a doctor's book the patient; then the procedure -->
                          <span class="p">{{ mine() ? (b.patientName ?? 'MRN ' + b.mrn) : (b.surgeon ?? 'No surgeon') }}</span>
                          <span class="x">{{ firstProcedure(b) }}</span>
                          @if (b.overStandardMinutes) { <span class="ovr" [attr.title]="overText(b)"><v-icon name="clock" [size]="11" [stroke]="2.4" /></span> }
                        </button>
                      } @empty { <span class="none">—</span> }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
      } @else {
        <!-- Time grid: rooms across (day), or days across (week, one room) -->
        <div class="card grid-wrap">
          <div class="cal" [style.grid-template-columns]="gridColumns()">
            <div class="corner"></div>
            @for (c of columns(); track c.key) {
              <div class="col-h" [class.today]="c.today"><strong>{{ c.label }}</strong>@if (c.sub) { <span>{{ c.sub }}</span> }</div>
            }
            @if (hasUntimed()) {
              <div class="axis untimed-l">No time</div>
              @for (c of columns(); track c.key) {
                <div class="untimed">
                  @for (b of c.untimed; track b.reservationId) {
                    <button type="button" class="chipb" [class]="'chipb s-' + b.status" [class.emerg]="b.emergency" (click)="selected.set(b)" [attr.aria-label]="aria(b)">
                      <span class="p">{{ b.patientName ?? 'MRN ' + b.mrn }}</span><span class="x">{{ firstProcedure(b) }}</span>
                    </button>
                  }
                </div>
              }
            }
            <div class="axis" [style.height.px]="gridHeight()">
              @for (h of hours(); track h) { <span [style.top.px]="(h - hourFrom()) * pxPerHour">{{ pad(h) }}:00</span> }
            </div>
            @for (c of columns(); track c.key) {
              <div class="lane" [class.today]="c.today" [style.height.px]="gridHeight()" [style.--hour.px]="pxPerHour">
                @if (c.today && nowTop() !== null) { <div class="now" [style.top.px]="nowTop()" aria-hidden="true"></div> }
                @for (p of c.placed; track p.b.reservationId) {
                  <button type="button" class="blk" [class]="'blk s-' + p.b.status" [class.emerg]="p.b.emergency" [class.short]="mode() !== 'day' && p.height < 44"
                    [style.top.px]="p.top" [style.height.px]="p.height"
                    [style.left]="'calc(' + (100 / p.lanes) * p.lane + '% + 2px)'" [style.width]="'calc(' + 100 / p.lanes + '% - 4px)'"
                    (click)="selected.set(p.b)" [attr.aria-label]="aria(p.b)">
                    @if (mode() === 'day') {
                      <!-- Day view: the hospital's book, the surgeon only; a doctor's book, the procedure only (the doctor is known).
                           The rest is in the details. -->
                      @if (mine()) { <span class="doc" [attr.title]="firstProcedure(p.b)">{{ firstProcedure(p.b) }}</span> }
                      @else { <span class="doc" [attr.title]="p.b.surgeon">{{ p.b.surgeon ?? 'No surgeon' }}</span> }
                    } @else {
                      <span class="t">{{ p.b.start }}–{{ p.b.end ?? '?' }}@if (p.b.emergency) { <em>Emergency</em> }</span>
                      <span class="p">{{ mine() ? (p.b.patientName ?? 'MRN ' + p.b.mrn) : (p.b.surgeon ?? 'No surgeon') }}</span>
                      <span class="x">{{ firstProcedure(p.b) }}</span>
                    }
                    @if (p.b.overStandardMinutes) { <span class="ovr" [attr.title]="overText(p.b)"><v-icon name="clock" [size]="11" [stroke]="2.4" /></span> }
                  </button>
                }
              </div>
            }
          </div>
          @if (shown().length === 0) { <p class="muted empty">No bookings{{ mine() ? ' of ' + (viewing.doctor()?.name ?? 'this doctor') : '' }} in this {{ mode() }}{{ inRooms() }}.</p> }
        </div>
      }
    }
    }

    @if (selected(); as b) {
      <div class="scrim" (click)="selected.set(null)" aria-hidden="true"></div>
      <aside class="drawer" role="dialog" aria-modal="true" aria-labelledby="bk-title">
        <header>
          <div>
            <span class="chip" [class]="'chip ' + chipClass(b.status)">{{ label(b.status) }}</span>
            @if (b.emergency) { <span class="chip bad">Emergency</span> }
            <h2 id="bk-title">{{ b.patientName ?? 'Patient ' + b.mrn }}</h2>
            <p class="muted">MRN {{ b.mrn }}{{ b.ageYears !== null ? ' · ' + b.ageYears + ' y' : '' }}{{ b.sex ? ' · ' + b.sex : '' }}</p>
          </div>
          <button class="btn ghost" type="button" (click)="selected.set(null)" aria-label="Close"><v-icon name="close" /></button>
        </header>
        <dl>
          <dt>Room</dt><dd>{{ roomName(b.theatreId) }}</dd>
          <dt>Date</dt><dd>{{ fmtDate(b.date, true) }}</dd>
          <dt>Planned</dt><dd>{{ b.start ?? 'No time set' }}{{ b.end ? ' – ' + b.end : '' }}{{ duration(b) }}</dd>
          @if (b.standardMinutes) {
            <dt>Standard time</dt>
            <dd [class.over-t]="b.overStandardMinutes">{{ b.standardMinutes }} min
              @if (b.overStandardMinutes) { · <strong>booked {{ b.overStandardMinutes }} min over</strong> }</dd>
          }
          @if (b.actualStart || b.actualEnd) { <dt>Actual surgery</dt><dd>{{ b.actualStart ?? '?' }} – {{ b.actualEnd ?? 'ongoing' }}</dd> }
          <dt>Procedures</dt><dd class="pre">{{ b.procedures ?? '—' }}</dd>
          <dt>Surgeon</dt><dd>{{ b.surgeon ?? '—' }}</dd>
          <dt>Anaesthetist</dt><dd>{{ b.anaesthetist ?? '—' }}</dd>
          @if (b.anaesthesia || b.asa) { <dt>Anaesthesia</dt><dd>{{ anaesthesiaText(b) }}</dd> }
          <dt>Reservation</dt><dd>{{ b.reservationId }}{{ b.admissionNo ? ' · admission ' + b.admissionNo : ' · not admitted' }}</dd>
          <dt>Booked</dt><dd>{{ b.bookedOn ? fmtDateTime(b.bookedOn) : '—' }}</dd>
          <dt>Confirmed</dt><dd>{{ b.confirmedOn ? fmtDateTime(b.confirmedOn) : 'Not yet' }}</dd>
          @if (b.remarks) { <dt>Remarks</dt><dd class="pre">{{ b.remarks }}</dd> }
        </dl>
        @if (mine() || b.surgeonId) {
          <button class="btn primary" type="button" (click)="openJourney(b)">Open journey <v-icon name="arrow-right" [size]="16" /></button>
          @if (!mine()) { <p class="faint small">Opens as {{ b.surgeon ?? 'the surgeon' }}, the primary surgeon.</p> }
        }
      </aside>
    }
  `,
  styles: `
    .head { margin-bottom: 16px; }
    h1 { margin: 0 0 4px; }
    .toolbar { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; margin-bottom: 12px; padding: 10px 12px; }
    .toolbar .tabs { margin: 0; }
    .nav { display: inline-flex; gap: 4px; }
    .nav .btn { min-width: 36px; justify-content: center; }
    .date { display: inline-flex; align-items: center; gap: 6px; color: var(--text-3); }
    .date input { min-height: 32px; padding: 2px 6px; font-size: 13px; }
    .range { font-size: 15px; }
    .room { position: relative; display: inline-flex; align-items: center; gap: 8px; font-size: 13px; color: var(--text-2); font-weight: 550; }
    .room-btn { min-height: 32px; min-width: 150px; justify-content: space-between; gap: 8px; }
    .room-menu { position: absolute; top: calc(100% + 4px); right: 0; z-index: 20; min-width: 200px; padding: 6px; background: var(--surface-solid);
      border: 1px solid var(--border-strong); border-radius: var(--radius-sm); box-shadow: var(--shadow-lg); }
    .room-menu .opt { display: flex; align-items: center; gap: 8px; padding: 6px 8px; border-radius: 6px; cursor: pointer; color: var(--text); font-weight: 500; flex: 1; }
    .room-menu .opt-none { margin: 0; padding: 6px 8px; font-size: 13px; }
    .room-menu .opt:hover { background: var(--surface-hover); }
    .room-menu .opt.all { border-bottom: 1px solid var(--border); border-radius: 6px 6px 0 0; margin-bottom: 4px; font-weight: 650; }
    .check { display: inline-flex; align-items: center; gap: 6px; font-size: 13px; color: var(--text-2); cursor: pointer; }
    .spacer { flex: 1; }

    .summary { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; margin: 0 2px 10px; font-size: 13.5px; }
    .legend { display: flex; flex-wrap: wrap; gap: 12px; list-style: none; margin: 0; padding: 0; font-size: 12.5px; color: var(--text-2); }
    .legend li { display: inline-flex; align-items: center; gap: 6px; }
    .sw { width: 12px; height: 12px; border-radius: 3px; border: 1px solid; border-left-width: 3px; }
    .sw.emerg { background: var(--bad); border-color: var(--bad); border-radius: 50%; width: 8px; height: 8px; }

    /* Status colours: shared by blocks, chips and the legend. */
    .s-booked { --c: var(--info); --bgc: var(--info-soft); }
    .s-confirmed { --c: var(--accent); --bgc: var(--accent-soft); }
    .s-in-progress { --c: var(--warn); --bgc: var(--warn-soft); }
    .s-done { --c: var(--good); --bgc: var(--good-soft); }
    .s-cancelled { --c: var(--text-3); --bgc: var(--surface-2); }
    .sw, .blk, .chipb { border-color: color-mix(in srgb, var(--c) 35%, transparent); border-left-color: var(--c); background: var(--bgc); }
    .s-booked.blk, .s-booked.chipb, .sw.s-booked { border-style: dashed; border-left-style: solid; }
    .s-cancelled .p, .s-cancelled .x, .s-cancelled .t { text-decoration: line-through; opacity: .75; }

    /* Time grid */
    .grid-wrap { padding: 0; overflow: auto; max-height: calc(100vh - 250px); position: relative; }
    .cal { display: grid; min-width: min-content; }
    .corner, .col-h { position: sticky; top: 0; z-index: 3; background: var(--surface-solid); border-bottom: 1px solid var(--border); }
    .corner { left: 0; z-index: 4; }
    .col-h { padding: 10px 8px; text-align: center; border-left: 1px solid var(--border); font-size: 13px; display: flex; flex-direction: column; gap: 2px; }
    .col-h span { color: var(--text-3); font-size: 12px; }
    .col-h.today strong { color: var(--accent-strong); }
    .axis { position: sticky; left: 0; z-index: 2; background: var(--surface-solid); font-size: 11px; color: var(--text-3); }
    .axis span { position: absolute; right: 6px; transform: translateY(-50%); font-variant-numeric: tabular-nums; }
    .axis span:first-child { transform: none; }
    .untimed-l { position: sticky; left: 0; padding: 6px; text-align: right; font-size: 11px; border-bottom: 1px solid var(--border); }
    .untimed { border-left: 1px solid var(--border); border-bottom: 1px solid var(--border); padding: 4px; display: flex; flex-direction: column; gap: 4px; }
    .lane { position: relative; border-left: 1px solid var(--border);
      background-image: repeating-linear-gradient(to bottom, var(--border) 0 1px, transparent 1px var(--hour)); }
    .lane.today { background-color: var(--accent-softer); }
    .now { position: absolute; left: 0; right: 0; height: 2px; background: var(--bad); z-index: 2; }
    .blk { position: absolute; z-index: 1; display: flex; flex-direction: column; gap: 1px; padding: 4px 6px; overflow: hidden; text-align: left;
      border: 1px solid; border-left-width: 3px; border-radius: 6px; font: inherit; font-size: 12px; line-height: 1.3; color: var(--text); cursor: pointer; }
    .blk:hover, .blk:focus-visible { z-index: 3; box-shadow: var(--shadow); outline: none; }
    .blk:focus-visible { box-shadow: var(--ring); }
    .blk .t { font-weight: 650; color: var(--c); font-variant-numeric: tabular-nums; display: flex; gap: 6px; align-items: center; }
    .blk .t em { font-style: normal; font-size: 10.5px; color: var(--bad); text-transform: uppercase; letter-spacing: .04em; }
    .blk .p { font-weight: 600; }
    .blk .x, .blk .d { color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .blk.short { flex-direction: row; flex-wrap: wrap; column-gap: 6px; padding-top: 2px; padding-bottom: 2px; }
    .blk.short .x, .blk.short .d { display: none; }
    /* Day view: the surgeon on top of each booking. */
    .blk .doc { font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .emerg { box-shadow: inset 0 0 0 1px var(--bad); }
    /* Booked longer than the procedures' standard OR time: an amber clock in the corner. */
    .ovr { position: absolute; top: 3px; right: 3px; display: inline-flex; align-items: center; justify-content: center; width: 17px; height: 17px;
      border-radius: 50%; background: var(--warn); color: var(--on-warn); }
    .ovr.in-legend { position: static; width: 15px; height: 15px; }
    .blk:has(.ovr) .doc, .blk:has(.ovr) .t, .chipb:has(.ovr) .t { padding-right: 18px; }
    .chipb { position: relative; }
    .drawer .over-t { color: var(--warn); }
    .nothing { padding: 16px; margin: 0; }
    .loader { min-height: 320px; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 14px; }
    .loader .v-spin { width: 32px; height: 32px; border-width: 3px; }
    @media (prefers-reduced-motion: reduce) { .loader .v-spin { animation-duration: 2.4s; } }
    .empty { padding: 12px 16px; margin: 0; border-top: 1px solid var(--border); }

    /* Week board: rooms by days */
    .board-wrap { padding: 0; overflow: auto; }
    .board { border-collapse: separate; border-spacing: 0; width: 100%; table-layout: fixed; min-width: 900px; font-size: 13px; }
    .board th, .board td { border-bottom: 1px solid var(--border); border-left: 1px solid var(--border); vertical-align: top; padding: 6px; }
    .board thead th { position: sticky; top: 0; background: var(--surface-solid); z-index: 1; font-weight: 650; text-align: left; }
    .board thead th span { display: block; font-weight: 400; color: var(--text-3); font-size: 12px; }
    .board th.today { color: var(--accent-strong); }
    .board td.today { background: var(--accent-softer); }
    .board .room-h { width: 110px; border-left: 0; text-align: left; }
    .board td { height: 64px; }
    .link { background: none; border: 0; padding: 0; font: inherit; font-weight: 650; color: var(--accent-strong); cursor: pointer; }
    .link:hover { text-decoration: underline; }
    .none { color: var(--text-3); }
    .chipb { display: flex; flex-direction: column; width: 100%; margin-bottom: 4px; padding: 4px 6px; border: 1px solid; border-left-width: 3px;
      border-radius: 6px; font: inherit; font-size: 12px; line-height: 1.3; text-align: left; color: var(--text); cursor: pointer; }
    .chipb:hover { box-shadow: var(--shadow-sm); }
    .chipb:focus-visible { outline: none; box-shadow: var(--ring); }
    .chipb .t { font-weight: 650; color: var(--c); font-variant-numeric: tabular-nums; }
    .chipb .p { font-weight: 600; }
    .chipb .x { color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }

    /* Detail drawer */
    .scrim { position: fixed; inset: 0; background: var(--scrim); z-index: 40; }
    .drawer { position: fixed; top: 0; right: 0; bottom: 0; width: min(440px, 100vw); z-index: 41; background: var(--surface-solid);
      box-shadow: var(--shadow-lg); padding: 20px; overflow-y: auto; display: flex; flex-direction: column; gap: 14px; }
    .drawer header { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; }
    .drawer h2 { margin: 8px 0 2px; font-size: 19px; }
    .drawer .chip { margin-right: 6px; }
    .drawer dl { display: grid; grid-template-columns: 120px 1fr; gap: 8px 12px; margin: 0; font-size: 14px; }
    .drawer dt { color: var(--text-3); }
    .drawer dd { margin: 0; }
    .drawer .pre { white-space: pre-line; }
    .drawer .btn.primary { align-self: flex-start; display: inline-flex; align-items: center; gap: 6px; }
    .small { font-size: 12.5px; margin-top: -6px; }
    @media (max-width: 700px) { .range { width: 100%; order: 10; } }
  `,
})
export class OrBookPage {
  private api = inject(Api);
  private router = inject(Router);
  private cache = inject(PageCache);
  viewing = inject(Viewing);
  /** The doctor's OR Book (a Doctor page, route data scope 'doctor'): the viewed doctor's bookings only. Else every booking. */
  readonly mine = signal(inject(ActivatedRoute).snapshot.data['scope'] === 'doctor').asReadonly();
  private doctorId = computed(() => (this.mine() ? this.viewing.doctor()?.doctorId ?? null : null));
  /** Each OR Book keeps its own view. */
  private viewKey = this.mine() ? 'doctor-or-book' : 'or-book';
  private static readonly FRESH_MS = 60_000;

  readonly statuses: BookingStatus[] = ['booked', 'confirmed', 'in-progress', 'done', 'cancelled'];
  readonly pxPerHour = PX_PER_HOUR;
  readonly fmtDate = fmtDate;
  readonly fmtDateTime = fmtDateTime;

  mode = signal<Mode>('day');
  anchor = signal(iso(new Date()));
  /** The rooms ticked, by id; null is All ORs (every room in the menu ticked). An empty list is none ticked. */
  picked = signal<number[] | null>(null);
  roomMenu = signal(false);
  private roomPicker = viewChild<ElementRef<HTMLElement>>('roomPicker');
  roomLabel = computed(() => {
    if (this.allRooms()) return 'All ORs';
    const r = this.rooms();
    return r.length === 0 ? 'No ORs' : r.length === 1 ? r[0].name : `${r.length} ORs`;
  });
  hideCancelled = signal(false);
  busy = signal(false);
  error = signal<string | null>(null);
  data = signal<OrBookData | null>(null);
  selected = signal<OrBooking | null>(null);
  /** Ticks each minute, for the "now" line. */
  private now = signal(new Date());
  private seq = 0;

  /** The period asked for: the day, or its week (Sunday to Saturday, as elsewhere in the app). */
  range = computed(() => {
    const a = parseDay(this.anchor());
    if (this.mode() === 'day') return { from: iso(a), to: iso(a) };
    const s = sundayOf(a);
    return { from: iso(s), to: iso(addDays(s, 6)) };
  });

  rangeLabel = computed(() => {
    const { from, to } = this.range();
    const f = parseDay(from), t = parseDay(to);
    const M = (d: Date) => d.toLocaleString('en-GB', { month: 'short' });
    if (from === to) return `${DAY_NAMES[f.getDay()]} ${f.getDate()} ${M(f)} ${f.getFullYear()}`;
    return f.getMonth() === t.getMonth()
      ? `${f.getDate()}–${t.getDate()} ${M(t)} ${t.getFullYear()}`
      : `${f.getDate()} ${M(f)} – ${t.getDate()} ${M(t)} ${t.getFullYear()}`;
  });

  /** Bookings in view: the rooms picked, cancelled ones unless hidden. */
  shown = computed(() => {
    const d = this.data(), p = this.picked(), hide = this.hideCancelled();
    return (d?.bookings ?? []).filter(b => (p === null || p.includes(b.theatreId)) && !(hide && b.status === 'cancelled'));
  });
  cancelledCount = computed(() => this.shown().filter(b => b.status === 'cancelled').length);

  /**
   * The rooms the menu offers: every room, but on a doctor's book only the rooms where the doctor has a booking in the period
   * (cancelled ones count unless hidden), so the calendar is not mostly empty rooms.
   */
  pickable = computed(() => {
    const all = this.data()?.theatres ?? [];
    if (!this.mine()) return all;
    const hide = this.hideCancelled();
    const used = new Set((this.data()?.bookings ?? []).filter(b => !(hide && b.status === 'cancelled')).map(b => b.theatreId));
    return all.filter(t => used.has(t.theatreId));
  });
  /** The rooms in view: the ticked ones of those offered. */
  rooms = computed(() => {
    const p = this.picked();
    return p === null ? this.pickable() : this.pickable().filter(t => p.includes(t.theatreId));
  });

  days = computed(() => {
    const { from, to } = this.range(), today = iso(this.now());
    const out: { key: string; label: string; sub: string; today: boolean }[] = [];
    for (let d = parseDay(from); iso(d) <= to; d = addDays(d, 1))
      out.push({ key: iso(d), label: DAY_NAMES[d.getDay()], sub: fmtDate(iso(d)), today: iso(d) === today });
    return out;
  });

  /** Week with all rooms: a board, rooms down and days across. Null for the time grid. */
  board = computed(() => {
    if (this.mode() !== 'week' || (this.picked() !== null && this.rooms().length === 1)) return null; // one room's week: the time grid
    const days = this.days(), list = this.shown();
    return this.rooms().map(theatre => ({
      theatre,
      cells: days.map(day => list.filter(b => b.theatreId === theatre.theatreId && b.date.slice(0, 10) === day.key).sort(byTime)),
    }));
  });

  /** The hours the grid shows: 07:00 to 19:00, widened to fit every booking in view. */
  hourFrom = computed(() => Math.min(7, ...this.shown().filter(b => b.startMinute !== null).map(b => Math.floor(b.startMinute! / 60))));
  hourTo = computed(() => Math.max(19, ...this.shown().filter(b => b.endMinute !== null).map(b => Math.ceil(b.endMinute! / 60))));
  hours = computed(() => Array.from({ length: this.hourTo() - this.hourFrom() }, (_, i) => this.hourFrom() + i));
  gridHeight = computed(() => (this.hourTo() - this.hourFrom()) * PX_PER_HOUR);

  /** Time-grid columns: rooms on a day, or days for one room. */
  columns = computed<Column[]>(() => {
    const list = this.shown();
    const col = (key: string, label: string, items: OrBooking[], sub?: string, today?: boolean): Column => ({
      key, label, sub, today, placed: this.place(items.filter(b => b.startMinute !== null)), untimed: items.filter(b => b.startMinute === null),
    });
    if (this.mode() === 'day') {
      const day = this.range().from, today = day === iso(this.now());
      return this.rooms().map(t => col(`t${t.theatreId}`, t.name, list.filter(b => b.theatreId === t.theatreId), undefined, today));
    }
    return this.days().map(d => col(d.key, d.label, list.filter(b => b.date.slice(0, 10) === d.key), d.sub, d.today));
  });
  /** The axis, then each column wide enough for its overlapping bookings side by side (about 120px each). */
  gridColumns = computed(() => '56px ' + this.columns()
    .map(c => `minmax(${Math.max(150, Math.max(1, ...c.placed.map(p => p.lanes)) * 120)}px, 1fr)`).join(' '));
  hasUntimed = computed(() => this.columns().some(c => c.untimed.length > 0));

  nowTop = computed(() => {
    const n = this.now(), m = n.getHours() * 60 + n.getMinutes();
    return m < this.hourFrom() * 60 || m > this.hourTo() * 60 ? null : (m - this.hourFrom() * 60) * PX_PER_HOUR / 60;
  });

  constructor() {
    const v = this.cache.view<OrBookViewState>(this.viewKey);
    if (v) { this.mode.set(v.mode); this.anchor.set(v.anchor); this.picked.set(v.picked?.length ? v.picked : null); this.hideCancelled.set(v.hideCancelled); }
    effect(() => {
      const view: OrBookViewState = { mode: this.mode(), anchor: this.anchor(), picked: this.picked(), hideCancelled: this.hideCancelled() };
      untracked(() => this.cache.keepView(this.viewKey, view));
    });
    effect(() => { this.range(); this.doctorId(); untracked(() => void this.load()); });
    const timer = setInterval(() => this.now.set(new Date()), 60_000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  async load(): Promise<void> {
    const seq = ++this.seq;
    if (this.mine() && this.doctorId() === null) { this.data.set(null); this.busy.set(false); return; }
    const params = { ...this.range(), doctorId: this.doctorId() };
    const key = `or-book|${params.from}|${params.to}|${params.doctorId ?? 'all'}`;
    const kept = this.cache.get<OrBookData>(key, OrBookPage.FRESH_MS);
    this.error.set(null);
    if (kept) this.data.set(kept.data);
    if (kept?.fresh) { this.busy.set(false); return; }
    this.busy.set(!kept);
    try {
      const d = await this.cache.fetchOnce(key, () => firstValueFrom(this.api.get<OrBookData>('or-book', params)));
      if (seq === this.seq) this.data.set(d);
    }
    catch (e) { if (seq === this.seq && !kept) this.error.set(toApiError(e).message); }
    finally { if (seq === this.seq) this.busy.set(false); }
  }

  /** Lays out a column's timed bookings: overlapping ones side by side, each cluster of overlaps sharing its lane count. */
  private place(items: OrBooking[]): Placed[] {
    const from = this.hourFrom() * 60;
    const sorted = [...items].sort(byTime);
    const out: Placed[] = [];
    let cluster: Placed[] = [], laneEnds: number[] = [], clusterEnd = -1;
    const close = () => { for (const p of cluster) p.lanes = laneEnds.length; cluster = []; laneEnds = []; };
    for (const b of sorted) {
      const s = b.startMinute!, e = Math.max(b.endMinute ?? s + 60, s + 20);
      if (s >= clusterEnd) close();
      let lane = laneEnds.findIndex(end => end <= s);
      if (lane < 0) { lane = laneEnds.length; laneEnds.push(e); } else laneEnds[lane] = e;
      clusterEnd = Math.max(clusterEnd, e);
      const p: Placed = { b, top: (s - from) * PX_PER_HOUR / 60, height: Math.max(22, (e - s) * PX_PER_HOUR / 60 - 2), lane, lanes: 1 };
      cluster.push(p); out.push(p);
    }
    close();
    return out;
  }

  step(n: number): void { this.anchor.set(iso(addDays(parseDay(this.anchor()), this.mode() === 'day' ? n : 7 * n))); }
  goToday(): void { this.anchor.set(iso(new Date())); }
  goTo(v: string): void { if (/^\d{4}-\d{2}-\d{2}$/.test(v)) this.anchor.set(v); }
  /** All ORs: every room offered is ticked. */
  allRooms = computed(() => {
    const p = this.picked(), offered = this.pickable();
    return p === null || (offered.length > 0 && offered.every(t => p.includes(t.theatreId)));
  });
  /** Some rooms ticked, not all: All ORs shows a dash. */
  someRooms = computed(() => !this.allRooms() && this.rooms().length > 0);
  isPicked(id: number): boolean { const p = this.picked(); return p === null || p.includes(id); }
  /** " in this room" / " in these rooms" when not every room is in view. */
  inRooms = computed(() => this.allRooms() ? '' : this.rooms().length === 1 ? ' in this room' : ' in these rooms');
  /** All ORs ticks every room, so one can then be unticked; unticking it unticks every room. */
  pickAll(box: HTMLInputElement): void { this.picked.set(box.checked ? null : []); }
  /** Ticks or unticks one room. Unticking one from All ORs leaves every other room ticked; ticking the last one is All ORs. */
  toggleRoom(id: number, box: HTMLInputElement): void {
    const offered = this.pickable().map(t => t.theatreId), p = this.picked() ?? offered;
    const next = p.includes(id) ? p.filter(x => x !== id) : [...p, id];
    this.picked.set(offered.every(x => next.includes(x)) ? null : offered.filter(x => next.includes(x)));
    box.checked = this.isPicked(id);
  }
  closeRoomMenu(e: MouseEvent): void {
    if (this.roomMenu() && !this.roomPicker()?.nativeElement.contains(e.target as Node)) this.roomMenu.set(false);
  }
  /** That room alone (from the week board: its week as a time grid). */
  openRoom(id: number): void { this.picked.set([id]); this.roomMenu.set(false); }

  label(s: BookingStatus): string { return STATUS_LABEL[s]; }
  chipClass(s: BookingStatus): string { return s === 'done' ? 'good' : s === 'in-progress' ? 'warn' : s === 'cancelled' ? '' : 'info'; }
  roomName(id: number): string { return this.data()?.theatres.find(t => t.theatreId === id)?.name ?? `OR ${id}`; }
  pad(h: number): string { return String(h).padStart(2, '0'); }
  firstProcedure(b: OrBooking): string {
    const first = b.procedures?.split('\n')[0] ?? '';
    return first.replace(/^\S+\s+-\s+/, '') || 'No procedure listed';
  }
  anaesthesiaText(b: OrBooking): string { return [b.anaesthesia, b.asa ? `ASA ${b.asa}` : null].filter(x => !!x).join(' · '); }
  duration(b: OrBooking): string {
    return b.startMinute !== null && b.endMinute !== null ? ` (${fmtMinutes(b.endMinute - b.startMinute)})` : '';
  }
  overText(b: OrBooking): string {
    return `Booked ${b.bookedMinutes} min, standard ${b.standardMinutes} min: ${b.overStandardMinutes} min over`;
  }
  aria(b: OrBooking): string {
    return `${this.label(b.status)}${b.emergency ? ', emergency' : ''}: ${b.start ?? 'no time'}${b.end ? ' to ' + b.end : ''}, `
      + `${b.patientName ?? 'MRN ' + b.mrn}, ${this.firstProcedure(b)}, ${b.surgeon ?? 'no surgeon'}, ${this.roomName(b.theatreId)}`
      + (b.overStandardMinutes ? `, booked ${b.overStandardMinutes} minutes over standard time` : '');
  }

  /** The journey is a doctor's view: from the doctor's OR Book, as that doctor; from the admin's, as the booking's primary surgeon. */
  openJourney(b: OrBooking): void {
    if (!this.mine()) {
      if (!b.surgeonId) return;
      this.viewing.set({ doctorId: b.surgeonId, name: b.surgeon ?? `Doctor ${b.surgeonId}` });
    }
    this.selected.set(null);
    void this.router.navigate(['/journey'], { queryParams: { reservation: b.reservationId, patient: b.patientId, admission: b.admissionNo } });
  }
}

function byTime(a: OrBooking, b: OrBooking): number {
  return (a.startMinute ?? 9999) - (b.startMinute ?? 9999) || a.reservationId - b.reservationId;
}
