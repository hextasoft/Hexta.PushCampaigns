import { httpResource } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  linkedSignal,
  signal,
} from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  type FunnelStep,
  RECIPIENT_STATUS_LABELS,
  REPORT_REFRESH_MS,
  failureReasonLabel,
  funnel,
  funnelStepRate,
  isReportLive,
  percentOf,
  recipientReasonLabel,
  recipientStatusLabel,
  skipReasonLabel,
} from '@hexta/push-campaigns-core';
import { firstValueFrom } from 'rxjs';
import { PushCampaignsApi } from '../api';
import { PushConfigStore } from '../config-store';
import { utcToZoned } from '../logic/time-zone';
import { Campaign, CampaignResults, DeliveryCounts, PushPage, RecipientResult, RecipientStatus } from '../models';
import { PushCampaignsSettings } from '../options';
import { HpcPaginationComponent } from '../ui/pagination';
import { HPC_BASE_STYLES } from '../ui/styles';
import { HpcTabOption, HpcTabsComponent } from '../ui/tabs';
import { REPORT_STYLES } from './campaign-results.styles';

// The report logic is shared with the React library (@hexta/push-campaigns-core); re-exported here as before.
export { REPORT_REFRESH_MS, funnel, percentOf, type FunnelStep };

/**
 * The delivery report: funnel, skipped and failed with reasons, by language, device and time, and the people (paged,
 * filtered by status, CSV download). A sending campaign refreshes every few seconds until done.
 */
