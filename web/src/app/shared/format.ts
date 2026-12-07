/** HIS date-times arrive as local times without a zone ("2026-12-05T20:05:00"), and are shown as they are. */

const pad = (n: number) => String(n).padStart(2, '0');

export function parseLocal(iso: string | null | undefined): Date | null {
  if (!iso) return null;
  const d = new Date(iso);
  return isNaN(d.getTime()) ? null : d;
}

export function fmtTime(iso: string | null | undefined): string {
  const d = parseLocal(iso);
  return d ? `${pad(d.getHours())}:${pad(d.getMinutes())}` : '—';
}

const DAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

export function fmtDate(iso: string | null | undefined, withDay = false): string {
  const d = parseLocal(iso);
  if (!d) return '—';
  return `${withDay ? DAYS[d.getDay()] + ' ' : ''}${d.getDate()} ${MONTHS[d.getMonth()]}`;
}

export function fmtDateTime(iso: string | null | undefined): string {
  const d = parseLocal(iso);
  return d ? `${fmtDate(iso, true)} ${fmtTime(iso)}` : '—';
}

/** 108 → "1 h 48 min". */
export function fmtMinutes(m: number | null | undefined): string {
  if (m === null || m === undefined) return '—';
  const v = Math.round(Math.abs(m));
  const h = Math.floor(v / 60);
  const r = v % 60;
  return h > 0 ? `${h} h ${r} min` : `${r} min`;
}

/** A signed difference: "+4 min", "−12 min", "on time". */
export function fmtDiff(m: number | null | undefined): string {
  if (m === null || m === undefined) return '—';
  const v = Math.round(m);
  if (v === 0) return 'on time';
  return `${v > 0 ? '+' : '−'}${Math.abs(v)} min`;
}

export function iso(d: Date): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}
