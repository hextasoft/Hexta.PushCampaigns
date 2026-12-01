import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { PushCampaignsApi } from './api';
import { providePushCampaigns } from './options';
import { sampleCampaign } from './testing/fixtures';

describe('PushCampaignsApi (routes and bodies of docs/http-api.md)', () => {
  let api: PushCampaignsApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        providePushCampaigns({ apiBaseUrl: '/api/push/', sender: 'platform' }),
      ],
    });
    api = TestBed.inject(PushCampaignsApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('builds read URLs under the base (trailing slash trimmed)', () => {
    expect(api.configUrl()).toBe('/api/push/config');
    expect(api.dimensionOptionsUrl('shop type')).toBe('/api/push/dimensions/shop%20type/options');
    expect(api.festivalsUrl(2027)).toBe('/api/push/festivals?year=2027');
    expect(api.campaignUrl('c-1')).toBe('/api/push/campaigns/c-1');
    expect(api.resultsUrl('c-1')).toBe('/api/push/campaigns/c-1/results');
    expect(api.listParams('sent', 2, 20).toString()).toBe('page=2&pageSize=20&status=sent');
    expect(api.listParams(null, 1, 20).toString()).toBe('page=1&pageSize=20');
  });

  it('creates and updates with the campaign request body', async () => {
    const campaign = sampleCampaign();
    const body = { name: campaign.name, content: campaign.content, audience: campaign.audience, festival: campaign.festival };

    const created = firstValueFrom(api.create(body));
    const createRequest = http.expectOne('/api/push/campaigns');
    expect(createRequest.request.method).toBe('POST');
    expect(createRequest.request.body).toEqual(body);
    createRequest.flush(campaign, { status: 201, statusText: 'Created' });
    expect((await created).id).toBe('c-1');

    const updated = firstValueFrom(api.update('c-1', body));
    const updateRequest = http.expectOne('/api/push/campaigns/c-1');
    expect(updateRequest.request.method).toBe('PUT');
    expect(updateRequest.request.body).toEqual(body);
    updateRequest.flush(campaign);
    await updated;
  });

  it('schedules with sendAtUtc, null meaning now', async () => {
    const later = firstValueFrom(api.schedule('c-1', { sendAtUtc: '2027-01-14T03:30:00Z' }));
    const request = http.expectOne('/api/push/campaigns/c-1/schedule');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ sendAtUtc: '2027-01-14T03:30:00Z' });
    request.flush(sampleCampaign());
    await later;

    const now = firstValueFrom(api.schedule('c-1', { sendAtUtc: null }));
    http.expectOne('/api/push/campaigns/c-1/schedule').flush(sampleCampaign());
    await now;
  });

  it('cancels, duplicates, deletes and test-sends', async () => {
    const cancel = firstValueFrom(api.cancel('c-1'));
    const cancelRequest = http.expectOne({ method: 'POST', url: '/api/push/campaigns/c-1/cancel' });
    cancelRequest.flush(null);
    await cancel;

    const duplicate = firstValueFrom(api.duplicate('c-1'));
    http.expectOne({ method: 'POST', url: '/api/push/campaigns/c-1/duplicate' }).flush({ ...sampleCampaign(), id: 'c-2' });
    expect((await duplicate).id).toBe('c-2');

    const remove = firstValueFrom(api.delete('c-1'), { defaultValue: null });
    http.expectOne({ method: 'DELETE', url: '/api/push/campaigns/c-1' }).flush(null, { status: 204, statusText: 'No Content' });
    await remove;

    const test = firstValueFrom(api.testSend('c-1'));
    http.expectOne({ method: 'POST', url: '/api/push/campaigns/c-1/test' }).flush({ devices: 2, sent: 2, failed: 0 });
    expect(await test).toEqual({ devices: 2, sent: 2, failed: 0 });
  });

  it('counts the audience with conditions and devices', async () => {
    const body = { conditions: [{ key: 'state', op: 'in' as const, values: ['33'] }], devices: ['android' as const] };
    const count = firstValueFrom(api.countAudience(body));
    const request = http.expectOne({ method: 'POST', url: '/api/push/audience/count' });
    expect(request.request.body).toEqual(body);
    request.flush({ people: 10, devices: 12, skippedOptedOut: 1, skippedCap: 2 });
    expect(await count).toEqual({ people: 10, devices: 12, skippedOptedOut: 1, skippedCap: 2 });
  });

  it('uploads one picture as multipart', async () => {
    const file = new File([new Uint8Array([1, 2, 3])], 'offer.png', { type: 'image/png' });
    const upload = firstValueFrom(api.uploadImage(file, 'dark'));
    const request = http.expectOne({ method: 'POST', url: '/api/push/images' });
    expect(request.request.body).toBeInstanceOf(FormData);
    const form = request.request.body as FormData;
    expect([...form.keys()]).toEqual(['file', 'theme']);
    expect((form.get('file') as File).name).toBe('offer.png');
    expect(form.get('theme')).toBe('dark');
    request.flush({ key: 'campaigns/2026/12/o.jpg', url: 'https://cdn.example.com/offer.png', theme: 'dark', warnings: [] });
    expect(await upload).toMatchObject({ key: 'campaigns/2026/12/o.jpg', url: 'https://cdn.example.com/offer.png' });
  });

  it('sends the sender header and extra headers when configured', () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'tenant', senderHeader: true, headers: { 'X-Dev-User': 'p01' } }),
      ],
    });
    const withHeaders = TestBed.inject(PushCampaignsApi);
    const controller = TestBed.inject(HttpTestingController);
    void firstValueFrom(withHeaders.cancel('c-1'));
    const request = controller.expectOne('/api/push/campaigns/c-1/cancel');
    expect(request.request.headers.get('X-Push-Sender')).toBe('tenant');
    expect(request.request.headers.get('X-Dev-User')).toBe('p01');
    expect(withHeaders.read('/api/push/config')).toEqual({
      url: '/api/push/config',
      headers: { 'X-Dev-User': 'p01', 'X-Push-Sender': 'tenant' },
    });
    request.flush(null);
  });
});

describe('providePushCampaigns', () => {
  it('needs a base URL and a known sender', () => {
    expect(() => providePushCampaigns({ apiBaseUrl: '', sender: 'platform' })).toThrow(/apiBaseUrl/);
    expect(() => providePushCampaigns({ apiBaseUrl: '/x', sender: 'shop' as never })).toThrow(/sender/);
  });
});
