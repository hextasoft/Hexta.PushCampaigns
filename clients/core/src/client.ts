import {
  AudienceCount,
  AudienceCountRequest,
  Campaign,
  CampaignListItem,
  CampaignRequest,
  CampaignResults,
  CampaignStatus,
  DeviceRegistration,
  DeviceRemoval,
  Festival,
  ImageUploadResult,
  PushEditorConfig,
  PushOption,
  PushPage,
  PushPreferences,
  PushReceipt,
  PushSenderKind,
  RecipientResult,
  RecipientStatus,
  ScheduleRequest,
  TestSendResult,
} from './models';
import { PushApiError } from './problem';
import { pushRequestHeaders } from './settings';

/** Where every route of docs/http-api.md lives under the base the product mapped (`MapPushCampaigns("/api/push")`). */
export class PushApiRoutes {
  readonly base: string;

  constructor(apiBaseUrl: string) {
    this.base = apiBaseUrl.replace(/\/+$/, '');
  }

  /** Full URL of a route under the base, e.g. `url('/config')`. */
  url(route: string): string {
    return `${this.base}${route}`;
  }

  config(): string {
    return this.url('/config');
  }

  dimensionOptions(key: string): string {
    return this.url(`/dimensions/${encodeURIComponent(key)}/options`);
  }

  festivals(year: number): string {
    return this.url(`/festivals?year=${year}`);
  }

  /** `GET /campaigns?page=&pageSize=&status=`. */
  campaigns(query?: { status?: CampaignStatus | null; page?: number; pageSize?: number }): string {
    if (!query) return this.url('/campaigns');
    const params = new URLSearchParams();
    if (query.page !== undefined) params.set('page', String(query.page));
    if (query.pageSize !== undefined) params.set('pageSize', String(query.pageSize));
    if (query.status) params.set('status', query.status);
    const text = params.toString();
    return this.url(`/campaigns${text ? `?${text}` : ''}`);
  }

  campaign(id: string): string {
    return this.url(`/campaigns/${encodeURIComponent(id)}`);
  }

  results(id: string): string {
    return `${this.campaign(id)}/results`;
  }

  /** `GET /campaigns/{id}/results?details=true&page=&status=&pageSize=`. */
  recipients(id: string, query: { status?: RecipientStatus | null; page?: number; pageSize?: number } = {}): string {
    const params = new URLSearchParams({ details: 'true' });
    if (query.page !== undefined) params.set('page', String(query.page));
    if (query.status) params.set('status', query.status);
    if (query.pageSize !== undefined) params.set('pageSize', String(query.pageSize));
    return `${this.results(id)}?${params.toString()}`;
  }

  /** `GET /campaigns/{id}/results.csv?status=`. */
  resultsCsv(id: string, status?: RecipientStatus | null): string {
    return `${this.campaign(id)}/results.csv${status ? `?status=${encodeURIComponent(status)}` : ''}`;
  }

  images(): string {
    return this.url('/images');
  }

  audienceCount(): string {
    return this.url('/audience/count');
  }

  devices(): string {
    return this.url('/devices');
  }

  preferences(): string {
    return this.url('/preferences');
  }
}

/** Headers for every request: fixed, or worked out per request (for example a fresh sign-in token). */
export type PushHeadersSource =
  | Record<string, string>
  | (() => Record<string, string> | Promise<Record<string, string>>);

export interface PushClientOptions {
  /** Where the product mounted the endpoints, e.g. `/api/push` or `https://api.example.com/api/push`. */
  apiBaseUrl: string;
  /** With `senderHeader`, sent as `X-Push-Sender`. */
  sender?: PushSenderKind;
  /** Send `X-Push-Sender: <sender>` with every request (see the HTTP API's "Choosing the sender"). */
  senderHeader?: boolean;
  /** Extra headers for every request, e.g. `{ Authorization: 'Bearer …' }` or a function returning them. */
  headers?: PushHeadersSource;
  /**
   * `fetch` credentials mode. Default `same-origin` (the browser's own cookies for the product's own address); use
   * `include` when the API is on another origin and signs in with cookies.
   */
  credentials?: RequestCredentials;
  /** A `fetch` to use instead of the global one (tests, or a product's own wrapper). */
  fetch?: typeof fetch;
}

