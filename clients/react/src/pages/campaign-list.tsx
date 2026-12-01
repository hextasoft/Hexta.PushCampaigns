import { problemMessages, type CampaignListItem, type CampaignStatus } from '@hexta/push-campaigns-core';
import { useEffect, useState } from 'react';
import { useCampaigns } from '../hooks/campaigns';
import { usePushCampaigns } from '../provider';
import { NavLink, type PushNavigationProps } from '../ui/nav';
import { Pagination } from '../ui/pagination';
import { Tabs, type TabOption } from '../ui/tabs';

type StatusTab = CampaignStatus | 'all';

export interface CampaignListProps extends PushNavigationProps {
  /** A message to show once, e.g. the `notice` the editor passed when it went back to the list. */
  notice?: string | null;
  /** Campaigns per page. Default 20. */
  pageSize?: number;
}

type Notice = { tone: 'success' | 'danger'; text: string } | null;

/** Campaigns with status tabs, sent and opened at a glance, and edit / report / duplicate / use again / cancel / delete. */
export function CampaignList({ notice: initialNotice = null, pageSize = 20, ...navigation }: CampaignListProps) {
  const { settings, names, client, confirm } = usePushCampaigns();
  const labels = settings.labels;
  const [status, setStatus] = useState<StatusTab>('all');
  const [page, setPage] = useState(1);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [notice, setNotice] = useState<Notice>(initialNotice ? { tone: 'success', text: initialNotice } : null);
  useEffect(() => {
    if (initialNotice) setNotice({ tone: 'success', text: initialNotice });
  }, [initialNotice]);

  const campaigns = useCampaigns({ status: status === 'all' ? null : status, page, pageSize });
  const rows = campaigns.data?.items ?? [];
  const total = campaigns.data?.total ?? 0;

  const tabs: TabOption<StatusTab>[] = [
    { value: 'all', label: labels.statusAll },
    { value: 'draft', label: labels.statusDraft },
    { value: 'scheduled', label: labels.statusScheduled },
    { value: 'sending', label: labels.statusSending },
    { value: 'sent', label: labels.statusSent },
    { value: 'cancelled', label: labels.statusCancelled },
  ];

  const hasSent = (campaign: CampaignListItem) =>
    campaign.status === 'sent' || campaign.status === 'sending' || campaign.sent > 0;
  /** Sent or cancelled: offered as "Use again" (history). */
  const isPast = (campaign: CampaignListItem) => campaign.status === 'sent' || campaign.status === 'cancelled';
  const opened = (campaign: CampaignListItem) => {
    if (!hasSent(campaign)) return labels.dash;
    if (!campaign.sent) return settings.number(campaign.opened);
    const percent = Math.round((campaign.opened / campaign.sent) * 1000) / 10;
    return settings.text('openedRate', { count: settings.number(campaign.opened), percent: settings.number(percent) });
  };

  const run = async <T,>(campaign: CampaignListItem, call: () => Promise<T>, done: string): Promise<T | null> => {
    setBusyId(campaign.id);
    setNotice(null);
    try {
      const result = await call();
      setNotice({ tone: 'success', text: done });
      campaigns.reload();
      return result;
    } catch (error) {
      const messages = problemMessages(error);
      setNotice({ tone: 'danger', text: messages.length ? messages.join(' ') : labels.actionFailed });
      return null;
    } finally {
      setBusyId(null);
    }
  };

  /** "Duplicate" / "Use again": `POST …/duplicate` copies text, pictures, link and audience into a new draft. */
  const duplicate = async (campaign: CampaignListItem) => {
    const past = isPast(campaign);
    const ok = await confirm({
      title: past ? labels.useAgainTitle : labels.duplicateTitle,
      message: settings.text(past ? 'useAgainMessage' : 'duplicateMessage', { name: campaign.name }),
      confirmLabel: past ? labels.useAgainConfirm : labels.duplicateConfirm,
      cancelLabel: labels.cancel,
    });
    if (!ok) return;
    const copy = await run(campaign, () => client.duplicateCampaign(campaign.id), labels.duplicated);
    if (copy?.id) navigation.onNavigate({ page: 'edit', id: copy.id });
  };

  const cancel = async (campaign: CampaignListItem) => {
    const ok = await confirm({
      title: labels.cancelTitle,
      message: settings.text('cancelMessage', { name: campaign.name }),
      confirmLabel: labels.cancelConfirm,
      cancelLabel: labels.cancelKeep,
      tone: 'danger',
    });
    if (ok) await run(campaign, () => client.cancelCampaign(campaign.id), labels.cancelled);
  };

  const remove = async (campaign: CampaignListItem) => {
    const ok = await confirm({
      title: labels.deleteTitle,
      message: settings.text('deleteMessage', { name: campaign.name }),
      confirmLabel: labels.deleteConfirm,
      cancelLabel: labels.cancel,
      tone: 'danger',
    });
    if (ok) await run(campaign, () => client.deleteCampaign(campaign.id), labels.deleted);
  };

  return (
    <div className="hpc hpc-page">
      <header className="hpc-page-header">
        <div>
          <h1>{labels.listTitle}</h1>
          <p>{settings.sender === 'tenant' ? labels.listSubtitleTenant : labels.listSubtitlePlatform}</p>
        </div>
        <NavLink to={{ page: 'new' }} navigation={navigation} className="hpc-btn hpc-btn--primary">
          + {labels.listNew}
        </NavLink>
      </header>

      <Tabs
        options={tabs}
        value={status}
        onChange={(value) => {
          setStatus(value);
          setPage(1);
        }}
        label={labels.listStatusTabs}
        idPrefix="hpc-status"
        panelId="hpc-list-panel"
      />

      <div className="hpc-status" role="status" aria-live="polite">
        {notice && <p className={`hpc-note hpc-note--${notice.tone}`}>{notice.text}</p>}
      </div>

      <div id="hpc-list-panel" role="tabpanel" aria-labelledby={`hpc-status-${status}`} className="hpc-list__panel">
        {campaigns.status === 'error' && !campaigns.data ? (
          <div className="hpc-note hpc-note--danger" role="alert">
            {labels.loadFailed}{' '}
            <button type="button" className="hpc-link" onClick={campaigns.reload}>
              {labels.retry}
            </button>
          </div>
        ) : !campaigns.data ? (
          <p className="hpc-hint">{labels.loading}</p>
        ) : rows.length === 0 ? (
          <div className="hpc-list__empty">
            <p>{labels.listEmpty}</p>
            {status === 'all' && (
              <NavLink to={{ page: 'new' }} navigation={navigation} className="hpc-btn hpc-btn--primary">
                {labels.listEmptyAction}
              </NavLink>
            )}
          </div>
        ) : (
          <>
            <table className="hpc-table hpc-list__table">
              <thead>
                <tr>
                  <th scope="col">{labels.colName}</th>
                  <th scope="col">{labels.colStatus}</th>
                  <th scope="col">{labels.colWhen}</th>
                  <th scope="col" className="num">{labels.colAudience}</th>
                  <th scope="col" className="num">{labels.colSent}</th>
                  <th scope="col" className="num">{labels.colOpened}</th>
                  <th scope="col">
                    <span className="hpc-sr-only">{labels.colActions}</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {rows.map((campaign) => (
                  <tr key={campaign.id}>
                    <td className="hpc-list__name" data-label={labels.colName}>
                      <NavLink
                        // A scheduled campaign that already reached some people opens its report too.
                        to={hasSent(campaign) ? { page: 'report', id: campaign.id } : { page: 'edit', id: campaign.id }}
                        navigation={navigation}
                        className="hpc-link"
                      >
                        {campaign.name}
                      </NavLink>
                    </td>
                    <td data-label={labels.colStatus}>
                      <span className={`hpc-badge hpc-badge--${campaign.status}`}>{names.statusName(campaign.status)}</span>
                    </td>
                    <td data-label={labels.colWhen}>
                      {settings.dateTime(campaign.sentAtUtc ?? campaign.scheduledAtUtc, names.timeZone)}
                    </td>
                    <td className="num" data-label={labels.colAudience}>
                      {settings.number(campaign.audienceCount)}
                    </td>
                    <td className="num" data-label={labels.colSent}>
                      {hasSent(campaign) ? settings.number(campaign.sent) : labels.dash}
                    </td>
                    <td className="num" data-label={labels.colOpened}>
                      {opened(campaign)}
                    </td>
                    <td className="hpc-list__acts">
                      <div className="hpc-list__actions" role="group" aria-label={settings.text('actionsFor', { name: campaign.name })}>
                        {(campaign.status === 'draft' || campaign.status === 'scheduled') && (
                          <NavLink to={{ page: 'edit', id: campaign.id }} navigation={navigation} className="hpc-btn hpc-btn--sm">
                            {labels.actionEdit}
                          </NavLink>
                        )}
                        {hasSent(campaign) && (
                          <NavLink to={{ page: 'report', id: campaign.id }} navigation={navigation} className="hpc-btn hpc-btn--sm">
                            {labels.actionResults}
                          </NavLink>
                        )}
                        <button
                          type="button"
                          className="hpc-btn hpc-btn--sm"
                          disabled={busyId === campaign.id}
                          onClick={() => void duplicate(campaign)}
                        >
                          {isPast(campaign) ? labels.actionUseAgain : labels.actionDuplicate}
                        </button>
                        {(campaign.status === 'scheduled' || campaign.status === 'sending') && (
                          <button
                            type="button"
                            className="hpc-btn hpc-btn--sm"
                            disabled={busyId === campaign.id}
                            onClick={() => void cancel(campaign)}
                          >
                            {campaign.status === 'sending' || campaign.sent > 0 ? labels.actionCancel : labels.actionCancelScheduled}
                          </button>
                        )}
                        {(campaign.status === 'draft' || (campaign.status === 'cancelled' && !campaign.sent)) && (
                          <button
                            type="button"
                            className="hpc-btn hpc-btn--sm hpc-btn--danger-text"
                            disabled={busyId === campaign.id}
                            onClick={() => void remove(campaign)}
                          >
                            {labels.actionDelete}
                          </button>
                        )}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            <Pagination page={page} pageSize={pageSize} total={total} onChange={setPage} />
          </>
        )}
      </div>
    </div>
  );
}
