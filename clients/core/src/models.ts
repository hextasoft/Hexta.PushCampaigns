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
  /** Per-shop weekly limit for tenant campaigns, null when there is none. */
  weeklyCapPerTenant?: number | null;
  defaultLanguage: string;
  languages: PushLanguage[];
  text: { titleMax: number; bodyMax: number };
  image: PushImageConfig;
  devices: PushDeviceKind[];
  dimensions: PushDimension[];
  links: PushLinkOption[];
  /** Words the server fills in per person, with their fallbacks. */
  personalisation?: { token: string; fallback: string; fallbacks?: Record<string, string> }[];
  /** Scheduling more people than this needs `"confirm": true` (the server answers 409 until then). */
  confirmAudienceAbove?: number;
  /** Whether festival ideas are available. */
  festivals?: boolean;
}

/** `GET /config` → `image`. */
export interface PushImageConfig {
  /** Largest picture that is kept (after processing). */
  maxBytes: number;
  aspectRatio: string;
  /** Largest upload the server accepts (larger than `maxBytes` when the server resizes pictures). */
  maxUploadBytes?: number;
  recommendedWidth?: number;
  recommendedHeight?: number;
  types?: string[];
  /** False when the server has no picture store: only https addresses can be used. */
  upload?: boolean;
  /** True when the server resizes and crops uploads itself. */
  processed?: boolean;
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
  /** Picture address. Responses fill it from `imageKey`; send it only for an https address without a key. */
  imageUrl: string | null;
  /** The picture store's key from `POST /images` (preferred: the address is made when the campaign goes out). */
  imageKey?: string | null;
  /** Picture for phones in dark mode (optional; falls back to the light one). */
  imageUrlDark?: string | null;
  imageKeyDark?: string | null;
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
  /** When some people wait (quiet hours, or another try): when it continues. */
  notBeforeUtc?: string | null;
  createdAtUtc?: string | null;
  createdBy?: string | null;
  scheduledBy?: string | null;
  /** People matched when it went out (for "n of N"). */
  targeted?: number | null;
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
  /** Needed when the audience is larger than `confirmAudienceAbove`. */
  confirm?: boolean;
}

/** Extra fields of the 409 problem from `POST /campaigns/{id}/schedule` when a large audience must be confirmed. */
export interface ConfirmationNeeded {
  confirmationNeeded: true;
  people: number;
  devices: number;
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
  delivered?: number;
  opened: number;
}

/** Page envelope. `page` starts at 1. */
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
  /** Why nothing could be sent, when that happened. */
  error?: string | null;
}

/** Result of `POST /images`. */
export interface ImageUploadResult {
  /** Store key to save on the campaign (`imageKey` / `imageKeyDark`). */
  key: string;
  /** Address for the preview. */
  url: string;
  width?: number;
  height?: number;
  bytes?: number;
  contentType?: string;
  theme?: 'light' | 'dark';
  /** For example a shape other than 2:1 when the server does not enforce it. */
  warnings?: string[];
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

/** Counts for one slice of the delivery report. */
export interface DeliveryCounts {
  /** Accepted by Firebase, Apple or the browser push service. */
  sent: number;
  /** The device reported it (opening counts as delivered). Best effort on iPhones and browsers. */
  delivered: number;
  opened: number;
  failed: number;
  /** Per cent of sent; null when nothing was sent. */
  deliveredRate?: number | null;
  openedRate?: number | null;
}

export type SkipReason =
  | 'optedOut'
  | 'notOptedIn'
  | 'noDevice'
  | 'noLanguage'
  | 'weeklyCap'
  | 'tenantCap';

/** Where a campaign is: `waiting` means it goes on at `nextAtUtc` for people in their quiet hours or tried again. */
export type ReportState = 'draft' | 'queued' | 'sending' | 'waiting' | 'done' | 'cancelled';

/** `GET /campaigns/{id}/results`: the delivery report. */
export interface CampaignResults {
  status: CampaignStatus;
  /** While scheduled or sending, once the audience was planned: people done of planned. Null otherwise. */
  progress: { done: number; total: number } | null;
  state?: ReportState;
  /** With `state: 'waiting'`: when sending continues. */
  nextAtUtc?: string | null;
  /** True after the keep period: only the totals are left. */
  archived?: boolean;
  /** Targeted = everyone the audience matched; sent, delivered and opened follow; skipped and failed on the side. */
  totals: DeliveryCounts & {
    targeted: number;
    skipped: number;
    actions?: number | null;
    actionsByName?: Record<string, number>;
  };
  skippedByReason: { reason: SkipReason | string; count: number }[];
  /** The provider's error categories, e.g. `tokenNotRegistered`, `rateLimited`. */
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
  devices?: PushDeviceKind[];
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

/** The keys of a browser's push subscription, as `PUT /devices` and `DELETE /devices` take them. */
export interface WebPushSubscriptionKeys {
  endpoint: string;
  p256dh: string;
  auth: string;
}

/** Body of `PUT /devices` (called by apps and browsers, not the editor). Browsers send `subscription`, apps `token`. */
export interface DeviceRegistration {
  token?: string;
  platform: PushDeviceKind;
  /** BCP 47 tag, e.g. `ta-IN`. Left out: the server keeps the stored one; `null` or `""`: cleared. */
  language?: string | null;
  /** IANA id, e.g. `Asia/Kolkata`; unknown ones are ignored by the server. Left out: kept; `null` or `""`: cleared. */
  timeZone?: string | null;
  subscription?: WebPushSubscriptionKeys;
}

/** Body of `DELETE /devices`: only the caller's own device. */
export type DeviceRemoval = { token: string } | { subscription: WebPushSubscriptionKeys };

/** `GET /preferences`; `PUT /preferences` changes only the fields sent (null clears). */
export interface PushPreferences {
  offers: boolean;
  language: string | null;
  timeZone: string | null;
}

/** Body of `POST /opened` and `POST /delivered`: the signed token from the push. */
export interface PushReceipt {
  campaignId?: string;
  openToken: string;
}
