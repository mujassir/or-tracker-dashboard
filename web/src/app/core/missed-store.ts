import { effect, inject, Injectable } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Api } from './api';
import { Auth } from './auth';
import { MissedOpportunities } from './models';

interface Entry { data: MissedOpportunities; at: number; }

/**
 * A doctor's missed opportunities, kept in memory while the app is open, for the Missed opportunities page and the dashboard's alert
 * (both read it), so going back to either shows the list at once while a fresh one loads in the background. Filled ahead by Preload.
 * Cleared on sign-out: it holds patient data.
 */
@Injectable({ providedIn: 'root' })
export class MissedStore {
  /** An answer this young is shown without asking the server again. The list changes slowly (requests at least 14 days old). */
  static readonly FRESH_MS = 5 * 60_000;
  /** The period the dashboard's alert and the page open on. */
  static readonly DEFAULT_DAYS = 30;
  /** At most this many answers (doctor and period) are kept; the oldest go first. */
  private static readonly MAX = 12;

  private api = inject(Api);
  private readonly entries = new Map<string, Entry>();
  private readonly pending = new Map<string, Promise<MissedOpportunities>>();

  constructor() {
    const auth = inject(Auth);
    effect(() => { if (!auth.user()) { this.entries.clear(); this.pending.clear(); } });
  }

  cached(doctorId: number, days = MissedStore.DEFAULT_DAYS): { data: MissedOpportunities; fresh: boolean } | null {
    const e = this.entries.get(MissedStore.key(doctorId, days));
    return e ? { data: e.data, fresh: Date.now() - e.at < MissedStore.FRESH_MS } : null;
  }

  /** Asks the server (or joins the same request on its way) and keeps the answer. prefetch: loaded ahead, logged apart from views. */
  fetch(doctorId: number, days = MissedStore.DEFAULT_DAYS, prefetch = false): Promise<MissedOpportunities> {
    const key = MissedStore.key(doctorId, days);
    const on = this.pending.get(key);
    if (on) return on;
    const p = firstValueFrom(this.api.get<MissedOpportunities>('missed', { doctorId, days, ...(prefetch ? { prefetch: 'true' } : {}) }))
      .then(d => {
        this.entries.delete(key);
        this.entries.set(key, { data: d, at: Date.now() });
        while (this.entries.size > MissedStore.MAX) this.entries.delete(this.entries.keys().next().value!);
        return d;
      })
      .finally(() => this.pending.delete(key));
    this.pending.set(key, p);
    return p;
  }

  private static key(doctorId: number, days: number): string { return `${doctorId}|${days}`; }
}
