import {
  RECIPIENT_STATUS_LABELS,
  REPORT_REFRESH_MS,
  failureReasonLabel,
  funnel,
  funnelStepRate,
  percentOf,
  recipientReasonLabel,
  recipientStatusLabel,
  skipReasonLabel,
  utcToZoned,
  type CampaignResults,
  type DeliveryCounts,
  type FunnelStep,
  type RecipientStatus,
} from '@hexta/push-campaigns-core';
import { useState } from 'react';
import { useCampaign, useCampaignReport, useRecipients } from '../hooks/campaigns';
import { usePushCampaigns } from '../provider';
import { NavLink, type PushNavigationProps } from '../ui/nav';
import { Pagination } from '../ui/pagination';
import { Tabs, type TabOption } from '../ui/tabs';

export interface CampaignReportProps extends PushNavigationProps {
  /** The campaign whose delivery report to show. */
  id: string;
  /** How often a sending campaign's report is fetched again. Default 5 seconds. */
  refreshMs?: number;
}

interface BreakdownRow {
  name: string;
  lang: string | null;
  counts: DeliveryCounts;
}

/**
 * The delivery report: funnel, skipped and failed with reasons, by language, device and time, and the people (paged,
 * filtered by status, CSV download). A sending campaign refreshes every few seconds until done.
 */