/** Options of one call. */
export interface PushRequestOptions {
  /** Stops the call (the promise rejects with an `AbortError`). */
  signal?: AbortSignal;
}

/**
 * The endpoints of `Hexta.PushCampaigns.AspNetCore` (docs/http-api.md) over `fetch`. Every call carries the
 * configured headers; failures reject with {@link PushApiError} (status and problem body). No framework needed.
 *
 * ```ts
 * const client = new PushCampaignsClient({ apiBaseUrl: '/api/push', headers: () => ({ Authorization: `Bearer ${token()}` }) });
 * const config = await client.getConfig();
 * ```
 */
export class PushCampaignsClient {
  readonly routes: PushApiRoutes;
  private readonly options: PushClientOptions;

  constructor(options: PushClientOptions) {
    if (!options?.apiBaseUrl) throw new Error('PushCampaignsClient: apiBaseUrl is required.');
    this.options = options;
    this.routes = new PushApiRoutes(options.apiBaseUrl);
  }

  // ---- Editor setup -------------------------------------------------------------------------------------------

  getConfig(request?: PushRequestOptions): Promise<PushEditorConfig> {
    return this.send('GET', this.routes.config(), undefined, request);
  }

  getDimensionOptions(key: string, request?: PushRequestOptions): Promise<PushOption[]> {
    return this.send('GET', this.routes.dimensionOptions(key), undefined, request);
  }

  getFestivals(year: number, request?: PushRequestOptions): Promise<Festival[]> {
    return this.send('GET', this.routes.festivals(year), undefined, request);
  }

  // ---- Campaigns ----------------------------------------------------------------------------------------------

  listCampaigns(
    query: { status?: CampaignStatus | null; page?: number; pageSize?: number } = {},
    request?: PushRequestOptions,
  ): Promise<PushPage<CampaignListItem>> {
    return this.send('GET', this.routes.campaigns({ page: query.page ?? 1, pageSize: query.pageSize ?? 20, status: query.status }), undefined, request);
  }

  getCampaign(id: string, request?: PushRequestOptions): Promise<Campaign> {
    return this.send('GET', this.routes.campaign(id), undefined, request);
  }

  createCampaign(body: CampaignRequest, request?: PushRequestOptions): Promise<Campaign> {
    return this.send('POST', this.routes.campaigns(), body, request);
  }

  updateCampaign(id: string, body: CampaignRequest, request?: PushRequestOptions): Promise<Campaign> {
    return this.send('PUT', this.routes.campaign(id), body, request);
  }

  /**
   * Schedules (or sends now with `sendAtUtc: null`). Above the server's `confirmAudienceAbove` it rejects with a 409
   * whose body is `{ confirmationNeeded, people, devices }` until sent again with `confirm: true`
   * (see `confirmationNeeded(error)`).
   */
  scheduleCampaign(id: string, body: ScheduleRequest, request?: PushRequestOptions): Promise<Campaign> {
    return this.send('POST', `${this.routes.campaign(id)}/schedule`, body, request);
  }

  cancelCampaign(id: string, request?: PushRequestOptions): Promise<unknown> {
    return this.send('POST', `${this.routes.campaign(id)}/cancel`, {}, request);
  }

  duplicateCampaign(id: string, request?: PushRequestOptions): Promise<Campaign> {
    return this.send('POST', `${this.routes.campaign(id)}/duplicate`, {}, request);
  }

  deleteCampaign(id: string, request?: PushRequestOptions): Promise<void> {
    return this.send('DELETE', this.routes.campaign(id), undefined, request);
  }

  /** Sends the campaign to the caller's own devices (never counted). */
  testSend(id: string, request?: PushRequestOptions): Promise<TestSendResult> {
    return this.send('POST', `${this.routes.campaign(id)}/test`, {}, request);
  }

  countAudience(body: AudienceCountRequest, request?: PushRequestOptions): Promise<AudienceCount> {
    return this.send('POST', this.routes.audienceCount(), body, request);
  }

  /** `POST /images` (multipart: the file in `file`, and `theme`); the result's `key` is what the campaign keeps. */
  uploadImage(file: Blob, theme: 'light' | 'dark' = 'light', request?: PushRequestOptions): Promise<ImageUploadResult> {
    const form = new FormData();
    const name = (file as File).name || `push-${theme}.jpg`;
    form.append('file', file, name);
    form.append('theme', theme);
    return this.send('POST', this.routes.images(), form, request);
  }

