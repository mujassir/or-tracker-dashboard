import { Component, computed, input } from '@angular/core';

export interface TrendPoint { t: number; v: number | null; }
export interface TrendSeries { name: string; color: string; points: TrendPoint[]; }

const W = 240;
const H = 76;
const PAD = { l: 30, r: 8, t: 8, b: 16 };

/**
 * A small line chart of one or two series over time, with the end of surgery marked by a dashed line and an optional threshold.
 * Drawn in SVG, so it needs no library and takes the theme's colours.
 */
@Component({
  selector: 'v-trend',
  template: `
    <figure>
      <figcaption><strong>{{ label() }}</strong> <span class="faint">{{ unit() }}</span><span class="latest">{{ latest() }}</span></figcaption>
      <svg [attr.viewBox]="'0 0 ' + w + ' ' + h" role="img" [attr.aria-label]="aria()">
        @if (geo(); as g) {
          <line class="grid" [attr.x1]="pad.l" [attr.x2]="w - pad.r" [attr.y1]="g.yTop" [attr.y2]="g.yTop" />
          <line class="grid" [attr.x1]="pad.l" [attr.x2]="w - pad.r" [attr.y1]="g.yBottom" [attr.y2]="g.yBottom" />
          <text class="axis" [attr.x]="pad.l - 4" [attr.y]="g.yTop + 3" text-anchor="end">{{ g.maxLabel }}</text>
          <text class="axis" [attr.x]="pad.l - 4" [attr.y]="g.yBottom + 3" text-anchor="end">{{ g.minLabel }}</text>
          @if (g.threshold !== null) {
            <line class="threshold" [attr.x1]="pad.l" [attr.x2]="w - pad.r" [attr.y1]="g.threshold" [attr.y2]="g.threshold" />
          }
          @if (g.marker !== null) {
            <line class="marker" [attr.x1]="g.marker" [attr.x2]="g.marker" [attr.y1]="pad.t - 2" [attr.y2]="g.yBottom" />
            <text class="axis" [attr.x]="g.marker + 3" [attr.y]="h - 4">surgery end</text>
          }
          @for (s of g.series; track s.name) {
            <polyline [attr.points]="s.line" fill="none" [attr.stroke]="s.color" stroke-width="2" stroke-linejoin="round" stroke-linecap="round" />
            @for (p of s.dots; track p.x) { <circle [attr.cx]="p.x" [attr.cy]="p.y" r="2.6" [attr.fill]="s.color"><title>{{ p.title }}</title></circle> }
          }
        } @else {
          <text class="axis" [attr.x]="w / 2" [attr.y]="h / 2" text-anchor="middle">No readings</text>
        }
      </svg>
    </figure>
  `,
  styles: `
    :host { display: block; min-width: 0; }
    figure { margin: 0; }
    figcaption { display: flex; align-items: baseline; gap: 6px; font-size: 12.5px; }
    .latest { margin-left: auto; font-variant-numeric: tabular-nums; color: var(--text-2); }
    svg { width: 100%; height: auto; display: block; overflow: visible; }
    .grid { stroke: var(--border); stroke-width: 1; }
    .axis { fill: var(--text-3); font-size: 9px; font-variant-numeric: tabular-nums; }
    .marker { stroke: var(--text-3); stroke-width: 1; stroke-dasharray: 3 3; }
    .threshold { stroke: var(--bad); stroke-width: 1; stroke-dasharray: 2 3; opacity: .8; }
  `,
})
export class Trend {
  label = input.required<string>();
  unit = input('');
  series = input.required<TrendSeries[]>();
  /** x range of the chart, in ms. */
  domain = input.required<[number, number]>();
  /** The end of surgery, in ms. */
  marker = input<number | null>(null);
  threshold = input<number | null>(null);
  latest = input('');
  decimals = input(0);
  /** The chart does not go below this (a score cannot be negative). */
  floor = input<number | null>(null);

  readonly w = W;
  readonly h = H;
  readonly pad = PAD;

  readonly geo = computed(() => {
    const series = this.series();
    const values = series.flatMap(s => s.points.filter(p => p.v !== null).map(p => p.v as number));
    if (values.length === 0) return null;
    const th = this.threshold();
    let lo = Math.min(...values, ...(th !== null ? [th] : []));
    let hi = Math.max(...values, ...(th !== null ? [th] : []));
    if (hi - lo < 1e-9) { lo -= 1; hi += 1; }
    const span = hi - lo;
    lo -= span * 0.08; hi += span * 0.08;
    const floor = this.floor();
    if (floor !== null && lo < floor) lo = floor;
    const [t0, t1] = this.domain();
    const x = (t: number) => PAD.l + ((t - t0) / Math.max(1, t1 - t0)) * (W - PAD.l - PAD.r);
    const y = (v: number) => PAD.t + (1 - (v - lo) / (hi - lo)) * (H - PAD.t - PAD.b);
    const d = this.decimals();
    const m = this.marker();
    return {
      yTop: PAD.t, yBottom: H - PAD.b,
      maxLabel: hi.toFixed(d), minLabel: lo.toFixed(d),
      threshold: th !== null ? y(th) : null,
      marker: m !== null && m >= t0 && m <= t1 ? x(m) : null,
      series: series.map(s => {
        const pts = s.points.filter(p => p.v !== null).map(p => ({ x: x(p.t), y: y(p.v as number), title: `${s.name} ${(p.v as number).toFixed(d)} at ${new Date(p.t).toTimeString().slice(0, 5)}` }));
        return { name: s.name, color: s.color, line: pts.map(p => `${p.x.toFixed(1)},${p.y.toFixed(1)}`).join(' '), dots: pts };
      }),
    };
  });

  readonly aria = computed(() => `${this.label()} ${this.unit()}: ${this.latest() || 'no readings'}`);
}