@Component({
  selector: 'hpc-campaign-results-page',
  imports: [RouterLink, NgTemplateOutlet, HpcPaginationComponent, HpcTabsComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './campaign-results.page.html',
  styles: [HPC_BASE_STYLES, REPORT_STYLES],
})
export class CampaignResultsPage {
  protected readonly settings = inject(PushCampaignsSettings);
  protected readonly store = inject(PushConfigStore);
  private readonly api = inject(PushCampaignsApi);
  private readonly route = inject(ActivatedRoute);
  protected readonly labels = this.settings.labels;

  /** From the route (`:id/results`). */
  readonly id = input<string | undefined>(undefined);
  private readonly campaignId = computed(() => this.id() ?? this.route.snapshot.paramMap.get('id') ?? '');

  /** From `:id/results` back to the list (two URL segments up). */
  protected readonly backLink = computed(() => ['../..']);

  protected readonly campaign = httpResource<Campaign>(() =>
    this.campaignId() ? this.api.read(this.api.campaignUrl(this.campaignId())) : undefined,
  );
  protected readonly results = httpResource<CampaignResults>(() =>
    this.campaignId() ? this.api.read(this.api.resultsUrl(this.campaignId())) : undefined,
  );
  /** Last good report, kept on screen while a refresh loads. */
  protected readonly report = linkedSignal<CampaignResults | null, CampaignResults | null>({
    source: () => (this.results.hasValue() ? (this.results.value() ?? null) : null),
    computation: (next, previous) => next ?? previous?.value ?? null,
  });
  protected readonly sending = computed(() => isReportLive(this.report()));

  protected readonly funnelSteps = computed(() => {
    const report = this.report();
    return report ? funnel(report.totals) : [];
  });

  protected readonly overTimeView = signal<'day' | 'hour'>('day');
  protected readonly overTimeTabs = computed<HpcTabOption<'day' | 'hour'>[]>(() => [
    { value: 'day', label: this.labels.byDay },
    { value: 'hour', label: this.labels.byHour },
  ]);

  protected readonly languageRows = computed(() =>
    (this.report()?.byLanguage ?? []).map((row) => ({
      name: this.store.languageName(row.language),
      lang: row.language as string | null,
      counts: row as DeliveryCounts,
    })),
  );
  protected readonly deviceRows = computed(() =>
    (this.report()?.byDevice ?? []).map((row) => ({
      name: this.store.deviceName(row.device),
      lang: null as string | null,
      counts: row as DeliveryCounts,
    })),
  );
  protected readonly timeRows = computed(() => {
    const report = this.report();
    if (!report) return [];
    if (this.overTimeView() === 'day') {
      return (report.byDay ?? []).map((row) => ({ name: this.settings.calendarDate(row.date), counts: row as DeliveryCounts }));
    }
    const zone = this.store.timeZone();
    return (report.byHour ?? []).map((row) => {
      const zoned = utcToZoned(row.hourUtc, zone);
      return { name: `${this.settings.calendarDate(zoned.date)} ${zoned.time}`, counts: row as DeliveryCounts };
    });
  });
  protected readonly timeMax = computed(() => Math.max(1, ...this.timeRows().map((row) => row.counts.sent)));

  // People
  protected readonly statusFilter = signal<RecipientStatus | 'all'>('all');
  protected readonly statusTabs = computed<HpcTabOption<RecipientStatus | 'all'>[]>(() => [
    { value: 'all', label: this.labels.recipientsAll },
    ...(Object.keys(RECIPIENT_STATUS_LABELS) as RecipientStatus[]).map((value) => ({
      value,
      label: recipientStatusLabel(value, this.labels),
    })),
  ]);
  protected readonly detailsPage = linkedSignal({ source: this.statusFilter, computation: () => 1 });
  protected readonly details = httpResource<PushPage<RecipientResult>>(() => {
    if (!this.campaignId()) return undefined;
    const params: Record<string, string | number | boolean> = { details: true, page: this.detailsPage() };
    if (this.statusFilter() !== 'all') params['status'] = this.statusFilter();
    return this.api.read(this.api.resultsUrl(this.campaignId()), params);
  });
  protected readonly detailRows = computed(() => (this.details.hasValue() ? (this.details.value()?.items ?? []) : []));
  protected readonly detailsTotal = computed(() => (this.details.hasValue() ? (this.details.value()?.total ?? 0) : 0));
  protected readonly detailsPageSize = computed(() =>
    this.details.hasValue() ? (this.details.value()?.pageSize ?? 50) || 50 : 50,
  );

  protected readonly downloading = signal(false);
  protected readonly downloadError = signal(false);

  constructor() {
    // While sending, fetch the report again every few seconds; stop when done or when the page closes.
    let timer: ReturnType<typeof setTimeout> | null = null;
    effect(() => {
      const sending = this.sending();
      const loading = this.results.isLoading();
      if (timer) clearTimeout(timer);
      timer = null;
      if (sending && !loading) {
        timer = setTimeout(() => {
          this.results.reload();
          this.details.reload();
        }, REPORT_REFRESH_MS);
      }
    });
    inject(DestroyRef).onDestroy(() => {
      if (timer) clearTimeout(timer);
    });
  }

  protected percent(part: number, whole: number): string {
    const value = percentOf(part, whole);
    return value === null ? this.labels.dash : `${this.settings.number(value)}%`;
  }

  protected stepLabel(key: FunnelStep['key']): string {
    return {
      targeted: this.labels.funnelTargeted,
      sent: this.labels.funnelSent,
      delivered: this.labels.funnelDelivered,
      opened: this.labels.funnelOpened,
    }[key];
  }

  protected reasonLabel(reason: string): string {
    return skipReasonLabel(reason, this.labels);
  }

  /** A funnel step's per cent of sent, preferring the server's rates. */
  protected stepRate(step: FunnelStep, report: CampaignResults): number | null {
    return funnelStepRate(step, report.totals);
  }

  protected failureLabel(reason: string): string {
    return failureReasonLabel(reason, this.labels);
  }

  /** A rate from the server (per cent of sent), or worked out when an older server sends none. */
  protected rate(server: number | null | undefined, part: number, whole: number): string {
    const value = server ?? percentOf(part, whole);
    return value === null || value === undefined ? this.labels.dash : `${this.settings.number(value)}%`;
  }

  /** When a waiting campaign continues: the report's `nextAtUtc`, else the campaign's `notBeforeUtc`. */
  protected heldUntil(report: CampaignResults): string | null {
    return report.nextAtUtc ?? (this.campaign.hasValue() ? (this.campaign.value()?.notBeforeUtc ?? null) : null);
  }

  protected statusLabel(status: RecipientStatus): string {
    return recipientStatusLabel(status, this.labels);
  }

  protected rowReason(row: RecipientResult): string {
    return recipientReasonLabel(row, this.labels);
  }

  protected async downloadCsv(): Promise<void> {
    this.downloading.set(true);
    this.downloadError.set(false);
    try {
      const blob = await firstValueFrom(this.api.downloadResultsCsv(this.campaignId()));
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = `campaign-${this.campaignId()}-results.csv`;
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch {
      this.downloadError.set(true);
    } finally {
      this.downloading.set(false);
    }
  }
}
