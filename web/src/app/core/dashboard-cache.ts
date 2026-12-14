import { effect, inject, Injectable } from '@angular/core';
import { Auth } from './auth';
import { JourneyMilestone } from './models';

/** A part of the Planned or Claims tile picked to filter the list. */
export interface TilePart { tile: string; id: string; label: string; }

/** What the dashboard showed: the tile or tile part picked and the page, for one doctor and period. */
export interface DashboardView {
  scope: string;
  filter: JourneyMilestone | null;
  part: TilePart | null;
  page: number;
}

interface Entry { data: unknown; at: number; }

/**
 * The dashboard's last answers, kept in memory while the app is open, so coming back to the dashboard (from a journey, the patients
 * list) shows them at once, on the same tile and page, while fresh data loads in the background. HIS data changes slowly, so an answer
 * younger than FRESH_MS is not asked for again (the server keeps its built list as long). Cleared on sign-out: it holds patient data.
 */
@Injectable({ providedIn: 'root' })
export class DashboardCache {
  /** An answer this young is shown without asking the server again. */
  static readonly FRESH_MS = 60_000;
  /** Journeys on a page of the dashboard's list. */
  static readonly PAGE_SIZE = 10;
  /** At most this many answers are kept (each period, tile and page is one); the oldest go first. */
  private static readonly MAX = 40;

  private readonly entries = new Map<string, Entry>();
  /** Answers on their way, so the dashboard and the background preload never ask for the same thing twice at once. */
  private readonly pending = new Map<string, Promise<unknown>>();
  view: DashboardView | null = null;

  constructor() {
    const auth = inject(Auth);
    effect(() => { if (!auth.user()) this.clear(); });
  }

  get<T>(key: string): { data: T; fresh: boolean } | null {
    const e = this.entries.get(key);
    return e ? { data: e.data as T, fresh: Date.now() - e.at < DashboardCache.FRESH_MS } : null;
  }

  set(key: string, data: unknown): void {
    this.entries.delete(key); // re-insert: the map's order is the age order
    this.entries.set(key, { data, at: Date.now() });
    while (this.entries.size > DashboardCache.MAX) this.entries.delete(this.entries.keys().next().value!);
  }

  /** Asks for an answer, or joins the same request already on its way, and keeps the answer. */
  fetchOnce<T>(key: string, fetch: () => Promise<T>): Promise<T> {
    const on = this.pending.get(key);
    if (on) return on as Promise<T>;
    const p = fetch().then(d => { this.set(key, d); return d; }).finally(() => this.pending.delete(key));
    this.pending.set(key, p);
    return p;
  }

  clear(): void { this.entries.clear(); this.pending.clear(); this.view = null; }

  // The keys of the dashboard's answers, in one place: the dashboard and the background preload (Preload) use the same ones.

  /** The doctor and period the data is for. */
  static scope(doctorId: number | undefined, range: { from: string; to: string }): string { return `${doctorId}|${range.from}|${range.to}`; }
  /** The tiles (the patients request with page size 0). */
  static tilesKey(scope: string): string { return `tiles|${scope}`; }
  /** A page of the journey list, filtered by a tile or a tile part ("tile:part") or neither. */
  static listKey(scope: string, milestone: string | null | undefined, part: string | null | undefined, page: number): string {
    return `patients|${scope}|${milestone ?? ''}|${part ?? ''}|${page}`;
  }
  /** The dashboard's header. */
  static headKey(scope: string): string { return `head|${scope}`; }
}
