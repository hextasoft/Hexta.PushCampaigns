import {
  REPORT_REFRESH_MS,
  isReportLive,
  type AudienceCount,
  type AudienceCountRequest,
  type Campaign,
  type CampaignListItem,
  type CampaignResults,
  type CampaignStatus,
  type Festival,
  type PushDimension,
  type PushEditorConfig,
  type PushOption,
  type PushPage,
  type RecipientResult,
  type RecipientStatus,
} from '@hexta/push-campaigns-core';
import { useEffect, useMemo, useRef, useState } from 'react';
import { usePushCampaigns } from '../provider';
import { useResource, type PushResource } from './use-resource';

/** `GET /config`, shared by everything under the provider (loaded once). */
export function usePushConfig(): PushResource<PushEditorConfig> {
  return usePushCampaigns().config;
}

/** A page of campaigns (`GET /campaigns`), loaded again when the status or page changes. */
export function useCampaigns(query: {
  status?: CampaignStatus | null;
  page?: number;
  pageSize?: number;
} = {}): PushResource<PushPage<CampaignListItem>> {
  const { client } = usePushCampaigns();
  const status = query.status ?? null;
  const page = query.page ?? 1;
  const pageSize = query.pageSize ?? 20;
  return useResource(client.routes.campaigns({ status, page, pageSize }), (signal) =>
    client.listCampaigns({ status, page, pageSize }, { signal }),
  );
}

/** One campaign (`GET /campaigns/{id}`); nothing is loaded while `id` is null or empty. */
export function useCampaign(id: string | null | undefined): PushResource<Campaign> {
  const { client } = usePushCampaigns();
  return useResource(id ? client.routes.campaign(id) : null, (signal) => client.getCampaign(id!, { signal }));
}

/** Loads again every `refreshMs` while `active`, once the previous load has finished. */
function useRefresh(resource: PushResource<unknown>, active: boolean, refreshMs: number): void {
  const { reload, isLoading, data } = resource;
  useEffect(() => {
    if (!active || isLoading || refreshMs <= 0) return;
    const timer = setTimeout(reload, refreshMs);
    return () => clearTimeout(timer);
  }, [active, isLoading, refreshMs, reload, data]);
}

export interface CampaignReportResource extends PushResource<CampaignResults> {
  /** True while sending, or while people are held by quiet hours: the report refreshes itself. */
  live: boolean;
}

/**
 * The delivery report (`GET /campaigns/{id}/results`). While the campaign is sending (or waiting for quiet hours to
 * end) it is fetched again every `refreshMs` (5 seconds), and stops when it is done or the component unmounts.
 */
export function useCampaignReport(
  id: string | null | undefined,
  options: { refreshMs?: number } = {},
): CampaignReportResource {
  const { client } = usePushCampaigns();
  const resource = useResource(id ? client.routes.results(id) : null, (signal) => client.getResults(id!, { signal }));
  const live = isReportLive(resource.data);
  useRefresh(resource, live, options.refreshMs ?? REPORT_REFRESH_MS);
  return { ...resource, live };
}

/** The people of a report, paged and filtered by status; refreshed every `refreshMs` when given (while sending). */
export function useRecipients(
  id: string | null | undefined,
  query: { status?: RecipientStatus | null; page?: number; pageSize?: number; refreshMs?: number | null } = {},
): PushResource<PushPage<RecipientResult>> {
  const { client } = usePushCampaigns();
  const status = query.status ?? null;
  const page = query.page ?? 1;
  const resource = useResource(
    id ? client.routes.recipients(id, { status, page, pageSize: query.pageSize }) : null,
    (signal) => client.getRecipients(id!, { status, page, pageSize: query.pageSize }, { signal }),
  );
  useRefresh(resource, !!query.refreshMs, query.refreshMs ?? 0);
  return resource;
}

/** The choices of a multiSelect or choice dimension (`GET /dimensions/{key}/options`); languages come from the config. */
export function useDimensionOptions(dimension: PushDimension | null, config: PushEditorConfig | null): PushResource<PushOption[]> {
  const { client } = usePushCampaigns();
  const remote = !!dimension && (dimension.type === 'multiSelect' || dimension.type === 'choice');
  const resource = useResource(remote ? client.routes.dimensionOptions(dimension!.key) : null, (signal) =>
    client.getDimensionOptions(dimension!.key, { signal }),
  );
  const languages = useMemo<PushOption[] | undefined>(
    () =>
      dimension?.type === 'language' && config
        ? config.languages.map((language) => ({ value: language.code, label: language.name }))
        : undefined,
    [dimension?.type, config],
  );
  if (languages) return { data: languages, error: null, status: 'success', isLoading: false, reload: () => {} };
  return resource;
}

/** Festival calendars for the given years (`GET /festivals?year=`), together. Nothing while `years` is empty. */
export function useFestivals(years: readonly number[]): PushResource<Festival[]> {
  const { client } = usePushCampaigns();
  const key = years.length ? `festivals|${client.routes.base}|${years.join(',')}` : null;
  return useResource(key, async (signal) => {
    const lists = await Promise.all(years.map((year) => client.getFestivals(year, { signal })));
    return lists.flat();
  });
}

export interface AudienceCountState {
  /** The latest count, or null while counting, when it failed, or before the first one. */
  count: AudienceCount | null;
  counting: boolean;
  failed: boolean;
}

const NOBODY: AudienceCount = { people: 0, devices: 0, skippedOptedOut: 0, skippedCap: 0 };

/**
 * "About N people, M devices" for an audience (`POST /audience/count`), counted again `debounceMs` after the last
 * change (default: the provider's `audienceCountDebounceMs`, 400 ms). An audience with no devices counts as nobody
 * without asking the server. Pass null to count nothing.
 */
export function useAudienceCount(
  request: AudienceCountRequest | null,
  options: { debounceMs?: number } = {},
): AudienceCountState {
  const { client, settings } = usePushCampaigns();
  const debounceMs = options.debounceMs ?? settings.audienceCountDebounceMs;
  const body = request ? JSON.stringify(request) : null;
  const [state, setState] = useState<AudienceCountState>({ count: null, counting: body !== null, failed: false });
  const clientRef = useRef(client);
  clientRef.current = client;

  useEffect(() => {
    if (body === null) {
      setState({ count: null, counting: false, failed: false });
      return;
    }
    setState((previous) => ({ ...previous, counting: true }));
    const controller = new AbortController();
    const timer = setTimeout(() => {
      const parsed = JSON.parse(body) as AudienceCountRequest;
      if (parsed.devices.length === 0) {
        setState({ count: NOBODY, counting: false, failed: false });
        return;
      }
      clientRef.current.countAudience(parsed, { signal: controller.signal }).then(
        (count) => {
          if (!controller.signal.aborted) setState({ count, counting: false, failed: false });
        },
        () => {
          if (!controller.signal.aborted) setState({ count: null, counting: false, failed: true });
        },
      );
    }, debounceMs);
    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [body, debounceMs, client]);

  return state;
}
