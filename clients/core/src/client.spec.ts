import { PushApiRoutes, PushCampaignsClient } from './client';
import { PushApiError, confirmationNeeded, isAbortError, isConflict, problemMessages } from './problem';
import { sampleCampaign } from './testing/fixtures';

interface Call {
  url: string;
  method: string;
  headers: Record<string, string>;
  body: unknown;
  credentials: RequestCredentials | undefined;
}

/** A fetch that records each call and answers with the next queued response. */
function fakeFetch(...responses: Response[]) {
  const calls: Call[] = [];
  const fetcher = async (input: RequestInfo | URL, init: RequestInit = {}): Promise<Response> => {
    const body = init.body;
    calls.push({
      url: String(input),
      method: init.method ?? 'GET',
      headers: init.headers as Record<string, string>,
      body: typeof body === 'string' ? JSON.parse(body) : body,
      credentials: init.credentials,
    });
    if (init.signal?.aborted) throw new DOMException('Aborted', 'AbortError');
    return responses.shift() ?? new Response(null, { status: 204 });
  };
  return { calls, fetcher: fetcher as typeof fetch };
}

const json = (value: unknown, status = 200) =>
  new Response(JSON.stringify(value), { status, headers: { 'Content-Type': 'application/json' } });

describe('PushApiRoutes (routes of docs/http-api.md)', () => {
  it('builds every route under the base (trailing slash trimmed)', () => {
    const routes = new PushApiRoutes('/api/push/');
    expect(routes.config()).toBe('/api/push/config');
    expect(routes.dimensionOptions('shop type')).toBe('/api/push/dimensions/shop%20type/options');
    expect(routes.festivals(2027)).toBe('/api/push/festivals?year=2027');
    expect(routes.campaigns({ status: 'sent', page: 2, pageSize: 20 })).toBe('/api/push/campaigns?page=2&pageSize=20&status=sent');
    expect(routes.campaigns({ page: 1, pageSize: 20 })).toBe('/api/push/campaigns?page=1&pageSize=20');
    expect(routes.campaign('c-1')).toBe('/api/push/campaigns/c-1');
    expect(routes.results('c-1')).toBe('/api/push/campaigns/c-1/results');
    expect(routes.recipients('c-1', { page: 2, status: 'opened' })).toBe('/api/push/campaigns/c-1/results?details=true&page=2&status=opened');
    expect(routes.resultsCsv('c-1')).toBe('/api/push/campaigns/c-1/results.csv');
    expect(routes.resultsCsv('c-1', 'failed')).toBe('/api/push/campaigns/c-1/results.csv?status=failed');
  });
});

