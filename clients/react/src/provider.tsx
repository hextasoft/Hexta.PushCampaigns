import {
  PushCampaignsClient,
  PushNames,
  PushSettings,
  checkPushCampaignsOptions,
  type PushCampaignsOptions,
  type PushConfirmRequest,
  type PushEditorConfig,
  type PushHeadersSource,
} from '@hexta/push-campaigns-core';
import { createContext, useCallback, useContext, useMemo, useRef, useState, type ReactNode } from 'react';
import { useResource, type PushResource } from './hooks/use-resource';
import { PUSH_CAMPAIGNS_CSS } from './styles';
import { ConfirmDialog } from './ui/confirm';

/** Props of {@link PushCampaignsProvider}: the shared options, plus how requests are made. */
export interface PushCampaignsProviderProps extends Omit<PushCampaignsOptions, 'headers'> {
  /**
   * Extra headers for every request: an object, or a function asked before each request (for a fresh sign-in token).
   */
  headers?: PushHeadersSource;
  /** `fetch` credentials mode. Default `same-origin`; `include` for cookies when the API is on another origin. */
  credentials?: RequestCredentials;
  /** A `fetch` to use instead of the global one (tests, or the product's own wrapper). */
  fetch?: typeof fetch;
  /** Use this client instead of making one (the options above about requests are then ignored). */
  client?: PushCampaignsClient;
  /**
   * Add the library's stylesheet to the page (a `<style>` element). Default true. Set false and import
   * `@hexta/push-campaigns-react/styles.css` instead when a Content Security Policy forbids inline styles.
   */
  injectStyles?: boolean;
  children?: ReactNode;
}

export interface PushCampaignsContextValue {
  settings: PushSettings;
  client: PushCampaignsClient;
  /** `GET /config`, loaded once for all the pages under the provider. */
  config: PushResource<PushEditorConfig>;
  /** Names for languages, devices, statuses and dimensions (from the configuration once it has loaded). */
  names: PushNames;
  /** Asks the person to confirm (the product's dialog when `confirm` is given, else the built-in one). */
  confirm: (request: Partial<PushConfirmRequest> & { message: string }) => Promise<boolean>;
}

const PushCampaignsContext = createContext<PushCampaignsContextValue | null>(null);

interface PendingConfirm {
  request: PushConfirmRequest;
  resolve: (confirmed: boolean) => void;
}

/**
 * Configures the campaign pages and components below it, and loads `GET /config` once for them.
 *
 * ```tsx
 * <PushCampaignsProvider apiBaseUrl="/api/push" sender="platform" headers={() => ({ Authorization: `Bearer ${token}` })}>
 *   <CampaignList onNavigate={go} />
 * </PushCampaignsProvider>
 * ```
 */
export function PushCampaignsProvider(props: PushCampaignsProviderProps) {
  checkPushCampaignsOptions(props as PushCampaignsOptions, 'PushCampaignsProvider');
  const { children, injectStyles = true } = props;

  // Functions may be new on every render; the settings read the latest through this ref.
  const latest = useRef(props);
  latest.current = props;

  const dateFormatKey = typeof props.dateFormat === 'function' ? 'function' : JSON.stringify(props.dateFormat ?? null);
  const settingsKey = JSON.stringify([
    props.apiBaseUrl,
    props.sender,
    props.senderHeader ?? false,
    props.labels ?? null,
    props.locale ?? null,
    props.tokens ?? null,
    props.festivalStatesDimension === undefined ? 'default' : props.festivalStatesDimension,
    props.festivalDaysAhead ?? null,
    props.largeAudience ?? null,
    props.audienceCountDebounceMs ?? null,
    dateFormatKey,
  ]);

  const settings = useMemo(() => {
    const current = latest.current;
    const options: PushCampaignsOptions = {
      apiBaseUrl: current.apiBaseUrl,
      sender: current.sender,
      senderHeader: current.senderHeader,
      labels: current.labels,
      locale: current.locale,
      tokens: current.tokens,
      festivalStatesDimension: current.festivalStatesDimension,
      festivalDaysAhead: current.festivalDaysAhead,
      largeAudience: current.largeAudience,
      audienceCountDebounceMs: current.audienceCountDebounceMs,
      dateFormat:
        typeof current.dateFormat === 'function'
          ? (utcIso, timeZone) => (latest.current.dateFormat as (utc: string, zone: string) => string)(utcIso, timeZone)
          : current.dateFormat,
      linkResolver: (link) => latest.current.linkResolver?.(link) ?? link.path,
      confirm: current.confirm ? (request) => latest.current.confirm!(request) : undefined,
    };
    return new PushSettings(options);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [settingsKey]);

  const client = useMemo(
    () =>
      latest.current.client ??
      new PushCampaignsClient({
        apiBaseUrl: settings.apiBaseUrl,
        sender: settings.sender,
        senderHeader: settings.options.senderHeader,
        credentials: latest.current.credentials,
        fetch: latest.current.fetch,
        headers: async () => {
          const source = latest.current.headers;
          return typeof source === 'function' ? await source() : (source ?? {});
        },
      }),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [settings, props.client, props.credentials, props.fetch],
  );

  const config = useResource(`${settings.apiBaseUrl}|${settings.sender}`, (signal) => client.getConfig({ signal }));
  const names = useMemo(() => new PushNames(config.data ?? null, settings.labels), [config.data, settings]);

  const [pending, setPending] = useState<PendingConfirm | null>(null);
  const confirm = useCallback(
    (request: Partial<PushConfirmRequest> & { message: string }): Promise<boolean> => {
      const labels = settings.labels;
      const full: PushConfirmRequest = {
        title: request.title ?? labels.confirmTitle,
        message: request.message,
        confirmLabel: request.confirmLabel ?? labels.confirmYes,
        cancelLabel: request.cancelLabel ?? labels.confirmNo,
        tone: request.tone ?? 'default',
      };
      const custom = latest.current.confirm;
      if (custom) return custom(full);
      return new Promise<boolean>((resolve) => {
        setPending((previous) => {
          previous?.resolve(false);
          return { request: full, resolve };
        });
      });
    },
    [settings],
  );

  const value = useMemo<PushCampaignsContextValue>(
    () => ({ settings, client, config, names, confirm }),
    [settings, client, config, names, confirm],
  );

  return (
    <PushCampaignsContext.Provider value={value}>
      {injectStyles && <style data-hexta-push-campaigns="">{PUSH_CAMPAIGNS_CSS}</style>}
      {children}
      {pending && (
        <ConfirmDialog
          request={pending.request}
          onAnswer={(confirmed) => {
            pending.resolve(confirmed);
            setPending((current) => (current === pending ? null : current));
          }}
        />
      )}
    </PushCampaignsContext.Provider>
  );
}

/** The provider's settings, client, configuration and confirmation. Throws outside a provider. */
export function usePushCampaigns(): PushCampaignsContextValue {
  const value = useContext(PushCampaignsContext);
  if (!value) {
    throw new Error(
      'Push campaigns are not configured. Put the pages inside <PushCampaignsProvider apiBaseUrl="…" sender="…">.',
    );
  }
  return value;
}

/** Labels and number, date and text helpers. */
export function usePushSettings(): PushSettings {
  return usePushCampaigns().settings;
}

/** The fetch client the pages use (with the provider's headers). */
export function usePushClient(): PushCampaignsClient {
  return usePushCampaigns().client;
}

/**
 * Asks the person to confirm, with the product's dialog or the built-in one, for example before leaving an editor
 * with unsaved changes.
 */
export function usePushConfirm(): PushCampaignsContextValue['confirm'] {
  return usePushCampaigns().confirm;
}
