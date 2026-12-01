import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, linkedSignal, signal, untracked } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { PushCampaignsApi } from '../api';
import { PushConfigStore } from '../config-store';
import { CampaignListItem, CampaignStatus, PushPage } from '../models';
import { PushCampaignsSettings } from '../options';
import { PushConfirmService } from '../ui/confirm';
import { HpcPaginationComponent } from '../ui/pagination';
import { problemMessages } from '../ui/problem';
import { HPC_BASE_STYLES } from '../ui/styles';
import { HpcTabOption, HpcTabsComponent } from '../ui/tabs';

type StatusTab = CampaignStatus | 'all';

/** Campaigns with status tabs, sent and opened counts, and duplicate / cancel / delete. */
@Component({
  selector: 'hpc-campaign-list-page',
  imports: [RouterLink, HpcTabsComponent, HpcPaginationComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <header class="hpc-page-header">
        <div>
          <h1>{{ labels.listTitle }}</h1>
          <p>{{ settings.sender === 'tenant' ? labels.listSubtitleTenant : labels.listSubtitlePlatform }}</p>
        </div>
        <a class="hpc-btn hpc-btn--primary" routerLink="new">+ {{ labels.listNew }}</a>
      </header>

      <hpc-tabs [options]="tabs()" [(value)]="status" [label]="labels.listStatusTabs" idPrefix="hpc-status" panelId="hpc-list-panel" />

      <div class="status" role="status" aria-live="polite">
        @if (notice(); as message) {
          <p class="hpc-note" [class.hpc-note--success]="message.tone === 'success'" [class.hpc-note--danger]="message.tone === 'danger'">{{ message.text }}</p>
        }
      </div>

      <div id="hpc-list-panel" role="tabpanel" [attr.aria-labelledby]="'hpc-status-' + status()" class="panel">
        @if (campaigns.status() === 'error') {
          <div class="hpc-note hpc-note--danger" role="alert">
            {{ labels.loadFailed }}
            <button type="button" class="hpc-link" (click)="campaigns.reload()">{{ labels.retry }}</button>
          </div>
        } @else if (!campaigns.hasValue()) {
          <p class="hpc-hint">{{ labels.loading }}</p>
        } @else if (rows().length === 0) {
          <div class="empty">
            <p>{{ labels.listEmpty }}</p>
            @if (status() === 'all') {
              <a class="hpc-btn hpc-btn--primary" routerLink="new">{{ labels.listEmptyAction }}</a>
            }
          </div>
        } @else {
          <table class="hpc-table list">
            <thead>
              <tr>
                <th scope="col">{{ labels.colName }}</th>
                <th scope="col">{{ labels.colStatus }}</th>
                <th scope="col">{{ labels.colWhen }}</th>
                <th scope="col" class="num">{{ labels.colAudience }}</th>
                <th scope="col" class="num">{{ labels.colSent }}</th>
                <th scope="col" class="num">{{ labels.colOpened }}</th>
                <th scope="col"><span class="hpc-sr-only">{{ labels.colActions }}</span></th>
              </tr>
            </thead>
            <tbody>
              @for (campaign of rows(); track campaign.id) {
                <tr>
                  <td class="name" [attr.data-label]="labels.colName">
                    <a class="hpc-link" [routerLink]="primaryLink(campaign)">{{ campaign.name }}</a>
                  </td>
                  <td [attr.data-label]="labels.colStatus">
                    <span class="hpc-badge hpc-badge--{{ campaign.status }}">{{ store.statusName(campaign.status) }}</span>
                  </td>
                  <td [attr.data-label]="labels.colWhen">{{ when(campaign) }}</td>
                  <td class="num" [attr.data-label]="labels.colAudience">{{ settings.number(campaign.audienceCount) }}</td>
                  <td class="num" [attr.data-label]="labels.colSent">{{ hasSent(campaign) ? settings.number(campaign.sent) : labels.dash }}</td>
                  <td class="num" [attr.data-label]="labels.colOpened">{{ opened(campaign) }}</td>
                  <td class="acts">
                    <div class="row-actions" role="group" [attr.aria-label]="settings.text('actionsFor', { name: campaign.name })">
                      @if (campaign.status === 'draft' || campaign.status === 'scheduled') {
                        <a class="hpc-btn hpc-btn--sm" [routerLink]="[campaign.id]">{{ labels.actionEdit }}</a>
                      }
                      @if (hasSent(campaign)) {
                        <a class="hpc-btn hpc-btn--sm" [routerLink]="[campaign.id, 'results']">{{ labels.actionResults }}</a>
                      }
                      <button type="button" class="hpc-btn hpc-btn--sm" [disabled]="busyId() === campaign.id" (click)="duplicate(campaign)">
                        {{ isPast(campaign) ? labels.actionUseAgain : labels.actionDuplicate }}
                      </button>
                      @if (campaign.status === 'scheduled' || campaign.status === 'sending') {
                        <button type="button" class="hpc-btn hpc-btn--sm" [disabled]="busyId() === campaign.id" (click)="cancel(campaign)">{{ campaign.status === 'sending' || campaign.sent > 0 ? labels.actionCancel : labels.actionCancelScheduled }}</button>
                      }
                      @if (campaign.status === 'draft' || (campaign.status === 'cancelled' && !campaign.sent)) {
                        <button type="button" class="hpc-btn hpc-btn--sm danger" [disabled]="busyId() === campaign.id" (click)="remove(campaign)">{{ labels.actionDelete }}</button>
                      }
                    </div>
                  </td>
                </tr>
              }
            </tbody>
          </table>
          <hpc-pagination [(page)]="page" [pageSize]="pageSize" [total]="total()" />
        }
      </div>
    </div>
  `,
  styles: [
    HPC_BASE_STYLES,
    `
      .page { max-width: 1200px; margin: 0 auto; }
      .panel { margin-top: 12px; background: var(--_surface); border: 1px solid var(--_border); border-radius: var(--_radius); padding: 4px 8px; }
      .status:empty { display: none; }
      .status { margin-top: 12px; }
      .empty { display: flex; flex-direction: column; align-items: center; gap: 12px; padding: 40px 16px; color: var(--_muted); text-align: center; }
      .name { font-weight: 600; max-width: 320px; }
      .row-actions { display: flex; gap: 6px; justify-content: flex-end; flex-wrap: wrap; }
      .danger { color: var(--_danger); }
      @media (max-width: 760px) {
        .list thead { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0, 0, 0, 0); }
        .list, .list tbody, .list tr, .list td { display: block; width: 100%; }
        .list tr { padding: 12px 4px; border-bottom: 1px solid var(--_border); }
        .list td { border: 0; padding: 4px 0; display: flex; justify-content: space-between; gap: 12px; text-align: right; }
        .list td::before { content: attr(data-label); color: var(--_muted); font-weight: 600; font-size: 0.8125rem; text-align: left; }
        .list td.name { max-width: none; font-size: 1rem; }
        .list td.name::before, .list td.acts::before { content: none; }
        .list td.name { justify-content: flex-start; text-align: left; }
        .row-actions { justify-content: flex-start; margin-top: 6px; }
      }
    `,
  ],
})
export class CampaignListPage {
  protected readonly settings = inject(PushCampaignsSettings);
  protected readonly store = inject(PushConfigStore);
  private readonly api = inject(PushCampaignsApi);
  private readonly confirm = inject(PushConfirmService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly labels = this.settings.labels;

  protected readonly pageSize = 20;
  protected readonly status = signal<StatusTab>('all');
  /** Back to page 1 whenever the tab changes. */
  protected readonly page = linkedSignal({ source: this.status, computation: () => 1 });
  protected readonly busyId = signal<string | null>(null);
  protected readonly notice = signal<{ tone: 'success' | 'danger'; text: string } | null>(this.noticeFromNavigation());

  protected readonly tabs = computed<HpcTabOption<StatusTab>[]>(() => [
    { value: 'all', label: this.labels.statusAll },
    { value: 'draft', label: this.labels.statusDraft },
    { value: 'scheduled', label: this.labels.statusScheduled },
    { value: 'sending', label: this.labels.statusSending },
    { value: 'sent', label: this.labels.statusSent },
    { value: 'cancelled', label: this.labels.statusCancelled },
  ]);

  protected readonly campaigns = httpResource<PushPage<CampaignListItem>>(() => ({
    url: this.api.url('/campaigns'),
    headers: this.settings.headers,
    params: this.api.listParams(this.status() === 'all' ? null : (this.status() as CampaignStatus), this.page(), this.pageSize),
  }));
  protected readonly rows = computed(() => (this.campaigns.hasValue() ? (this.campaigns.value()?.items ?? []) : []));
  protected readonly total = computed(() => (this.campaigns.hasValue() ? (this.campaigns.value()?.total ?? 0) : 0));

  protected primaryLink(campaign: CampaignListItem): unknown[] {
    // A scheduled campaign that already reached some people (others held by quiet hours) opens its report too.
    return this.hasSent(campaign) ? [campaign.id, 'results'] : [campaign.id];
  }

  protected hasSent(campaign: CampaignListItem): boolean {
    return campaign.status === 'sent' || campaign.status === 'sending' || campaign.sent > 0;
  }

  protected when(campaign: CampaignListItem): string {
    const time = campaign.sentAtUtc ?? campaign.scheduledAtUtc;
    return this.settings.dateTime(time, this.store.timeZone());
  }

  protected opened(campaign: CampaignListItem): string {
    if (!this.hasSent(campaign)) return this.labels.dash;
    if (!campaign.sent) return this.settings.number(campaign.opened);
    const percent = Math.round((campaign.opened / campaign.sent) * 1000) / 10;
    return this.settings.text('openedRate', {
      count: this.settings.number(campaign.opened),
      percent: this.settings.number(percent),
    });
  }

  /** Sent or cancelled: offered as "Use again" (history). */
  protected isPast(campaign: CampaignListItem): boolean {
    return campaign.status === 'sent' || campaign.status === 'cancelled';
  }

  /** "Duplicate" / "Use again": `POST …/duplicate` copies text, pictures, link and audience into a new draft. */
  protected async duplicate(campaign: CampaignListItem): Promise<void> {
    const past = this.isPast(campaign);
    const ok = await this.confirm.ask({
      title: past ? this.labels.useAgainTitle : this.labels.duplicateTitle,
      message: this.settings.text(past ? 'useAgainMessage' : 'duplicateMessage', { name: campaign.name }),
      confirmLabel: past ? this.labels.useAgainConfirm : this.labels.duplicateConfirm,
      cancelLabel: this.labels.cancel,
    });
    if (!ok) return;
    const copy = await this.run(campaign, this.api.duplicate(campaign.id), this.labels.duplicated);
    if (copy && typeof copy === 'object' && 'id' in copy && copy.id) {
      await this.router.navigate([copy.id as string], { relativeTo: this.route });
    }
  }

  protected async cancel(campaign: CampaignListItem): Promise<void> {
    const ok = await this.confirm.ask({
      title: this.labels.cancelTitle,
      message: this.settings.text('cancelMessage', { name: campaign.name }),
      confirmLabel: this.labels.cancelConfirm,
      cancelLabel: this.labels.cancelKeep,
      tone: 'danger',
    });
    if (ok) await this.run(campaign, this.api.cancel(campaign.id), this.labels.cancelled);
  }

  protected async remove(campaign: CampaignListItem): Promise<void> {
    const ok = await this.confirm.ask({
      title: this.labels.deleteTitle,
      message: this.settings.text('deleteMessage', { name: campaign.name }),
      confirmLabel: this.labels.deleteConfirm,
      cancelLabel: this.labels.cancel,
      tone: 'danger',
    });
    if (ok) await this.run(campaign, this.api.delete(campaign.id), this.labels.deleted);
  }

  private async run<T>(campaign: CampaignListItem, call: Observable<T>, done: string): Promise<T | null> {
    this.busyId.set(campaign.id);
    this.notice.set(null);
    try {
      const result = await firstValueFrom(call, { defaultValue: null });
      this.notice.set({ tone: 'success', text: done });
      this.campaigns.reload();
      return result;
    } catch (error) {
      const messages = problemMessages(error);
      this.notice.set({ tone: 'danger', text: messages.length ? messages.join(' ') : this.labels.actionFailed });
      return null;
    } finally {
      this.busyId.set(null);
    }
  }

  private noticeFromNavigation(): { tone: 'success'; text: string } | null {
    const text = untracked(this.router.currentNavigation)?.extras.state?.['pushCampaignsNotice'];
    return typeof text === 'string' ? { tone: 'success', text } : null;
  }
}
