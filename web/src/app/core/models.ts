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

/** One page of doctors; total is how many match the search in all. */
export interface DoctorList { from: string; to: string; doctors: DoctorRow[]; total: number; page: number; pageSize: number; }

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

export interface AttentionSection { items: AttentionItem[]; critical: number; high: number; normal: number; }

/** The dashboard header; each section has its own request (dashboard/attention, /recovery, /surgeries, /disruptions, /or-time). */
export interface DashboardHeader {
  doctor: { doctorId: number; name: string };
  from: string;
  to: string;
  generatedAt: string;
  settings: DashboardSettings;
}

// ── Patient list (issue #3) ──

export type StageStatus = 'done' | 'pending' | 'missing';

export interface StageMarker {
  id: string;
  label: string;
  status: StageStatus;
  when: string | null;
  who: string | null;
  detail: string | null;
  /** Something that stops the patient going ahead as planned (unfit, rejected by the insurer). */
  warning?: string | null;
}

export interface PatientRow {
  reservationId: number;
  admissionRequestNo: number;
  admissionNo: number;
  patientId: number;
  patientName: string | null;
  mrn: string | null;
  ageYears: number | null;
  sex: string | null;
  procedures: string | null;
  theatre: string | null;
  orDate: string | null;
  orTime: string | null;
  priority: string | null;
  emergency: boolean;
  stages: StageMarker[];
  waitingStep: string | null;
  waitText: string | null;
  waitHours: number | null;
  waitWarning: boolean;
  currentStage: string | null;
  /** A cancelled reservation: only listed under the Planned tile's cancelled part. */
  cancelled: boolean;
  /** As the journey header shows them; filled for the rows on the page. */
  details: PatientDetails | null;
}

export interface PatientDetails {
  diagnosis: string | null;
  ward: string | null;
  bed: string | null;
  surgeon: string | null;
  anaesthetist: string | null;
  asa: string | null;
  allergies: string | null;
  surgeryStart: string | null;
  surgeryEnd: string | null;
}

export interface PatientList {
  doctor: { doctorId: number; name: string };
  from: string;
  to: string;
  tab: string;
  generatedAt: string;
  settings: { waitThresholdHours: Record<string, number> };
  theatres: string[];
  patients: PatientRow[];
  /** All patients that match, across the pages. */
  total: number;
  page: number;
  pageSize: number;
  /** The journey funnel over every matching patient (only when asked with openFirst). */
  milestones?: JourneyMilestone[] | null;
  /** The order of the rows: in-progress journeys first (every row built), or surgery date (the quick first list). */
  order?: 'open-first' | 'date' | null;
  /** The period's cancelled surgeries (the counts-only answer; not in total). */
  cancelled?: number | null;
}

/** One tile of the dashboard's journey funnel: of the period's patients, how many reached the milestone, wait at it, are held up at it. */
export interface JourneyMilestone {
  id: string;
  label: string;
  /** The OR flow step to filter the list by; null for Planned (everyone). */
  stage: string | null;
  reached: number;
  waiting: number;
  held: number;
  total: number;
  hint: string;
  /** On the Planned tile: the patients split by where their surgery stands. */
  phases?: JourneyPhase[] | null;
}

/** A part of the Planned tile; its id filters the list (upcoming, overdue, ongoing, completed). */
export interface JourneyPhase {
  id: string;
  label: string;
  count: number;
  hint: string;
}

// ── Detailed journey (issue #4) ──

export interface JourneyHeader {
  reservationId: number;
  admissionRequestNo: number;
  admissionNo: number;
  patientId: number;
  patientName: string | null;
  mrn: string | null;
  ageYears: number | null;
  sex: string | null;
  admissionNumber: string | null;
  ward: string | null;
  bed: string | null;
  diagnosis: string | null;
  procedures: string | null;
  theatre: string | null;
  orDate: string | null;
  primarySurgeon: string | null;
  anaesthetist: string | null;
  asa: string | null;
  priority: string | null;
  allergies: string | null;
  surgeryStart: string | null;
  surgeryEnd: string | null;
}

export interface ComparisonRow {
  kind: 'lab' | 'vital';
  key: string;
  label: string;
  unit: string | null;
  preValue: string | null;
  preAt: string | null;
  postValue: string | null;
  postAt: string | null;
  change: string | null;
  direction: 'up' | 'down' | 'flat' | null;
  highlight: boolean;
  detail: string | null;
}

/** tone 'warn': the value needs a look (such as a surgery over its standard OR time). */
export interface JourneyField { label: string; value: string | null; tone?: 'warn' | null; }
export interface JourneySection {
  title: string;
  fields: JourneyField[];
  rows?: Record<string, string | null>[] | null;
}

/** One timed event inside a step. Planned: a time set ahead, not something that happened. Note: something to look at. */
export interface JourneyEvent {
  at: string;
  label: string;
  who: string | null;
  planned: boolean;
  note: string | null;
  /** The title of the step's section that holds the event's detail: the timeline scrolls to it. */
  section: string | null;
}

