/** The ER module's API answers (/api/er), apart from the OR's models. */

/** now: what the patient waits for. missing: passed, but HIS holds no time of it. none: not asked for on this visit. */
export type ErStatus = 'done' | 'now' | 'pending' | 'missing' | 'none';
export type ErTone = 'ok' | 'amber' | 'red';
export interface ErStep {
  id: 'arrival' | 'triage' | 'doctor' | 'tests' | 'consult' | 'decision' | 'approval' | 'bed' | 'left'; label: string; status: ErStatus;
  at: string | null; who: string | null; detail: string | null; minutes: number | null; targetMinutes: number | null; tone: ErTone | null;
}
export type ErWaitId = 'triage' | 'doctor' | 'tests' | 'consult' | 'decision' | 'boarding';
export interface ErWait { id: ErWaitId; label: string; since: string; minutes: number; targetMinutes: number | null; tone: ErTone | null; }
export interface ErPatient {
  assessmentNo: number; mrn: string; name: string | null; ageYears: number | null; sex: string | null; complaint: string | null; erBed: string | null; level: number | null;
  doctorId: number; doctor: string | null; arrivedOn: string; stayMinutes: number; outcome: 'in-er' | 'ward' | 'or' | 'admitted' | 'discharged' | 'unseen'; admitted: boolean;
  clinic: string | null; admittingDoctor: string | null; company: string | null; wait: ErWait | null; steps: ErStep[];
  surgery: { what: string | null; surgeon: string | null } | null; orJourney: { reservationId: number; doctorId: number; doctor: string | null } | null;
}
export interface ErBoard {
  readAt: string; refreshSeconds: number; maxHours: number;
  targets: { doctorMinutes: Record<string, number>; triageMinutes: number; resultsMinutes: number; consultMinutes: number; boardingMinutes: number };
  unseen: { count: number; overTarget: number; longestMinutes: number | null }; patients: ErPatient[];
}
export interface ErJourney {
  readAt: string; patient: ErPatient;
  consults: { doctor: string | null; clinic: string | null; askedOn: string; answeredOn: string | null; pending: boolean; minutes: number | null }[];
}

export type ErKpiId = 'arrivals' | 'admitted' | 'triage-time' | 'doctor-time' | 'seen-in-target' | 'boarding' | 'stay-admitted' | 'stay-home' | 'unseen' | 'returns'
  | 'consult-time' | 'approval-time';
export interface ErKpi { id: ErKpiId; unit: 'count' | 'percent' | 'minutes'; value: number | null; count: number; cases: number; missing: number; pending: number; }
export interface ErKpiGroup { id: number; name: string; kpis: ErKpi[]; }
export interface ErKpiView {
  from: string; to: string; generatedAt: string; stepSize: 'day' | 'week';
  settings: { returnHours: number; minimumCases: number; doctorMinutes: Record<string, number>; targets: Partial<Record<ErKpiId, number>> };
  kpis: ErKpi[]; trend: { from: string; to: string; kpis: ErKpi[] }[]; hours: ErKpiGroup[]; weekdays: ErKpiGroup[]; levels: ErKpiGroup[]; clinics: ErKpiGroup[];
  insurers: ErKpiGroup[]; consults: ErKpiGroup[]; clinicOptions: { id: number; name: string }[];
}

export interface ErDoctorRow { doctorId: number; doctor: string | null; inEr: number; kpis: ErKpi[]; }
export interface ErDoctorList { from: string; to: string; readAt: string; minimumCases: number; doctors: ErDoctorRow[]; all: { inEr: number; kpis: ErKpi[] }; }

/** The steps an ER doctor's period can be narrowed to (/api/er/patients). */
export type ErPeriodStep = 'arrived' | 'seen' | 'admitted' | 'ward' | 'or' | 'home' | 'unseen';
export interface ErPeriodPatients {
  from: string; to: string; readAt: string; page: number; pageSize: number; total: number; patients: ErPatient[];
  /** The department's only: the doctors on the period's visits. */
  doctors: { doctorId: number; name: string | null }[] | null;
  counts: { arrived: number; inEr: number; seen: number; admitted: number; ward: number; or: number; home: number; unseen: number; surgery: number };
}
