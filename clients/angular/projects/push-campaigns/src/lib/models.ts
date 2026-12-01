/**
 * Shapes of the HTTP API (docs/http-api.md). JSON is camelCase; times are ISO 8601 UTC strings.
 */

export type PushSenderKind = 'platform' | 'tenant';
export type PushDeviceKind = 'android' | 'ios' | 'browser';
export type CampaignStatus = 'draft' | 'scheduled' | 'sending' | 'sent' | 'cancelled';
export type DimensionType = 'multiSelect' | 'choice' | 'daysAgo' | 'language' | 'device';

/** `GET /config`. */
export interface PushEditorConfig {
  sender: PushSenderKind;
  /** IANA time zone the schedule and quiet hours are in, e.g. "Asia/Kolkata". */
  timeZone: string;
  /** `HH:mm` in the time zone; may cross midnight. Null or empty values mean no quiet hours. */
  quietHours: { from: string; to: string } | null;
  weeklyCap: number;
  defaultLanguage: string;
  languages: PushLanguage[];
  text: { titleMax: number; bodyMax: number };
  image: { maxBytes: number; aspectRatio: string };
  devices: PushDeviceKind[];
  dimensions: PushDimension[];
  links: PushLinkOption[];
}

export interface PushLanguage {
  /** BCP 47 tag, e.g. `en`, `ta`, `ar`, `zh-Hans`. */
  code: string;
  /** Native name, e.g. `தமிழ்`, `العربية`, `中文`. */
  name: string;
  /** Writing direction, `Ltr` or `Rtl` (any case). Missing: worked out from the tag (ar, fa, he, ur are right to left). */
  direction?: string | null;
}

export interface PushDimension {
  key: string;
  label: string;
  type: DimensionType;
}

export interface PushLinkOption {
  key: string;
  label: string;
  path: string;
}

/** `GET /dimensions/{key}/options`. */
export interface PushOption {
  value: string;
  label: string;
}

export type ConditionOperator = 'in' | 'notIn' | 'eq' | 'withinDays' | 'olderThanDays';

export interface AudienceCondition {
  key: string;
  op: ConditionOperator;
  values?: string[];
  days?: number;
}

export interface CampaignAudience {
  devices: PushDeviceKind[];
  conditions: AudienceCondition[];
}

export interface CampaignContent {
  language: string;
  title: string;
  body: string;
  imageUrl: string | null;
  /**
   * Picture for phones in dark mode (optional; falls back to `imageUrl`). Not in docs/http-api.md yet: see the
   * README's "Contract notes".
   */
  imageUrlDark?: string | null;
  /** A configured link key or an https address. */
  link: string | null;
}

/** `GET /campaigns/{id}`. */
export interface Campaign {
  id: string;
  name: string;
  status: CampaignStatus;
  content: CampaignContent[];
  audience: CampaignAudience;
  scheduledAtUtc: string | null;
  festival: string | null;
  sentAtUtc?: string | null;
}

/** Body of `POST /campaigns` and `PUT /campaigns/{id}`. */
export interface CampaignRequest {
  name: string;
  content: CampaignContent[];
  audience: CampaignAudience;
  festival: string | null;
}

/** Body of `POST /campaigns/{id}/schedule`. Null means now (quiet hours still apply). */
export interface ScheduleRequest {
  sendAtUtc: string | null;
}

/** A row of `GET /campaigns`. */
export interface CampaignListItem {
  id: string;
  name: string;
  status: CampaignStatus;
  scheduledAtUtc: string | null;
  sentAtUtc: string | null;
  audienceCount: number | null;
  sent: number;
  opened: number;
}

/** Page envelope (assumed; see the README's "Contract notes"). */
export interface PushPage<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

/** Body of `POST /audience/count`. */
export interface AudienceCountRequest {
  conditions: AudienceCondition[];
  devices: PushDeviceKind[];
}

/** Result of `POST /audience/count`. */
export interface AudienceCount {
  people: number;
  devices: number;
  skippedOptedOut: number;
  skippedCap: number;
}

/** Result of `POST /campaigns/{id}/test`. */
export interface TestSendResult {
  devices: number;
  sent: number;
  failed: number;
}

/** Result of `POST /images`. */
export interface ImageUploadResult {
  url: string;
}

/** `GET /festivals?year=`. */
export interface Festival {
  key: string;
  name: string;
  /** `YYYY-MM-DD`. */
  date: string;
  states: string[];
  dateConfirmed: boolean;
}

/** Counts for one slice of the delivery report (assumed names; see the README's "Contract notes"). */
export interface DeliveryCounts {
  sent: number;
  /** Confirmed by the push service or the device. iPhone delivery is only known when the phone reports it. */
  delivered: number;
  opened: number;
  failed: number;
}

export type SkipReason =
  | 'optedOut'
  | 'notOptedIn'
  | 'noDevice'
  | 'quietHours'
  | 'weeklyCap'
  | 'tenantCap'
  | 'noLanguageText';

/** `GET /campaigns/{id}/results`: the delivery report. */
export interface CampaignResults {
  status: CampaignStatus;
  /** While sending: how many of the planned pushes have gone. Null once done. */
  progress: { done: number; total: number } | null;
  /** Targeted = everyone the audience matched; sent, delivered and opened follow; skipped and failed on the side. */
  totals: DeliveryCounts & { targeted: number; skipped: number; actions?: number | null };
  skippedByReason: { reason: SkipReason | string; count: number }[];
  /** Provider error reasons, e.g. "Not registered", "Message too big". */
  failedByReason: { reason: string; count: number }[];
  byLanguage: (DeliveryCounts & { language: string })[];
  byDevice: (DeliveryCounts & { device: PushDeviceKind })[];
  /** `date` = `YYYY-MM-DD` in the configured time zone. */
  byDay: (DeliveryCounts & { date: string })[];
  /** `hourUtc` = start of the hour, ISO 8601 UTC. */
  byHour: (DeliveryCounts & { hourUtc: string })[];
}

export type RecipientStatus = 'sent' | 'delivered' | 'opened' | 'failed' | 'skipped';

/**
 * A row of `GET /campaigns/{id}/results?details=true&status=&page=`. People by name or the product's reference only;
 * never device tokens.
 */
export interface RecipientResult {
  name: string | null;
  reference: string | null;
  status: RecipientStatus;
  /** Skip reason or provider error. */
  reason?: string | null;
  device?: PushDeviceKind | null;
  language?: string | null;
  atUtc: string | null;
}

/** RFC 9457 problem details, with `errors` per field for validation. */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  errors?: Record<string, string[]>;
}
