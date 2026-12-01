import { HttpClient, HttpParams, HttpResourceRequest } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { PushApiRoutes } from '@hexta/push-campaigns-core';
import { Observable } from 'rxjs';
import {
  AudienceCount,
  AudienceCountRequest,
  Campaign,
  CampaignRequest,
  CampaignStatus,
  ImageUploadResult,
  ScheduleRequest,
  TestSendResult,
} from './models';
import { PushCampaignsSettings } from './options';
import { pushCampaignsNotConfigured } from './not-configured';

/**
 * Calls of the HTTP API (docs/http-api.md). Reads that the pages show use `httpResource` with the requests from
 * {@link PushCampaignsApi.read}; changes go through the methods here. Every request carries the configured headers
 * (`X-Push-Sender` when `senderHeader` is on, and any extra headers).
 */
@Injectable({ providedIn: 'root', useFactory: pushCampaignsNotConfigured })
export class PushCampaignsApi {
  private readonly http = inject(HttpClient);
  private readonly settings = inject(PushCampaignsSettings);
  /** Route addresses, shared with the React library (@hexta/push-campaigns-core). */
  private readonly routes = new PushApiRoutes(this.settings.apiBaseUrl);

  /** Full URL of a route under the configured base, e.g. `url('/config')`. */
  url(route: string): string {
    return this.routes.url(route);
  }

  /** A GET request for `httpResource`, with the configured headers. */
  read(url: string, params?: Record<string, string | number | boolean>): HttpResourceRequest {
    const request: HttpResourceRequest = { url, headers: this.settings.headers };
    if (params) request.params = params;
    return request;
  }

  configUrl(): string {
    return this.routes.config();
  }

  dimensionOptionsUrl(key: string): string {
    return this.routes.dimensionOptions(key);
  }

  festivalsUrl(year: number): string {
    return this.routes.festivals(year);
  }

  campaignUrl(id: string): string {
    return this.routes.campaign(id);
  }

  listParams(status: CampaignStatus | null, page: number, pageSize: number): HttpParams {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (status) params = params.set('status', status);
    return params;
  }

  resultsUrl(id: string): string {
    return this.routes.results(id);
  }

  /** `GET /campaigns/{id}/results.csv`. */
  resultsCsvUrl(id: string): string {
    return this.routes.resultsCsv(id);
  }

  /** The recipients as CSV, through HttpClient so the product's sign-in interceptor applies. */
  downloadResultsCsv(id: string): Observable<Blob> {
    return this.http.get(this.resultsCsvUrl(id), { responseType: 'blob', headers: this.settings.headers });
  }

  create(body: CampaignRequest): Observable<Campaign> {
    return this.http.post<Campaign>(this.url('/campaigns'), body, this.options());
  }

  update(id: string, body: CampaignRequest): Observable<Campaign> {
    return this.http.put<Campaign>(this.campaignUrl(id), body, this.options());
  }

  /**
   * Schedules (or sends now with `sendAtUtc: null`). Above the server's `confirmAudienceAbove` it answers 409 with
   * `{ confirmationNeeded, people, devices }` until sent again with `confirm: true`.
   */
  schedule(id: string, body: ScheduleRequest): Observable<Campaign> {
    return this.http.post<Campaign>(`${this.campaignUrl(id)}/schedule`, body, this.options());
  }

  cancel(id: string): Observable<unknown> {
    return this.http.post(`${this.campaignUrl(id)}/cancel`, {}, this.options());
  }

  duplicate(id: string): Observable<Campaign> {
    return this.http.post<Campaign>(`${this.campaignUrl(id)}/duplicate`, {}, this.options());
  }

  delete(id: string): Observable<unknown> {
    return this.http.delete(this.campaignUrl(id), this.options());
  }

  testSend(id: string): Observable<TestSendResult> {
    return this.http.post<TestSendResult>(`${this.campaignUrl(id)}/test`, {}, this.options());
  }

  countAudience(body: AudienceCountRequest): Observable<AudienceCount> {
    return this.http.post<AudienceCount>(this.url('/audience/count'), body, this.options());
  }

  /** `POST /images` (multipart, field `file`, and `theme`); the result's `key` is what the campaign keeps. */
  uploadImage(file: File, theme: 'light' | 'dark' = 'light'): Observable<ImageUploadResult> {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('theme', theme);
    return this.http.post<ImageUploadResult>(this.url('/images'), form, this.options());
  }

  private options(): { headers: Record<string, string> } {
    return { headers: this.settings.headers };
  }
}
