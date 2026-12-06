/** One doctor in the doctor list, with admission request counts for the chosen period (issue #2). */
export interface DoctorRow {
  doctorId: number;
  doctorName: string;
  doctorTitle: string | null;
  specialty: string | null;
  clinic: string | null;
  admissionRequests: number;
  requested: number;
  admitted: number;
  cancelled: number;
  emergency: number;
  upcomingOperations: number;
}

export interface DoctorList { from: string; to: string; doctors: DoctorRow[]; }

// ── The doctor dashboard (issue #1). Times are local date-times as HIS gives them, without a time zone. ──

export interface DashboardSettings { hewsThreshold: number; lateStartMinutes: number; surgeryWindowHours: number; recoveryHours: number; attentionLookbackDays: number; }

export type AttentionKind = 'labs' | 'readiness' | 'booking' | 'hews';
export type Urgency = 'critical' | 'high' | 'normal';

export interface AttentionItem {
  kind: AttentionKind;
  urgency: Urgency;
  title: string;
  detail: string;
  patientId: number;
  patientName: string | null;
  reservationId: number | null;
  admissionNo: number | null;
  bookingNo: number | null;
  at: string | null;
}

export interface RecoveryPoint { at: string; systolic: number | null; diastolic: number | null; pulse: number | null; temperature: number | null; spo2: number | null; hews: number | null; }

export interface RecoveryPatient {
  reservationId: number;
  admissionNo: number;
  patientId: number;
  patientName: string | null;
  procedures: string | null;
  surgeryEnd: string;
  hoursSinceSurgery: number;
  latestHews: number | null;
  alert: 'above' | 'rising' | null;
  points: RecoveryPoint[];
}

export interface SurgeryCard {
  reservationId: number;
  admissionNo: number;
  patientId: number;
  patientName: string | null;
  procedures: string | null;
  surgeon: string | null;
  theatre: string | null;
  operationDate: string;
  plannedStart: string | null;
  plannedEnd: string | null;
  actualStart: string | null;
  actualEnd: string | null;
  plannedMinutes: number | null;
  actualMinutes: number | null;
  startDelayMinutes: number | null;
  anesthesiaType: string | null;
  asa: string | null;
  bloodLoss: string | null;
  complications: string | null;
  specimens: number;
  histopathology: 'none' | 'no-order' | 'pending' | 'back';
}

export interface ReasonCount { reason: string; cancelled: number; rescheduled: number; total: number; preOp: boolean; }

export interface DisruptionItem {
  kind: 'Cancelled' | 'Rescheduled';
  when: string;
  patientId: number;
  patientName: string | null;
  reservationId: number | null;
  bookingNo: number | null;
  reason: string;
  reasonRecorded: boolean;
  preOp: boolean;
}

export interface DisruptionSection {
  cancelled: number;
  rescheduled: number;
  total: number;
  preOp: number;
  preOpShare: number | null;
  byReason: ReasonCount[];
  items: DisruptionItem[];
  preOpKeywords: string[];
}

export interface OrTimeGroup {
  key: string;
  cases: number;
  timed: number;
  avgPlannedMinutes: number | null;
  avgActualMinutes: number | null;
  avgDifferenceMinutes: number | null;
  startsMeasured: number;
  lateStarts: number;
  avgStartDelayMinutes: number | null;
}

export interface OrTimeSection { overall: OrTimeGroup; bySurgeon: OrTimeGroup[]; byProcedure: OrTimeGroup[]; }

export interface Dashboard {
  doctor: { doctorId: number; name: string };
  from: string;
  to: string;
  generatedAt: string;
  settings: DashboardSettings;
  attention: { items: AttentionItem[]; critical: number; high: number; normal: number };
  recovery: RecoveryPatient[];
  surgeries: SurgeryCard[];
  disruptions: DisruptionSection;
  orTime: OrTimeSection;
}
