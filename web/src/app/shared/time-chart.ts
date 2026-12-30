import { afterNextRender, Component, computed, DestroyRef, ElementRef, inject, input, output, signal } from '@angular/core';

/** One step of time. few: a value from too few cases to rely on, drawn hollow (line) or as usual (columns). */
export interface TimePoint { id: string; label: string; axis: string; value: number | null; text: string; note?: string; few?: boolean; }

const PAD = { l: 40, r: 14, t: 14, b: 24 };
const H = 190;

/**
 * One measure over time, as columns (a count) or a line (a rate), with an optional target. Every step can be clicked, or reached with
 * the arrow keys and picked with Enter. Drawn in SVG at its real width, so the text keeps its size; no library.
 */
@Component({
  selector: 'v-time-chart',
  template: `
    <div class="box" (mouseleave)="hover.set(null)">
      <svg [attr.width]="width()" [attr.height]="h" role="group" [attr.aria-label]="label() + '. Use the arrow keys to move and Enter to select.'">
        @for (t of geo().ticks; track t.v) {
          <line class="grid" [attr.x1]="pad.l" [attr.x2]="width() - pad.r" [attr.y1]="t.y" [attr.y2]="t.y" [class.base]="t.v === 0" />
          <text class="axis" [attr.x]="pad.l - 7" [attr.y]="t.y + 4" text-anchor="end">{{ t.label }}</text>
        }
        @for (b of geo().bands; track b.p.id) {
          @if (b.p.id === selected() || b.i === hover()) {
            <rect class="band" [class.on]="b.p.id === selected()" [attr.x]="b.x" [attr.y]="pad.t - 6" [attr.width]="b.w" [attr.height]="h - pad.t - pad.b + 6" />
          }
          @if (kind() === 'columns' && b.y !== null && b.p.value) {
            <path class="col" [class.dim]="selected() && b.p.id !== selected()" [attr.d]="b.col" />
          }
          @if (b.axis) { <text class="axis" [attr.x]="b.cx" [attr.y]="h - 6" text-anchor="middle">{{ b.p.axis }}</text> }
        }
        @if (kind() === 'line') {
          @for (l of geo().lines; track $index) { <polyline class="line" [attr.points]="l" /> }
          @for (b of geo().bands; track b.p.id) {
            @if (b.y !== null && (dots() || b.i === hover() || b.p.id === selected())) { <circle class="dot" [class.few]="b.p.few" [attr.cx]="b.cx" [attr.cy]="b.y" [attr.r]="b.i === hover() || b.p.id === selected() ? 5.5 : 4" /> }
          }
        }
        @if (geo().target; as t) {
          <line class="target" [attr.x1]="pad.l" [attr.x2]="width() - pad.r" [attr.y1]="t" [attr.y2]="t" />
          <text class="axis" [attr.x]="width() - pad.r" [attr.y]="t - 5" text-anchor="end">Target {{ target() }}{{ unit() }}</text>
        }
        @for (b of geo().bands; track b.p.id) {
          <rect class="hit" role="button" [attr.x]="b.x" y="0" [attr.width]="b.w" [attr.height]="h" [attr.tabindex]="b.i === tabStop() ? 0 : -1"
                [attr.aria-pressed]="b.p.id === selected()" [attr.aria-label]="b.p.label + ': ' + b.p.text + (b.p.note ? ', ' + b.p.note : '')"
                (mouseenter)="hover.set(b.i)" (focus)="hover.set(b.i); at.set(b.i)" (blur)="hover.set(null)" (click)="pick.emit(b.p.id)" (keydown)="key($event, b)" />
        }
      </svg>
      @if (geo().empty) { <p class="none faint">{{ emptyText() }}</p> }
      @if (tip(); as t) {
        <div class="tip" [style.left.px]="t.left" [style.transform]="t.shift"><strong>{{ t.p.text }}</strong><span>{{ t.p.label }}</span>@if (t.p.note) { <span>{{ t.p.note }}</span> }</div>
      }
    </div>
  `,
  styles: `
    :host { display: block; min-width: 0; }
    .box { position: relative; }
    svg { display: block; max-width: 100%; }
    .grid { stroke: var(--border); } .grid.base { stroke: var(--border-strong); }
    .axis { fill: var(--text-3); font-size: 12px; font-variant-numeric: tabular-nums; }
    .band { fill: var(--surface-hover); } .band.on { fill: var(--accent-soft); }
    .col { fill: var(--chart-1); } .col.dim { opacity: .4; }
    .line { fill: none; stroke: var(--chart-1); stroke-width: 2; stroke-linejoin: round; stroke-linecap: round; }
    .dot { fill: var(--chart-1); stroke: var(--surface); stroke-width: 2; } .dot.few { fill: var(--surface); stroke: var(--chart-1); }
    .target { stroke: var(--text-2); stroke-dasharray: 4 4; }
    .hit { fill: transparent; cursor: pointer; } .hit:focus-visible { outline: 2px solid var(--focus); outline-offset: -2px; }
    .none { position: absolute; inset: 40% 0 auto; text-align: center; margin: 0; pointer-events: none; }
    .tip { position: absolute; top: -8px; z-index: 5; pointer-events: none; display: flex; flex-direction: column; padding: 7px 10px; white-space: nowrap; font-size: 12.5px;
           color: var(--text-2); background: var(--surface-raised); border: 1px solid var(--border-strong); border-radius: var(--radius-sm); box-shadow: var(--shadow); }
    .tip strong { color: var(--text); font-size: 14px; }
  `,
})
export class TimeChart {
  label = input.required<string>();
  kind = input<'columns' | 'line'>('line');
  points = input.required<TimePoint[]>();
  unit = input('');
  /** Off: a line alone, with a dot only on the step pointed at or selected. */
  dots = input(true);
  target = input<number | null>(null);
  /** The top of the scale is at least this (a percentage of small numbers must not look large). */
  atLeast = input(1);
  max = input<number | null>(null);
  selected = input<string | null>(null);
  emptyText = input('Nothing recorded in HIS for this selection');
  pick = output<string>();

