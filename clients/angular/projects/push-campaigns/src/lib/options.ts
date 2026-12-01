import {
  EnvironmentProviders,
  InjectionToken,
  Injectable,
  inject,
  makeEnvironmentProviders,
} from '@angular/core';
import {
  DEFAULT_PUSH_CAMPAIGN_LABELS,
  PushCampaignLabelKey,
  PushCampaignLabels,
  formatLabel,
} from './labels';
import { PushLinkOption, PushSenderKind } from './models';
import { PushToken } from './logic/text';

/** What a confirmation asks. */
export interface PushConfirmRequest {
  title: string;
  message: string;
  confirmLabel: string;
  cancelLabel: string;
  tone: 'danger' | 'default';
}

export interface PushCampaignsOptions {
  /**
   * Where the product mounted the endpoints, e.g. `/api/push` (no trailing slash needed). A product with one mapping
   * per kind of sender (`/api/admin/push`, `/api/shop/push`) picks the sender by this prefix.
   */
  apiBaseUrl: string;
  /** Which sender these pages are for. Changes wording, and the header below when it is on. */
  sender: PushSenderKind;
  /**
   * Send `X-Push-Sender: <sender>` with every request. Needed only when one mapping serves both kinds of sender and
   * the person signed in is both (a platform admin who also owns a shop). Default false.
   */
  senderHeader?: boolean;
  /** Extra headers for every request, for example a development sign-in. */
  headers?: Record<string, string>;
  /**
   * Turns a configured link into what the editor shows ("Opens …") and what the preview links to. By default the
   * link's path is shown as it is.
   */
  linkResolver?: (link: PushLinkOption) => string;
  /** Any UI text. English defaults. */
  labels?: Partial<PushCampaignLabels>;
  /**
   * How dates and times are shown. Either `Intl.DateTimeFormat` options (always shown in the configured time zone),
   * or a function that gets the UTC time and the time zone and returns the text.
   */
  dateFormat?: Intl.DateTimeFormatOptions | ((utcIso: string, timeZone: string) => string);
  /** Locale for numbers and dates. Defaults to the browser's. */
  locale?: string;
  /**
   * The dimension whose values are the festival calendar's state codes (festival suggestions preselect them).
   * Default `state`. Set to null to never preselect.
   */
  festivalStatesDimension?: string | null;
  /** How many days ahead festival ideas are shown. Default 60. */
  festivalDaysAhead?: number;
  /** Use the product's own confirmation dialog instead of the built-in one. */
  confirm?: (request: PushConfirmRequest) => Promise<boolean>;
  /**
   * Personalisation tokens the server fills in per person, with the sample the preview shows. Default
   * `[{ token: 'FirstName', sample: 'Priya' }]`; `[]` hides the hint.
   */
  tokens?: PushToken[];
  /**
   * From this many people up, the send confirmation is a warning. Default: the server's `confirmAudienceAbove`, else
   * 1,000.
   */
  largeAudience?: number;
  /** Delay before the audience is counted again after a change. Default 400 ms. */
  audienceCountDebounceMs?: number;
}

export const PUSH_CAMPAIGNS_OPTIONS = new InjectionToken<PushCampaignsOptions>(
  'PUSH_CAMPAIGNS_OPTIONS',
);

/**
 * Configures the campaign pages.
 *
 * ```ts
 * providers: [provideHttpClient(), providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'platform' })]
 * ```
 */
export function providePushCampaigns(options: PushCampaignsOptions): EnvironmentProviders {
  if (!options?.apiBaseUrl) throw new Error('providePushCampaigns: apiBaseUrl is required.');
  if (options.sender !== 'platform' && options.sender !== 'tenant') {
    throw new Error("providePushCampaigns: sender must be 'platform' or 'tenant'.");
  }
  return makeEnvironmentProviders([{ provide: PUSH_CAMPAIGNS_OPTIONS, useValue: options }]);
}