export function CampaignReport({ id, refreshMs = REPORT_REFRESH_MS, ...navigation }: CampaignReportProps) {
  const { settings, names, client } = usePushCampaigns();
  const labels = settings.labels;
  const campaign = useCampaign(id).data;
  const results = useCampaignReport(id, { refreshMs });
  const report = results.data ?? null;
  const live = results.live;

  const [overTime, setOverTime] = useState<'day' | 'hour'>('day');
  const [statusFilter, setStatusFilter] = useState<RecipientStatus | 'all'>('all');
  const [page, setPage] = useState(1);
  const people = useRecipients(id, {
    status: statusFilter === 'all' ? null : statusFilter,
    page,
    refreshMs: live ? refreshMs : null,
  });
  const [downloading, setDownloading] = useState(false);
  const [downloadError, setDownloadError] = useState(false);

  const percent = (value: number | null | undefined) =>
    value === null || value === undefined ? labels.dash : `${settings.number(value)}%`;
  const rate = (server: number | null | undefined, part: number, whole: number) => percent(server ?? percentOf(part, whole));
  const stepLabel = (key: FunnelStep['key']) =>
    ({ targeted: labels.funnelTargeted, sent: labels.funnelSent, delivered: labels.funnelDelivered, opened: labels.funnelOpened })[key];
  /** When a waiting campaign continues: the report's `nextAtUtc`, else the campaign's `notBeforeUtc`. */
  const heldUntil = (data: CampaignResults) => data.nextAtUtc ?? campaign?.notBeforeUtc ?? null;

  const downloadCsv = async () => {
    setDownloading(true);
    setDownloadError(false);
    try {
      const blob = await client.downloadResultsCsv(id);
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = `campaign-${id}-results.csv`;
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch {
      setDownloadError(true);
    } finally {
      setDownloading(false);
    }
  };

  const header = (
    <header className="hpc-page-header">
      <div>
        <NavLink to={{ page: 'list' }} navigation={navigation} className="hpc-link hpc-back">
          ‹ {labels.back}
        </NavLink>
        <h1>{campaign ? settings.text('resultsFor', { name: campaign.name }) : labels.resultsTitle}</h1>
        {campaign?.sentAtUtc && (
          <p>{settings.text('resultsSentAt', { when: settings.dateTime(campaign.sentAtUtc, names.timeZone) })}</p>
        )}
        {(campaign?.createdBy || campaign?.scheduledBy) && (
          <p className="hpc-hint" data-testid="made-by">
            {campaign.createdBy && settings.text('createdBy', { name: campaign.createdBy })}
            {campaign.createdBy && campaign.scheduledBy && ' '}
            {campaign.scheduledBy && settings.text('scheduledBy', { name: campaign.scheduledBy })}
          </p>
        )}
      </div>
    </header>
  );

  if (!report) {
    return (
      <div className="hpc hpc-page hpc-report">
        {header}
        {results.status === 'error' ? (
          <div className="hpc-note hpc-note--danger" role="alert">
            {labels.loadFailed}{' '}
            <button type="button" className="hpc-link" onClick={results.reload}>
              {labels.retry}
            </button>
          </div>
        ) : (
          <p className="hpc-hint" role="status">
            {labels.loading}
          </p>
        )}
      </div>
    );
  }

  const steps = funnel(report.totals);
  const languageRows: BreakdownRow[] = (report.byLanguage ?? []).map((row) => ({
    name: names.languageName(row.language),
    lang: row.language,
    counts: row,
  }));
  const deviceRows: BreakdownRow[] = (report.byDevice ?? []).map((row) => ({ name: names.deviceName(row.device), lang: null, counts: row }));
  const timeRows =
    overTime === 'day'
      ? (report.byDay ?? []).map((row) => ({ name: settings.calendarDate(row.date), counts: row as DeliveryCounts }))
      : (report.byHour ?? []).map((row) => {
          const zoned = utcToZoned(row.hourUtc, names.timeZone);
          return { name: `${settings.calendarDate(zoned.date)} ${zoned.time}`, counts: row as DeliveryCounts };
        });
  const timeMax = Math.max(1, ...timeRows.map((row) => row.counts.sent));
  const done = report.progress?.done ?? report.totals.sent;
  const total = report.progress?.total ?? report.totals.targeted;
  const held = report.state === 'waiting' ? heldUntil(report) : null;

  const statusTabs: TabOption<RecipientStatus | 'all'>[] = [
    { value: 'all', label: labels.recipientsAll },
    ...(Object.keys(RECIPIENT_STATUS_LABELS) as RecipientStatus[]).map((value) => ({
      value,
      label: recipientStatusLabel(value, labels),
    })),
  ];
  const detailRows = people.data?.items ?? [];

  const breakdown = (rows: BreakdownRow[], column: string) =>
    rows.length === 0 ? (
      <p className="hpc-hint">{labels.noResultsYet}</p>
    ) : (
      <div className="hpc-scroll">
        <table className="hpc-table">
          <thead>
            <tr>
              <th scope="col">{column}</th>
              <th scope="col" className="num">{labels.funnelSent}</th>
              <th scope="col" className="num">{labels.colDelivered}</th>
              <th scope="col" className="num">{labels.colDeliveredRate}</th>
              <th scope="col" className="num">{labels.funnelOpened}</th>
              <th scope="col" className="num">{labels.colOpenRate}</th>
              <th scope="col" className="num">{labels.colFailed}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.name}>
                <th scope="row" lang={row.lang ?? undefined}>
                  {row.name}
                </th>
                <td className="num">{settings.number(row.counts.sent)}</td>
                <td className="num">{settings.number(row.counts.delivered)}</td>
                <td className="num">{rate(row.counts.deliveredRate, row.counts.delivered, row.counts.sent)}</td>
                <td className="num">{settings.number(row.counts.opened)}</td>
                <td className="num">{rate(row.counts.openedRate, row.counts.opened, row.counts.sent)}</td>
                <td className="num">{settings.number(row.counts.failed)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    );

  return (
    <div className="hpc hpc-page hpc-report">
      {header}

      {held ? (
        <p className="hpc-note" role="status" data-testid="held-until">
          {settings.text('stateWaiting', { when: settings.dateTime(held, names.timeZone) })}
        </p>
      ) : report.state === 'queued' ? (
        <p className="hpc-note" role="status">
          {labels.stateQueued}
        </p>
      ) : null}
      {report.archived && (
        <p className="hpc-note" data-testid="archived">
          {labels.archivedNote}
        </p>
      )}

      {live && (
        <section className="hpc-card hpc-report__progress" aria-labelledby="hpc-progress" data-testid="sending-progress">
          <h2 id="hpc-progress" role="status" aria-live="polite">
            {settings.text('sendingProgress', { done: settings.number(done), total: settings.number(total) })}
          </h2>
          <div
            className="hpc-bar-track"
            role="progressbar"
            aria-labelledby="hpc-progress"
            aria-valuemin={0}
            aria-valuemax={total}
            aria-valuenow={done}
          >
            <div className="hpc-bar" style={{ width: `${total ? (done / total) * 100 : 0}%` }} />
          </div>
          <p className="hpc-hint">{labels.sendingRefresh}</p>
        </section>
      )}

      {/* Funnel */}
      <section className="hpc-card" aria-labelledby="hpc-funnel">
        <h2 id="hpc-funnel">{labels.funnelTitle}</h2>
        <ol className="hpc-funnel">
          {steps.map((step) => (
            <li key={step.key} data-step={step.key}>
              <div className="hpc-funnel__head">
                <span className="hpc-funnel__name">{stepLabel(step.key)}</span>
                <strong className="hpc-funnel__count">{settings.number(step.count)}</strong>
                {step.percentOfSent !== null && (
                  <span className="hpc-hint">
                    {settings.text('funnelOfSent', { percent: settings.number(funnelStepRate(step, report.totals)) })}
                  </span>
                )}
              </div>
              <div className="hpc-bar-track" aria-hidden="true">
                <div className="hpc-bar" style={{ width: `${step.width}%` }} />
              </div>
              {step.key === 'targeted' && (
                <>
                  <p className="hpc-hint">{labels.funnelTargetedNote}</p>
                  {report.totals.targeted > 0 && report.totals.sent !== report.totals.targeted && (
                    <p className="hpc-hint" data-testid="targeted-of">
                      {settings.text('targetedOf', {
                        sent: settings.number(report.totals.sent),
                        targeted: settings.number(report.totals.targeted),
                      })}
                    </p>
                  )}
                </>
              )}
              {step.key === 'delivered' && (
                <p className="hpc-hint" data-testid="delivered-note">
                  {labels.deliveredNote}
                </p>
              )}
            </li>
          ))}
        </ol>
        {report.totals.actions !== undefined && report.totals.actions !== null && (
          <p className="hpc-report__actions-line">
            {labels.totalActions}: <strong>{settings.number(report.totals.actions)}</strong>
          </p>
        )}
      </section>

      {/* Skipped and failed */}
      <div className="hpc-two">
        <section className="hpc-card" aria-labelledby="hpc-skipped" data-testid="skipped">
          <h2 id="hpc-skipped">
            {labels.skippedTitle} <span className="hpc-count">{settings.number(report.totals.skipped)}</span>
          </h2>
          {report.skippedByReason.length === 0 ? (
            <p className="hpc-hint">{labels.skippedNone}</p>
          ) : (
            <table className="hpc-table">
              <thead>
                <tr>
                  <th scope="col">{labels.colReason}</th>
                  <th scope="col" className="num">{labels.colCount}</th>
                </tr>
              </thead>
              <tbody>
                {report.skippedByReason.map((row) => (
                  <tr key={row.reason}>
                    <th scope="row">{skipReasonLabel(row.reason, labels)}</th>
                    <td className="num">{settings.number(row.count)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        <section className="hpc-card" aria-labelledby="hpc-failed" data-testid="failed">
          <h2 id="hpc-failed">
            {labels.failedTitle} <span className="hpc-count">{settings.number(report.totals.failed)}</span>
          </h2>
          {report.failedByReason.length === 0 ? (
            <p className="hpc-hint">{labels.failedNone}</p>
          ) : (
            <table className="hpc-table">
              <thead>
                <tr>
                  <th scope="col">{labels.colReason}</th>
                  <th scope="col" className="num">{labels.colCount}</th>
                </tr>
              </thead>
              <tbody>
                {report.failedByReason.map((row) => (
                  <tr key={row.reason}>
                    <th scope="row">{failureReasonLabel(row.reason, labels)}</th>
                    <td className="num">{settings.number(row.count)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
      </div>

      {/* Breakdowns */}
      <div className="hpc-two">
        <section className="hpc-card" aria-labelledby="hpc-by-language">
          <h2 id="hpc-by-language">{labels.byLanguage}</h2>
          {breakdown(languageRows, labels.colLanguage)}
        </section>
        <section className="hpc-card" aria-labelledby="hpc-by-device">
          <h2 id="hpc-by-device">{labels.byDevice}</h2>
          {breakdown(deviceRows, labels.colDevice)}
        </section>
      </div>

      <section className="hpc-card" aria-labelledby="hpc-over-time">
        <h2 id="hpc-over-time">{labels.overTime}</h2>
        <Tabs
          options={[
            { value: 'day', label: labels.byDay },
            { value: 'hour', label: labels.byHour },
          ]}
          value={overTime}
          onChange={setOverTime}
          label={labels.overTimeView}
          idPrefix="hpc-time"
          panelId="hpc-time-panel"
        />
        <div id="hpc-time-panel" role="tabpanel" aria-labelledby={`hpc-time-${overTime}`}>
          {timeRows.length === 0 ? (
            <p className="hpc-hint">{labels.noResultsYet}</p>
          ) : (
            <>
              {/* A table with bars inside it: readable by screen readers, and themed by the same colours as the rest. */}
              <div className="hpc-scroll">
                <table className="hpc-table hpc-chart" data-testid="over-time">
                  <thead>
                    <tr>
                      <th scope="col">{overTime === 'day' ? labels.colDay : labels.colHour}</th>
                      <th scope="col" className="num">{labels.chartSent}</th>
                      <th scope="col" className="num">{labels.chartOpened}</th>
                      <th scope="col" className="hpc-chart__bars">
                        <span className="hpc-sr-only">
                          {labels.chartSent} / {labels.chartOpened}
                        </span>
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {timeRows.map((row) => (
                      <tr key={row.name}>
                        <th scope="row">{row.name}</th>
                        <td className="num">{settings.number(row.counts.sent)}</td>
                        <td className="num">{settings.number(row.counts.opened)}</td>
                        <td className="hpc-chart__bars" aria-hidden="true">
                          <div className="hpc-bar-track">
                            <div className="hpc-bar" style={{ width: `${(row.counts.sent / timeMax) * 100}%` }} />
                          </div>
                          <div className="hpc-bar-track hpc-bar-track--thin">
                            <div className="hpc-bar hpc-bar--opened" style={{ width: `${(row.counts.opened / timeMax) * 100}%` }} />
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <p className="hpc-legend hpc-hint" aria-hidden="true">
                <span className="hpc-swatch" /> {labels.chartSent} <span className="hpc-swatch hpc-swatch--opened" /> {labels.chartOpened}
              </p>
            </>
          )}
        </div>
      </section>

      {/* People */}
      <section className="hpc-card" aria-labelledby="hpc-people">
        <div className="hpc-report__people-head">
          <h2 id="hpc-people">{labels.recipientsTitle}</h2>
          <button
            type="button"
            className="hpc-btn hpc-btn--sm"
            disabled={downloading}
            aria-busy={downloading || undefined}
            onClick={() => void downloadCsv()}
          >
            {downloading ? labels.downloading : labels.downloadCsv}
          </button>
        </div>
        {downloadError && (
          <p className="hpc-error" role="alert">
            {labels.downloadFailed}
          </p>
        )}
        <Tabs
          options={statusTabs}
          value={statusFilter}
          onChange={(value) => {
            setStatusFilter(value);
            setPage(1);
          }}
          label={labels.recipientsFilter}
          idPrefix="hpc-people"
          panelId="hpc-people-panel"
        />
        <div id="hpc-people-panel" role="tabpanel" aria-labelledby={`hpc-people-${statusFilter}`}>
          {people.status === 'error' && !people.data ? (
            <p className="hpc-error" role="alert">
              {labels.loadFailed}{' '}
              <button type="button" className="hpc-link" onClick={people.reload}>
                {labels.retry}
              </button>
            </p>
          ) : !people.data ? (
            <p className="hpc-hint">{labels.loading}</p>
          ) : detailRows.length === 0 ? (
            <p className="hpc-hint">{labels.recipientsEmpty}</p>
          ) : (
            <>
              <div className="hpc-scroll">
                <table className="hpc-table" data-testid="people">
                  <thead>
                    <tr>
                      <th scope="col">{labels.colRecipient}</th>
                      <th scope="col">{labels.colStatus2}</th>
                      <th scope="col">{labels.colReason}</th>
                      <th scope="col">{labels.colDevice}</th>
                      <th scope="col">{labels.colLanguage}</th>
                      <th scope="col">{labels.colTime}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {detailRows.map((row, index) => (
                      <tr key={`${row.reference ?? row.name ?? ''}-${index}`}>
                        <td>
                          {row.name || row.reference || labels.dash}
                          {row.name && row.reference && <span className="hpc-hint hpc-ref">{row.reference}</span>}
                        </td>
                        <td>{recipientStatusLabel(row.status, labels)}</td>
                        <td>{recipientReasonLabel(row, labels)}</td>
                        <td>{names.deviceName(row.device)}</td>
                        <td lang={row.language ?? undefined}>{names.languageName(row.language)}</td>
                        <td>{settings.dateTime(row.atUtc, names.timeZone)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <Pagination page={page} pageSize={people.data.pageSize || 50} total={people.data.total} onChange={setPage} />
            </>
          )}
        </div>
      </section>
    </div>
  );
}