describe('PushCampaignsClient', () => {
  it('creates, updates and schedules with the bodies of the HTTP API', async () => {
    const campaign = sampleCampaign();
    const { calls, fetcher } = fakeFetch(json(campaign, 201), json(campaign), json(campaign));
    const client = new PushCampaignsClient({ apiBaseUrl: '/api/push', fetch: fetcher });
    const body = { name: campaign.name, content: campaign.content, audience: campaign.audience, festival: campaign.festival };

    expect((await client.createCampaign(body)).id).toBe('c-1');
    await client.updateCampaign('c-1', body);
    await client.scheduleCampaign('c-1', { sendAtUtc: null });

    expect(calls.map((call) => [call.method, call.url])).toEqual([
      ['POST', '/api/push/campaigns'],
      ['PUT', '/api/push/campaigns/c-1'],
      ['POST', '/api/push/campaigns/c-1/schedule'],
    ]);
    expect(calls[0]!.body).toEqual(body);
    expect(calls[2]!.body).toEqual({ sendAtUtc: null });
    expect(calls[0]!.headers['Content-Type']).toBe('application/json');
    expect(calls[0]!.credentials).toBe('same-origin');
  });

  it('cancels, duplicates, deletes, test-sends and counts', async () => {
    const { calls, fetcher } = fakeFetch(
      new Response(null, { status: 204 }),
      json({ ...sampleCampaign(), id: 'c-2' }, 201),
      new Response(null, { status: 204 }),
      json({ devices: 2, sent: 2, failed: 0 }),
      json({ people: 12, devices: 15, skippedOptedOut: 1, skippedCap: 0 }),
    );
    const client = new PushCampaignsClient({ apiBaseUrl: '/api/push', fetch: fetcher });
    await client.cancelCampaign('c-1');
    expect((await client.duplicateCampaign('c-1')).id).toBe('c-2');
    expect(await client.deleteCampaign('c-1')).toBeUndefined();
    expect((await client.testSend('c-1')).sent).toBe(2);
    expect((await client.countAudience({ devices: ['android'], conditions: [] })).people).toBe(12);
    expect(calls.map((call) => `${call.method} ${call.url}`)).toEqual([
      'POST /api/push/campaigns/c-1/cancel',
      'POST /api/push/campaigns/c-1/duplicate',
      'DELETE /api/push/campaigns/c-1',
      'POST /api/push/campaigns/c-1/test',
      'POST /api/push/audience/count',
    ]);
  });

  it('uploads a picture as multipart with its theme', async () => {
    const { calls, fetcher } = fakeFetch(json({ key: 'k.jpg', url: 'https://cdn/k.jpg' }, 201));
    const client = new PushCampaignsClient({ apiBaseUrl: '/api/push', fetch: fetcher });
    const result = await client.uploadImage(new File(['x'], 'pongal.jpg', { type: 'image/jpeg' }), 'dark');
    expect(result.key).toBe('k.jpg');
    const form = calls[0]!.body as FormData;
    expect(form).toBeInstanceOf(FormData);
    expect((form.get('file') as File).name).toBe('pongal.jpg');
    expect(form.get('theme')).toBe('dark');
    expect(calls[0]!.headers['Content-Type']).toBeUndefined();
  });

  it('sends the sender header, fixed or computed headers, and the credentials mode', async () => {
    const { calls, fetcher } = fakeFetch(json({}), json({}));
    let token = 'one';
    const client = new PushCampaignsClient({
      apiBaseUrl: 'https://api.example.com/api/push',
      sender: 'tenant',
      senderHeader: true,
      headers: async () => ({ Authorization: `Bearer ${token}` }),
      credentials: 'include',
      fetch: fetcher,
    });
    await client.getConfig();
    token = 'two';
    await client.getConfig();
    expect(calls[0]!.headers).toMatchObject({ Authorization: 'Bearer one', 'X-Push-Sender': 'tenant' });
    expect(calls[1]!.headers['Authorization']).toBe('Bearer two');
    expect(calls[1]!.credentials).toBe('include');
  });

  it('turns problem responses into errors with the server’s words and the 409 confirmation', async () => {
    const { fetcher } = fakeFetch(
      json({ title: 'One or more validation errors occurred.', errors: { campaign: ['Write a title in தமிழ்.', 'Pick a device.'] } }, 400),
      json({ title: 'Confirm', confirmationNeeded: true, people: 12480, devices: 15001 }, 409),
      new Response('Bad gateway', { status: 502 }),
    );
    const client = new PushCampaignsClient({ apiBaseUrl: '/api/push', fetch: fetcher });

    const invalid = await client.createCampaign({} as never).catch((error: unknown) => error);
    expect(invalid).toBeInstanceOf(PushApiError);
    expect(problemMessages(invalid)).toEqual(['Write a title in தமிழ்.', 'Pick a device.']);

    const large = await client.scheduleCampaign('c-1', { sendAtUtc: null }).catch((error: unknown) => error);
    expect(isConflict(large)).toBe(true);
    expect(confirmationNeeded(large)).toEqual({ confirmationNeeded: true, people: 12480, devices: 15001 });

    const gateway = await client.getConfig().catch((error: unknown) => error);
    expect((gateway as PushApiError).status).toBe(502);
    expect(problemMessages(gateway)).toEqual([]);
    expect(confirmationNeeded(gateway)).toBeNull();
  });

  it('stops when aborted, and reports a network failure as status 0', async () => {
    const { fetcher } = fakeFetch();
    const client = new PushCampaignsClient({ apiBaseUrl: '/api/push', fetch: fetcher });
    const controller = new AbortController();
    controller.abort();
    const aborted = await client.getConfig({ signal: controller.signal }).catch((error: unknown) => error);
    expect(isAbortError(aborted)).toBe(true);

    const offline = new PushCampaignsClient({
      apiBaseUrl: '/api/push',
      fetch: (async () => {
        throw new TypeError('Failed to fetch');
      }) as typeof fetch,
    });
    const failed = await offline.getConfig().catch((error: unknown) => error);
    expect((failed as PushApiError).status).toBe(0);
  });

  it('reads the report, the people and the CSV', async () => {
    const { calls, fetcher } = fakeFetch(
      json({ status: 'sent' }),
      json({ items: [], total: 0, page: 2, pageSize: 50 }),
      new Response('Name,Reference\n', { status: 200, headers: { 'Content-Type': 'text/csv' } }),
    );
    const client = new PushCampaignsClient({ apiBaseUrl: '/api/push', fetch: fetcher });
    await client.getResults('c-1');
    await client.getRecipients('c-1', { page: 2, status: 'delivered' });
    const csv = await client.downloadResultsCsv('c-1');
    expect(await csv.text()).toBe('Name,Reference\n');
    expect(calls.map((call) => call.url)).toEqual([
      '/api/push/campaigns/c-1/results',
      '/api/push/campaigns/c-1/results?details=true&page=2&status=delivered',
      '/api/push/campaigns/c-1/results.csv',
    ]);
  });

  it('registers and removes devices, and reads and changes preferences', async () => {
    const { calls, fetcher } = fakeFetch(
      new Response(null, { status: 204 }),
      new Response(null, { status: 204 }),
      json({ offers: true, language: null, timeZone: null }),
      new Response(null, { status: 204 }),
    );
    const client = new PushCampaignsClient({ apiBaseUrl: '/api/push', fetch: fetcher });
    const subscription = { endpoint: 'https://push.example/1', p256dh: 'p', auth: 'a' };
    await client.registerDevice({ platform: 'browser', language: 'ta-IN', timeZone: 'Asia/Kolkata', subscription });
    await client.unregisterDevice({ subscription });
    expect((await client.getPreferences()).offers).toBe(true);
    await client.updatePreferences({ offers: false });
    expect(calls.map((call) => `${call.method} ${call.url}`)).toEqual([
      'PUT /api/push/devices',
      'DELETE /api/push/devices',
      'GET /api/push/preferences',
      'PUT /api/push/preferences',
    ]);
    expect(calls[0]!.body).toEqual({ platform: 'browser', language: 'ta-IN', timeZone: 'Asia/Kolkata', subscription });
    expect(calls[3]!.body).toEqual({ offers: false });
  });

  it('needs a base URL', () => {
    expect(() => new PushCampaignsClient({ apiBaseUrl: '' })).toThrow(/apiBaseUrl/);
  });
});
