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
  /** At most this many answers are kept (each period, tile and page is one); the oldest go first. */
  private static readonly MAX = 40;

  private readonly entries = new Map<string, Entry>();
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

  clear(): void { this.entries.clear(); this.view = null; }
}
