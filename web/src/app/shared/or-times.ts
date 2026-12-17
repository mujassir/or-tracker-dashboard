import { Component, computed, input } from '@angular/core';

/** One row of the OR step's OR Timeline section, as the API sends it: Time (the name), At (yyyy-MM-dd HH:mm or null), What. */
type TimeRow = Record<string, string | null>;

interface TimeNode { name: string; at: Date | null; time: string | null; what: string | null; }
interface TimeGap { minutes: number | null; text: string; grow: number; backwards: boolean; }

const AT = /^(\d{4})-(\d{2})-(\d{2}) (\d{2}):(\d{2})$/;
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/**
 * The OR times as a journey: room in, anaesthesia start, surgery start, surgery end, anaesthesia end and room out as dots in order.
 * The gap between two dots grows with the time between them (time reads left to right) and says how many minutes it was;
 * a time not recorded is a dashed dot, and a time before the one ahead of it (out of order) marks its gap in red.
 */
@Component({
  selector: 'v-or-times',
  template: `
    <div class="track" role="list" aria-label="OR times, in order">
      @for (n of nodes(); track n.name; let i = $index) {
        @if (i > 0) {
          @let g = gaps()[i - 1];
          <div class="gap" [class.unknown]="g.minutes === null" [class.backwards]="g.backwards" [style.flex-grow]="g.grow" aria-hidden="true">
            @if (g.text) { <span class="mins">{{ g.text }}</span> }
          </div>
        }
        <div class="node" role="listitem" [class.missing]="!n.at" [class.first]="i === 0" [class.last]="i === nodes().length - 1"
             [attr.title]="n.what" [attr.aria-label]="n.name + ': ' + (n.time ?? 'not recorded') + (n.what ? '. ' + n.what : '')">
          <span class="dot" aria-hidden="true"></span>
          <span class="name">{{ n.name }}</span>
          <span class="time">{{ n.time ?? 'Not recorded' }}</span>
        </div>
      }
    </div>
  `,
  styles: `
    :host { display: block; overflow-x: auto; padding-bottom: 2px; }
    /* Nodes keep their width; the gaps share the rest by minutes, never narrower than a short label. */
    .track { display: flex; align-items: flex-start; min-width: 600px; padding-top: 20px; }
    .node { flex: none; width: 78px; display: flex; flex-direction: column; align-items: center; gap: 4px; position: relative; text-align: center; }
    /* Half a line each side of the dot joins it to its gaps. */
    .node::before, .node::after { content: ''; position: absolute; top: 6px; height: 2px; width: calc(50% - 7px); background: var(--border-strong); }
    .node::before { left: 0; }
    .node::after { right: 0; }
    .node.first::before, .node.last::after { display: none; }
    .dot { width: 14px; height: 14px; box-sizing: border-box; border-radius: 50%; background: var(--good); border: 2px solid var(--good);
           box-shadow: 0 0 0 3px var(--surface-solid); position: relative; z-index: 1; }
    .node.missing .dot { background: var(--surface-2); border: 2px dashed var(--border-strong); }
    .name { font-size: 11px; line-height: 1.2; color: var(--text-2); }
    .time { font-size: 13px; font-weight: 700; color: var(--text); font-variant-numeric: tabular-nums; }
    .node.missing .time { font-size: 11.5px; font-weight: 500; color: var(--text-3); }
    .gap { flex: 1 1 34px; min-width: 34px; position: relative; height: 14px; }
    .gap::before { content: ''; position: absolute; left: 0; right: 0; top: 6px; height: 2px; background: var(--border-strong); }
    .gap.unknown::before { background: none; border-top: 2px dashed var(--border-strong); height: 0; }
    .gap.backwards::before { background: var(--bad); }
    .mins { position: absolute; left: 50%; bottom: 100%; transform: translateX(-50%); margin-bottom: 2px; white-space: nowrap;
            font-size: 11px; font-weight: 600; color: var(--text-2); font-variant-numeric: tabular-nums; }
    .gap.backwards .mins { color: var(--bad); }
  `,
})
export class OrTimes {
  readonly rows = input.required<TimeRow[]>();

  readonly nodes = computed<TimeNode[]>(() => {
    const raw = this.rows().map(r => ({ name: r['Time'] ?? '', at: parse(r['At']), what: r['What'] ?? null }));
    const first = raw.find(r => r.at)?.at ?? null;
    return raw.map(r => ({ ...r, time: r.at ? label(r.at, first) : null }));
  });

  /** The gap before each node after the first: minutes from the dot before it, when both are recorded. */
  readonly gaps = computed<TimeGap[]>(() => {
    const ns = this.nodes();
    return ns.slice(1).map((n, i) => {
      const prev = ns[i];
      if (!prev.at || !n.at) return { minutes: null, text: '', grow: 1, backwards: false };
      const minutes = Math.round((n.at.getTime() - prev.at.getTime()) / 60000);
      if (minutes < 0) return { minutes, text: 'out of order', grow: 1, backwards: true };
      return { minutes, text: minutes === 0 ? 'same time' : duration(minutes), grow: Math.max(minutes, 1), backwards: false };
    });
  });
}

function parse(v: string | null | undefined): Date | null {
  const m = v ? AT.exec(v) : null;
  return m ? new Date(+m[1], +m[2] - 1, +m[3], +m[4], +m[5]) : null;
}

/** HH:mm, with the day in front when it is not the day of the first time (surgery past midnight). */
function label(d: Date, first: Date | null): string {
  const hm = `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
  return first && d.toDateString() !== first.toDateString() ? `${d.getDate()} ${MONTHS[d.getMonth()]} ${hm}` : hm;
}

function duration(minutes: number): string {
  if (minutes < 60) return `${minutes} min`;
  const h = Math.floor(minutes / 60), m = minutes % 60;
  return m ? `${h} h ${m} min` : `${h} h`;
}