const DEFAULT_DATE_FORMAT: Intl.DateTimeFormatOptions = {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  hour: 'numeric',
  minute: '2-digit',
};

/** Options with defaults applied, plus text, number and date helpers the pages share. */
@Injectable({ providedIn: 'root' })
export class PushCampaignsSettings {
  readonly options: PushCampaignsOptions;
  readonly labels: PushCampaignLabels;
  readonly apiBaseUrl: string;

  constructor() {
    const options = inject(PUSH_CAMPAIGNS_OPTIONS, { optional: true });
    if (!options) {
      throw new Error(
        'Push campaigns are not configured. Add providePushCampaigns({ apiBaseUrl, sender }) to the providers.',
      );
    }
    this.options = options;
    this.labels = { ...DEFAULT_PUSH_CAMPAIGN_LABELS, ...(options.labels ?? {}) };
    this.apiBaseUrl = options.apiBaseUrl.replace(/\/+$/, '');
  }

  get sender(): PushSenderKind {
    return this.options.sender;
  }

  get festivalStatesDimension(): string | null {
    return this.options.festivalStatesDimension === undefined
      ? 'state'
      : this.options.festivalStatesDimension;
  }

  get festivalDaysAhead(): number {
    return this.options.festivalDaysAhead ?? 60;
  }

  get tokens(): PushToken[] {
    return this.options.tokens ?? [{ token: 'FirstName', sample: 'Priya' }];
  }

  get largeAudience(): number {
    return this.options.largeAudience ?? 1000;
  }

  /** Headers every request carries: the sender header when it is on, and any extra headers. */
  get headers(): Record<string, string> {
    const headers: Record<string, string> = { ...(this.options.headers ?? {}) };
    if (this.options.senderHeader) headers['X-Push-Sender'] = this.options.sender;
    return headers;
  }

  get audienceCountDebounceMs(): number {
    return this.options.audienceCountDebounceMs ?? 400;
  }

  /** A label with its placeholders filled in. */
  text(key: PushCampaignLabelKey, values?: Record<string, string | number>): string {
    return formatLabel(this.labels[key], values);
  }

  number(value: number | null | undefined): string {
    if (value === null || value === undefined) return this.labels.dash;
    return new Intl.NumberFormat(this.options.locale).format(value);
  }

  /** A UTC time shown in the configured time zone. */
  dateTime(utcIso: string | null | undefined, timeZone: string): string {
    if (!utcIso) return this.labels.dash;
    const format = this.options.dateFormat;
    if (typeof format === 'function') return format(utcIso, timeZone);
    const date = new Date(utcIso);
    if (Number.isNaN(date.getTime())) return utcIso;
    return new Intl.DateTimeFormat(this.options.locale, {
      ...(format ?? DEFAULT_DATE_FORMAT),
      timeZone,
    }).format(date);
  }

  /** A calendar date (`YYYY-MM-DD`), shown without a time. */
  calendarDate(isoDate: string): string {
    const [year, month, day] = isoDate.split('-').map(Number);
    if (!year || !month || !day) return isoDate;
    return new Intl.DateTimeFormat(this.options.locale, {
      day: 'numeric',
      month: 'short',
      year: 'numeric',
      timeZone: 'UTC',
    }).format(new Date(Date.UTC(year, month - 1, day)));
  }

  /** What a configured link opens, for the editor and preview. */
  linkTarget(link: PushLinkOption): string {
    return this.options.linkResolver ? this.options.linkResolver(link) : link.path;
  }

  bytes(value: number): string {
    if (value >= 1024 * 1024) return `${this.trim(value / (1024 * 1024))} MB`;
    if (value >= 1024) return `${this.trim(value / 1024)} KB`;
    return `${value} bytes`;
  }

  private trim(value: number): string {
    return new Intl.NumberFormat(this.options.locale, { maximumFractionDigits: 1 }).format(value);
  }
}