  // ---- Delivery report ----------------------------------------------------------------------------------------

  getResults(id: string, request?: PushRequestOptions): Promise<CampaignResults> {
    return this.send('GET', this.routes.results(id), undefined, request);
  }

  getRecipients(
    id: string,
    query: { status?: RecipientStatus | null; page?: number; pageSize?: number } = {},
    request?: PushRequestOptions,
  ): Promise<PushPage<RecipientResult>> {
    return this.send('GET', this.routes.recipients(id, { page: 1, ...query }), undefined, request);
  }

  /** The people as CSV (names and references only), with the same headers as every call. */
  downloadResultsCsv(id: string, status?: RecipientStatus | null, request?: PushRequestOptions): Promise<Blob> {
    return this.send('GET', this.routes.resultsCsv(id, status), undefined, request, 'blob');
  }

  // ---- Devices and preferences (apps and browsers) ------------------------------------------------------------

  registerDevice(body: DeviceRegistration, request?: PushRequestOptions): Promise<void> {
    return this.send('PUT', this.routes.devices(), body, request);
  }

  unregisterDevice(body: DeviceRemoval, request?: PushRequestOptions): Promise<void> {
    return this.send('DELETE', this.routes.devices(), body, request);
  }

  getPreferences(request?: PushRequestOptions): Promise<PushPreferences> {
    return this.send('GET', this.routes.preferences(), undefined, request);
  }

  /** Changes only the fields given (`null` clears). */
  updatePreferences(changes: Partial<PushPreferences>, request?: PushRequestOptions): Promise<unknown> {
    return this.send('PUT', this.routes.preferences(), changes, request);
  }

  reportOpened(receipt: PushReceipt, request?: PushRequestOptions): Promise<void> {
    return this.send('POST', this.routes.url('/opened'), receipt, request);
  }

  reportDelivered(receipt: PushReceipt, request?: PushRequestOptions): Promise<void> {
    return this.send('POST', this.routes.url('/delivered'), receipt, request);
  }

  // ---- Plumbing -----------------------------------------------------------------------------------------------

  /** The headers every call carries (sender header and the configured ones). */
  async headers(): Promise<Record<string, string>> {
    const source = this.options.headers;
    const extra = typeof source === 'function' ? await source() : (source ?? {});
    return pushRequestHeaders({
      headers: extra,
      senderHeader: this.options.senderHeader,
      sender: this.options.sender ?? 'platform',
    });
  }

  /** A GET of any route under the base, as JSON (for routes a product added next to the package's). */
  get<T>(url: string, request?: PushRequestOptions): Promise<T> {
    return this.send('GET', url, undefined, request);
  }

  private async send<T>(
    method: string,
    url: string,
    body: unknown,
    request: PushRequestOptions | undefined,
    as: 'json' | 'blob' = 'json',
  ): Promise<T> {
    const headers: Record<string, string> = { Accept: as === 'blob' ? 'text/csv, */*' : 'application/json', ...(await this.headers()) };
    let payload: BodyInit | undefined;
    if (body instanceof FormData) payload = body;
    else if (body !== undefined) {
      headers['Content-Type'] = 'application/json';
      payload = JSON.stringify(body);
    }
    const fetcher = this.options.fetch ?? globalThis.fetch.bind(globalThis);
    let response: Response;
    try {
      response = await fetcher(url, {
        method,
        headers,
        body: payload,
        credentials: this.options.credentials ?? 'same-origin',
        signal: request?.signal,
      });
    } catch (error) {
      if ((error as { name?: string })?.name === 'AbortError') throw error;
      throw new PushApiError(0, null, (error as Error)?.message);
    }
    if (!response.ok) throw new PushApiError(response.status, await readBody(response));
    if (as === 'blob') return (await response.blob()) as T;
    if (response.status === 204) return undefined as T;
    return (await readBody(response)) as T;
  }
}

async function readBody(response: Response): Promise<unknown> {
  const text = await response.text().catch(() => '');
  if (!text) return null;
  const type = response.headers.get('content-type') ?? '';
  if (type.includes('json')) {
    try {
      return JSON.parse(text);
    } catch {
      return text;
    }
  }
  return text;
}