  readonly pad = PAD;
  readonly h = H;
  width = signal(480);
  hover = signal<number | null>(null);
  /** The step the keyboard is on: one tab stop for the whole graph. */
  at = signal(0);
  tabStop = computed(() => Math.min(this.at(), Math.max(0, this.points().length - 1)));

  constructor() {
    const el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const destroy = inject(DestroyRef);
    afterNextRender(() => {
      const set = () => { if (el.clientWidth) this.width.set(Math.max(220, el.clientWidth)); };
      set();
      if (typeof ResizeObserver === 'undefined') return;
      const ro = new ResizeObserver(set);
      ro.observe(el);
      destroy.onDestroy(() => ro.disconnect());
    });
  }

  readonly geo = computed(() => {
    const pts = this.points(), w = this.width(), target = this.target();
    const values = pts.filter(p => p.value !== null).map(p => p.value as number);
    const { top, step } = scale(Math.max(this.atLeast(), target ?? 0, ...values), this.max());
    const y = (v: number) => PAD.t + (1 - v / top) * (H - PAD.t - PAD.b);
    const bw = (w - PAD.l - PAD.r) / Math.max(1, pts.length);
    const cw = Math.max(3, Math.min(24, bw - 2));
    // As many dates as fit without touching.
    const every = Math.max(1, Math.ceil(54 / bw));
    const bands = pts.map((p, i) => {
      const x = PAD.l + i * bw, cx = x + bw / 2, py = p.value === null ? null : y(p.value), base = y(0);
      const r = py === null ? 0 : Math.min(4, cw / 2, base - py);
      return {
        p, i, x, w: bw, cx, y: py, axis: i % every === 0,
        col: py === null ? '' : `M${cx - cw / 2} ${base}V${py + r}Q${cx - cw / 2} ${py} ${cx - cw / 2 + r} ${py}H${cx + cw / 2 - r}Q${cx + cw / 2} ${py} ${cx + cw / 2} ${py + r}V${base}Z`,
      };
    });
    // A step with nothing to measure breaks the line: no value is made up between.
    const lines: string[] = [];
    let run: string[] = [];
    const end = () => {
      if (run.length > 1) lines.push(run.join(' '));
      // A step alone has no line: without dots it is a short dash, so it is still seen.
      else if (run.length && !this.dots()) { const [x, at] = run[0].split(','); lines.push(`${+x - 4},${at} ${+x + 4},${at}`); }
      run = [];
    };
    for (const b of bands) { if (b.y === null) end(); else run.push(`${b.cx},${b.y}`); }
    end();
    const ticks = Array.from({ length: Math.round(top / step) + 1 }, (_, i) => i * step).map(v => ({ v, y: y(v), label: `${v}${this.unit()}` }));
    return { bands, lines, ticks, target: target === null ? null : y(target), empty: values.length === 0 || (this.kind() === 'columns' && values.every(v => v === 0)) };
  });

  readonly tip = computed(() => {
    const i = this.hover(), b = i === null ? undefined : this.geo().bands[i];
    if (!b) return null;
    const w = this.width();
    return { p: b.p, left: b.cx, shift: b.cx < 90 ? 'translate(-20%, -60%)' : b.cx > w - 90 ? 'translate(-80%, -60%)' : 'translate(-50%, -60%)' };
  });

  key(e: KeyboardEvent, b: { i: number; p: TimePoint }): void {
    const n = this.points().length;
    const to = ({ ArrowRight: b.i + 1, ArrowLeft: b.i - 1, Home: 0, End: n - 1 } as Record<string, number>)[e.key];
    if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); this.pick.emit(b.p.id); }
    else if (to !== undefined && to >= 0 && to < n) {
      e.preventDefault();
      (e.target as Element).parentElement?.querySelectorAll<SVGElement>('.hit')[to]?.focus();
    }
  }
}

/** A round top of the scale and its step: 3 to 5 lines, whole numbers. */
function scale(max: number, cap: number | null): { top: number; step: number } {
  const raw = max / 4, mag = 10 ** Math.floor(Math.log10(raw));
  const step = Math.max(1, [1, 2, 2.5, 5, 10].map(m => m * mag).find(s => s >= raw && (s >= 10 || Number.isInteger(s))) ?? 1);
  const top = Math.ceil(max / step) * step;
  return cap !== null && top > cap ? { top: cap, step: cap / 4 } : { top, step };
}
