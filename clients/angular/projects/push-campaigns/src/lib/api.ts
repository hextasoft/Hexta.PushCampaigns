import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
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

/**
 * Calls of the HTTP API (docs/http-api.md). Reads that the pages show use `httpResource` with the URLs from
 * {@link PushCampaignsApi.url}; changes go through the methods here.
 */
@Injectable({ providedIn: 'root' })
export class PushCampaignsApi {
  private readonly http = inject(HttpClient);
  private readonly settings = inject(PushCampaignsSettings);

  /** Full URL of a route under the configured base, e.g. `url('/config')`. */
  url(route: string): string {
    return `${this.settings.apiBaseUrl}${route}`;
  }

  configUrl(): string {
    return this.url('/config');
  }

  dimensionOptionsUrl(key: string): string {
    return this.url(`/dimensions/${encodeURIComponent(key)}/options`);
  }

  festivalsUrl(year: number): string {
    return this.url(`/festivals?year=${year}`);
  }

  campaignUrl(id: string): string {
    return this.url(`/campaigns/${encodeURIComponent(id)}`);
  }

  listParams(status: CampaignStatus | null, page: number, pageSize: number): HttpParams {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (status) params = params.set('status', status);
    return params;
  }

  resultsUrl(id: string): string {
    return `${this.campaignUrl(id)}/results`;
  }

  /** `GET /campaigns/{id}/results.csv`. */
  resultsCsvUrl(id: string): string {
    return `${this.campaignUrl(id)}/results.csv`;
  }

  /** The recipients as CSV, through HttpClient so the product's sign-in interceptor applies. */
  downloadResultsCsv(id: string): Observable<Blob> {
    return this.http.get(this.resultsCsvUrl(id), { responseType: 'blob' });
  }

  create(body: CampaignRequest): Observable<Campaign> {
    return this.http.post<Campaign>(this.url('/campaigns'), body);
  }

  update(id: string, body: CampaignRequest): Observable<Campaign> {
    return this.http.put<Campaign>(this.campaignUrl(id), body);
  }

  schedule(id: string, body: ScheduleRequest): Observable<Campaign> {
    return this.http.post<Campaign>(`${this.campaignUrl(id)}/schedule`, body);
  }

  cancel(id: string): Observable<unknown> {
    return this.http.post(`${this.campaignUrl(id)}/cancel`, {});
  }

  duplicate(id: string): Observable<Campaign> {
    return this.http.post<Campaign>(`${this.campaignUrl(id)}/duplicate`, {});
  }

  delete(id: string): Observable<unknown> {
    return this.http.delete(this.campaignUrl(id));
  }

  testSend(id: string): Observable<TestSendResult> {
    return this.http.post<TestSendResult>(`${this.campaignUrl(id)}/test`, {});
  }

  countAudience(body: AudienceCountRequest): Observable<AudienceCount> {
    return this.http.post<AudienceCount>(this.url('/audience/count'), body);
  }

  uploadImage(file: File): Observable<ImageUploadResult> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<ImageUploadResult>(this.url('/images'), form);
  }
}
