import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { DoctorList, DoctorRow } from '../core/models';
import { Period } from '../core/period';
import { Viewing } from '../core/viewing';

type SortKey = 'doctorName' | 'specialty' | 'clinic' | 'admissionRequests' | 'requested' | 'admitted' | 'cancelled' | 'emergency' | 'upcomingOperations';

/** Issue #2: every doctor with surgical admission requests in the period (medical admissions are left out). Pick one to view the app as that doctor. */
@Component({
  selector: 'v-doctors',
  imports: [FormsModule],
  template: `
    <div class="head">
      <div>
        <h1>Doctors</h1>
        <p class="muted">Doctors with surgical admission requests in the period (with an OR booking), from HIS. Medical admissions are not counted. Pick a doctor to see the OR Tracker as they would.</p>
      </div>
    </div>

    <form class="card filters" (submit)="$event.preventDefault()">
      <label class="field grow">Search <input type="search" name="q" [ngModel]="query()" (ngModelChange)="query.set($event)" placeholder="Doctor, specialty or clinic" /></label>
      @if (busy()) { <span class="faint" role="status">Loading…</span> }
    </form>

    @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }

    @if (data(); as d) {
      <p class="faint">{{ rows().length }} of {{ d.doctors.length }} doctors · {{ d.from }} to {{ d.to }}</p>
      <div class="card table-wrap">
        <table class="data">
          <thead>
            <tr>
              <th><button type="button" (click)="sortBy('doctorName')">Doctor{{ arrow('doctorName') }}</button></th>
              <th><button type="button" (click)="sortBy('specialty')">Specialty{{ arrow('specialty') }}</button></th>
              <th><button type="button" (click)="sortBy('clinic')">Main clinic{{ arrow('clinic') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('admissionRequests')">Surgical requests{{ arrow('admissionRequests') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('requested')">Requested{{ arrow('requested') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('admitted')">Admitted{{ arrow('admitted') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('cancelled')">Cancelled{{ arrow('cancelled') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('emergency')">Emergency{{ arrow('emergency') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('upcomingOperations')">Upcoming operations{{ arrow('upcomingOperations') }}</button></th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (r of rows(); track r.doctorId) {
              <tr [class.selected]="viewing.doctor()?.doctorId === r.doctorId">
                <td><strong>{{ r.doctorName }}</strong></td>
                <td>{{ r.specialty || '—' }}</td>
                <td>{{ r.clinic || '—' }}</td>
                <td class="num"><strong>{{ r.admissionRequests }}</strong></td>
                <td class="num">{{ r.requested }}</td>
                <td class="num">{{ r.admitted }}</td>
                <td class="num">{{ r.cancelled }}</td>
                <td class="num">{{ r.emergency }}</td>
                <td class="num">{{ r.upcomingOperations }}</td>
                <td><button class="btn" type="button" (click)="view(r)">View as doctor</button></td>
              </tr>
            } @empty {
              <tr><td colspan="10" class="muted">No doctor has surgical admission requests in this period.</td></tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
  styles: `
    .head { display: flex; justify-content: space-between; align-items: flex-end; gap: 12px; margin-bottom: 16px; }
    h1 { margin: 0 0 4px; }
    .filters { display: flex; flex-wrap: wrap; gap: 12px; align-items: flex-end; margin-bottom: 16px; }
    .filters .grow { flex: 1; min-width: 200px; }
    tr.selected td { background: var(--accent-soft); }
  `,
})
export class DoctorsPage {
  private api = inject(Api);
  private router = inject(Router);
  viewing = inject(Viewing);

  period = inject(Period);
  query = signal('');
  busy = signal(false);
  error = signal<string | null>(null);
  data = signal<DoctorList | null>(null);
  sort = signal<{ key: SortKey; desc: boolean }>({ key: 'admissionRequests', desc: true });

  rows = computed<DoctorRow[]>(() => {
    const list = this.data()?.doctors ?? [];
    const q = this.query().trim().toLowerCase();
    const filtered = q ? list.filter(r => [r.doctorName, r.specialty, r.clinic].some(v => (v ?? '').toLowerCase().includes(q))) : list;
    const { key, desc } = this.sort();
    return [...filtered].sort((a, b) => {
      const x = a[key] ?? '', y = b[key] ?? '';
      const c = typeof x === 'number' && typeof y === 'number' ? x - y : String(x).localeCompare(String(y));
      return desc ? -c : c;
    });
  });

  /** Loads now and again whenever the period in the header changes. */
  constructor() { effect(() => { this.period.range(); untracked(() => void this.load()); }); }

  async load(): Promise<void> {
    this.busy.set(true); this.error.set(null);
    const range = this.period.range();
    try {
      const d = await firstValueFrom(this.api.get<DoctorList>('doctors', { ...range }));
      if (this.period.range() === range) this.data.set(d);
    }
    catch (e) { this.error.set(toApiError(e).message); }
    finally { this.busy.set(false); }
  }

  sortBy(key: SortKey): void {
    const s = this.sort();
    this.sort.set({ key, desc: s.key === key ? !s.desc : typeof (this.data()?.doctors[0]?.[key]) === 'number' });
  }

  arrow(key: SortKey): string {
    const s = this.sort();
    return s.key === key ? (s.desc ? ' ↓' : ' ↑') : '';
  }

  view(r: DoctorRow): void {
    this.viewing.set({ doctorId: r.doctorId, name: r.doctorName });
    void this.router.navigate(['/dashboard']);
  }
}
