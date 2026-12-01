import { PushCampaignLabelKey, PushCampaignLabels } from './labels';
import { CampaignResults, RecipientResult, RecipientStatus } from './models';

/** Skip reasons of the delivery report and their labels. */
export const SKIP_REASON_LABELS: Record<string, PushCampaignLabelKey> = {
  optedOut: 'reasonOptedOut',
  notOptedIn: 'reasonNotOptedIn',
  noDevice: 'reasonNoDevice',
  noLanguage: 'reasonNoLanguage',
  weeklyCap: 'reasonWeeklyCap',
  tenantCap: 'reasonTenantCap',
};

/** The provider's error categories (failed people). Others are shown as the server names them. */
export const FAILURE_REASON_LABELS: Record<string, PushCampaignLabelKey> = {
  tokenNotRegistered: 'failTokenNotRegistered',
  invalidToken: 'failInvalidToken',
  rateLimited: 'failRateLimited',
  providerUnavailable: 'failProviderUnavailable',
  providerRejected: 'failProviderRejected',
  authenticationFailed: 'failAuthenticationFailed',
  timeout: 'failTimeout',
  notSupported: 'failNotSupported',
  unknown: 'failUnknown',
};

/** People statuses, in the order the report's filter shows them, and their labels. */
export const RECIPIENT_STATUS_LABELS: Record<RecipientStatus, PushCampaignLabelKey> = {
  sent: 'recipientSent',
  delivered: 'recipientDelivered',
  opened: 'recipientOpened',
  failed: 'recipientFailed',
  skipped: 'recipientSkipped',
};

/** How often a sending campaign's report is fetched again. */
export const REPORT_REFRESH_MS = 5000;

/** `part` as a percentage of `whole`, one decimal (null when `whole` is 0). */
export function percentOf(part: number, whole: number): number | null {
  return whole > 0 ? Math.round((part / whole) * 1000) / 10 : null;
}

export interface FunnelStep {
  key: 'targeted' | 'sent' | 'delivered' | 'opened';
  count: number;
  /** % of sent (null for targeted, or when nothing was sent). */
  percentOfSent: number | null;
  /** Bar width, 0–100, relative to the largest step. */
  width: number;
}

/** Targeted → Sent → Delivered → Opened, with % of sent. */
export function funnel(totals: CampaignResults['totals']): FunnelStep[] {
  const steps: Pick<FunnelStep, 'key' | 'count'>[] = [
    { key: 'targeted', count: totals.targeted },
    { key: 'sent', count: totals.sent },
    { key: 'delivered', count: totals.delivered },
    { key: 'opened', count: totals.opened },
  ];
  const largest = Math.max(1, ...steps.map((step) => step.count));
  return steps.map((step) => ({
    ...step,
    percentOfSent: step.key === 'targeted' ? null : percentOf(step.count, totals.sent),
    width: Math.round((step.count / largest) * 100),
  }));
}

/** A funnel step's per cent of sent, preferring the server's rates. */
export function funnelStepRate(step: FunnelStep, totals: CampaignResults['totals']): number | null {
  if (step.key === 'delivered') return totals.deliveredRate ?? step.percentOfSent;
  if (step.key === 'opened') return totals.openedRate ?? step.percentOfSent;
  return step.percentOfSent;
}

/** Whether the report is still moving (sending, or planned and partly held by quiet hours), so it should refresh. */
export function isReportLive(report: CampaignResults | null | undefined): boolean {
  return !!report && (report.status === 'sending' || !!report.progress);
}

export function skipReasonLabel(reason: string, labels: PushCampaignLabels): string {
  const key = SKIP_REASON_LABELS[reason];
  return key ? labels[key] : reason;
}

export function failureReasonLabel(reason: string, labels: PushCampaignLabels): string {
  const key = FAILURE_REASON_LABELS[reason];
  return key ? labels[key] : reason;
}

export function recipientStatusLabel(status: RecipientStatus, labels: PushCampaignLabels): string {
  return labels[RECIPIENT_STATUS_LABELS[status]] ?? status;
}

/** A person's reason column: the skip reason or the failure category, in words. */
export function recipientReasonLabel(row: RecipientResult, labels: PushCampaignLabels): string {
  if (!row.reason) return labels.dash;
  return row.status === 'skipped' ? skipReasonLabel(row.reason, labels) : failureReasonLabel(row.reason, labels);
}