export interface JourneyStep {
  id: string;
  number: number;
  title: string;
  /** done, pending (started, waiting on something) or missing (nothing in HIS). */
  status: StageStatus;
  when: string | null;
  who: string | null;
  what: string | null;
  missingMessage: string | null;
  sections: JourneySection[];
  /** Something that stops the patient going ahead as planned (unfit, rejected approval, times out of order). */
  warning?: string | null;
  /** A step after the OR flow (post-op vitals and labs). */
  afterSurgery?: boolean;
  /** What happened inside the step, earliest first: drawn as the step's own timeline. */
  events?: JourneyEvent[];
}

export interface Journey {
  header: JourneyHeader;
  comparison: ComparisonRow[];
  steps: JourneyStep[];
  generatedAt: string;
  settings: { comparisonLabCodes: string[] };
}

/** Missed opportunities: surgery the doctor asked for that never happened, where each stopped, and the contacts with the patient. */
export interface MissedContact { at: string; type: string; coordinator: string | null; responded: boolean; feedback: string | null; notes: string | null; }
export interface MissedContactSummary {
  status: 'none' | 'no-response' | 'responded'; count: number; last: string | null; lastType: string | null; lastBy: string | null; feedback: string | null;
}
export interface MissedCase {
  admissionRequestNo: number; requestDate: string; daysSince: number; patientId: number; mrn: string; patientName: string | null;
  ageYears: number | null; sex: string | null; mobile: string | null; diagnosis: string | null; procedures: string | null;
  requestingDoctor: string | null; emergency: boolean; payer: 'insurance' | 'cash'; insurer: string | null; approval: string | null;
  stage: string; detail: string; stoppedOn: string | null; reservationId: number | null; admissionNo: number;
  contact: MissedContactSummary; contacts: MissedContact[];
  /** The request's journey graph, the step it stopped at in red. */
  journey: StageMarker[];
}
export interface MissedStage { id: string; label: string; hint: string; count: number; }
/** One doctor's missed opportunities in counts (stages: stage id → count). */
export interface MissedDoctorCounts {
  doctorId: number; doctorName: string; specialty: string | null; total: number; stages: Record<string, number>;
  notContacted: number; noResponse: number; responded: number; emergency: number;
}
/** Every doctor's missed opportunities, as each doctor's own page counts them. */
export interface MissedByDoctor {
  generatedAt: string; from: string; to: string; settings: { staleDays: number; lookbackDays: number }; requests: number;
  stages: MissedStage[]; contacted: Record<'none' | 'no-response' | 'responded', number>; doctors: MissedDoctorCounts[]; capped: boolean;
}
export interface MissedOpportunities {
  doctor: { doctorId: number; name: string }; generatedAt: string; from: string; to: string;
  settings: { staleDays: number; lookbackDays: number };
  stages: MissedStage[]; contacted: Record<'none' | 'no-response' | 'responded', number>; cases: MissedCase[];
}

// ── Management: the hospital's OR performance in totals ──
export type KpiId = 'completed' | 'cancelled' | 'overrun' | 'wait' | 'emergency' | 'antibiotic'
  | 'same-day-cancelled' | 'stay' | 'readmission' | 'out-of-hours' | 'report-on-time' | 'infection' | 'blood-loss' | 'hours'
  | 'deaths' | 'against-advice' | 'reach-surgery' | 'pre-assessed' | 'contacted' | 'late-booking' | 'day-case' | 'summary-on-time' | 'anaesthesia-lead';
/** How the surgeries done are split besides theatre, specialty and weekday; each is also a filter. */
export type MixId = 'payer' | 'procedure' | 'surgeon' | 'anaesthesia' | 'asa' | 'insurer' | 'hour' | 'age' | 'gender';
/** excluded: cases the KPI does not judge (antibiotic recorded as not given) or does not count (planned beforehand). pending: follow-up days not over. count of cases: the numbers behind a percentage. missing: cases left out because HIS lacks a time or date. */
export interface Kpi { id: KpiId; unit: 'count' | 'percent' | 'minutes' | 'days' | 'hours' | 'ml'; value: number | null; count: number; cases: number; missing: number; excluded: number; pending: number; }
export interface KpiGroup { id: number; name: string; kpis: Kpi[]; }
export interface ManagementView {
  from: string; to: string; generatedAt: string; stepSize: 'day' | 'week' | 'month';
  settings: { antibioticWindowMinutes: number; followUpDays: number; normalHours: string; weekend: string; reportHours: number; requestDays: number; minimumCases: number; targets: Partial<Record<KpiId, number>> };
  kpis: Kpi[]; trend: { from: string; to: string; kpis: Kpi[] }[]; theatres: KpiGroup[]; specialties: KpiGroup[];
  reasons: { id: string; name: string; count: number }[]; weekdays: KpiGroup[]; mixes: { id: MixId; items: { id: string; name: string; count: number }[] }[]; theatreOptions: { id: number; name: string }[]; specialtyOptions: { id: number; name: string }[];
}
