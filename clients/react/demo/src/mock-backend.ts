import type {
  AudienceCountRequest,
  Campaign,
  CampaignListItem,
  CampaignRequest,
  CampaignResults,
  Festival,
  PushEditorConfig,
  PushOption,
  RecipientResult,
  ScheduleRequest,
} from '@hexta/push-campaigns-react';

/**
 * A pretend server for the demo, as in the Angular demo (`projects/demo/src/app/mock-backend.ts`): answers every route
 * of docs/http-api.md from memory, so the pages can be tried without the .NET endpoints. Nothing leaves the browser.
 * It is a `fetch` the demo gives the provider (`<PushCampaignsProvider fetch={mockPushFetch}>`); the global `fetch`
 * is left alone.
 */
export const MOCK_BASE = '/api/push';

const config: PushEditorConfig = {
  sender: 'platform',
  timeZone: 'Asia/Kolkata',
  quietHours: { from: '21:00', to: '09:00' },
  weeklyCap: 2,
  weeklyCapPerTenant: null,
  defaultLanguage: 'en',
  languages: [
    { code: 'en', name: 'English', direction: 'ltr' },
    { code: 'hi', name: 'हिन्दी', direction: 'ltr' },
    { code: 'ta', name: 'தமிழ்', direction: 'ltr' },
    { code: 'ar', name: 'العربية', direction: 'rtl' },
    { code: 'zh', name: '中文', direction: 'ltr' },
    { code: 'es', name: 'Español', direction: 'ltr' },
  ],
  text: { titleMax: 65, bodyMax: 240 },
  image: {
    maxBytes: 1048576,
    maxUploadBytes: 10485760,
    aspectRatio: '2:1',
    recommendedWidth: 1024,
    recommendedHeight: 512,
    types: ['image/jpeg', 'image/png', 'image/webp'],
    upload: true,
    processed: true,
  },
  devices: ['android', 'ios', 'browser'],
  dimensions: [
    { key: 'state', label: 'States', type: 'multiSelect' },
    { key: 'plan', label: 'Plan', type: 'multiSelect' },
    { key: 'role', label: 'Who', type: 'choice' },
    { key: 'lastActive', label: 'Last active', type: 'daysAgo' },
    { key: 'joined', label: 'Joined', type: 'daysAgo' },
    { key: 'language', label: 'Language', type: 'language' },
    { key: 'device', label: 'Device', type: 'device' },
  ],
  links: [
    { key: 'plan', label: 'Plan & billing', path: '/business/plan' },
    { key: 'whatsNew', label: 'What’s new', path: '/business/whats-new' },
  ],
  personalisation: [{ token: 'FirstName', fallback: 'there', fallbacks: { ta: 'நண்பரே' } }],
  confirmAudienceAbove: 1000,
  festivals: true,
};

const options: Record<string, PushOption[]> = {
  state: [
    { value: '07', label: 'Delhi' },
    { value: '09', label: 'Uttar Pradesh' },
    { value: '19', label: 'West Bengal' },
    { value: '24', label: 'Gujarat' },
    { value: '27', label: 'Maharashtra' },
    { value: '28', label: 'Andhra Pradesh' },
    { value: '29', label: 'Karnataka' },
    { value: '32', label: 'Kerala' },
    { value: '33', label: 'Tamil Nadu' },
    { value: '34', label: 'Puducherry' },
    { value: '36', label: 'Telangana' },
  ],
  plan: [
    { value: 'free', label: 'Free' },
    { value: 'silver', label: 'Silver' },
    { value: 'gold', label: 'Gold' },
  ],
  role: [
    { value: 'owners', label: 'Owners only' },
    { value: 'everyone', label: 'Owners and staff' },
  ],
};

const festivals: Record<number, Festival[]> = {
  2026: [
    { key: 'christmas', name: 'Christmas', date: '2026-12-25', states: [], dateConfirmed: true },
  ],
  2027: [
    { key: 'newYear', name: 'New Year', date: '2027-01-01', states: [], dateConfirmed: true },
    { key: 'pongal', name: 'Pongal', date: '2027-01-14', states: ['33', '34'], dateConfirmed: true },
    { key: 'makarSankranti', name: 'Makar Sankranti', date: '2027-01-14', states: ['24', '27', '29'], dateConfirmed: false },
    { key: 'republicDay', name: 'Republic Day', date: '2027-01-26', states: [], dateConfirmed: true },
  ],
};

interface Stored extends Campaign {
  createdAtUtc: string;
}

/** Uploaded pictures by key, as data URLs (the server keeps files and makes addresses when it sends). */
const pictures = new Map<string, string>();
let nextPicture = 1;

/** Responses fill `imageUrl` from the key, as the server does. */
function withAddresses(campaign: Stored): Stored {
  return {
    ...campaign,
    content: campaign.content.map((row) => ({
      ...row,
      imageUrl: (row.imageKey && pictures.get(row.imageKey)) || row.imageUrl || null,
      imageUrlDark: (row.imageKeyDark && pictures.get(row.imageKeyDark)) || row.imageUrlDark || null,
    })),
  };
}

let nextId = 4;
const campaigns: Stored[] = [
  {
    id: '1',
    name: 'Diwali 2026 – Gold offer',
    status: 'sent',
    content: [
      { language: 'en', title: 'Happy Diwali!', body: 'Gold plan at 30% off till Sunday.', imageUrl: null, link: 'plan' },
      { language: 'hi', title: 'दिवाली की शुभकामनाएँ!', body: 'गोल्ड प्लान पर 30% छूट, रविवार तक।', imageUrl: null, link: 'plan' },
    ],
    audience: { devices: ['android', 'ios', 'browser'], conditions: [{ key: 'plan', op: 'in', values: ['free', 'silver'] }] },
    scheduledAtUtc: '2026-11-08T04:30:00Z',
    sentAtUtc: '2026-11-08T04:30:00Z',
    festival: 'diwali',
    createdAtUtc: '2026-11-01T10:00:00Z',
    createdBy: 'admin',
    scheduledBy: 'admin',
    targeted: 3120,
  },
  {
    id: '2',
    name: 'New invoice themes',
    status: 'scheduled',
    content: [{ language: 'en', title: 'Fresh invoice themes', body: 'Five new themes for your bills. Try them today.', imageUrl: null, link: 'whatsNew' }],
    audience: { devices: ['android', 'ios'], conditions: [{ key: 'lastActive', op: 'withinDays', days: 30 }] },
    scheduledAtUtc: '2026-12-05T04:30:00Z',
    notBeforeUtc: '2026-12-05T04:30:00Z',
    festival: null,
    createdAtUtc: '2026-11-28T10:00:00Z',
    createdBy: 'admin',
    scheduledBy: 'admin',
  },
  {
    id: '3',
    name: 'Come back offer',
    status: 'draft',
    content: [{ language: 'en', title: 'We miss you', body: 'Your shop is waiting. Silver free for a month.', imageUrl: null, link: null }],
    audience: { devices: ['android'], conditions: [{ key: 'lastActive', op: 'olderThanDays', days: 60 }] },
    scheduledAtUtc: null,
    festival: null,
    createdAtUtc: '2026-11-30T10:00:00Z',
    createdBy: 'admin',
  },
];

function countFor(request: AudienceCountRequest) {
  let people = 12480;
  for (const condition of request.conditions) {
    if (condition.values) people = Math.round(people * Math.min(1, 0.12 * condition.values.length + 0.05));
    if (condition.op === 'withinDays') people = Math.round(people * Math.min(1, (condition.days ?? 0) / 90));
    if (condition.op === 'olderThanDays') people = Math.round(people * 0.3);
  }
  people = Math.round(people * (request.devices.length / config.devices.length));
  return {
    people,
    devices: Math.round(people * 1.3),
    skippedOptedOut: Math.round(people * 0.04),
    skippedCap: Math.round(people * 0.02),
  };
}

function listItem(campaign: Stored): CampaignListItem {
  const audience = countFor(campaign.audience).people;
  const sent = campaign.status === 'sent' ? Math.round(audience * 0.94) : 0;
  return {
    id: campaign.id,
    name: campaign.name,
    status: campaign.status,
    scheduledAtUtc: campaign.scheduledAtUtc,
    sentAtUtc: campaign.sentAtUtc ?? null,
    audienceCount: audience,
    sent,
    delivered: Math.round(sent * 0.92),
    opened: Math.round(sent * 0.18),
  };
}

/** A sending campaign moves on a little every time its report is asked for. */
const progressById = new Map<string, number>();

function results(campaign: Stored): CampaignResults {
  const targeted = countFor(campaign.audience).people;
  let sent = listItem(campaign).sent;
  let progress: CampaignResults['progress'] = null;
  if (campaign.status === 'sending') {
    const done = Math.min(targeted, (progressById.get(campaign.id) ?? 0) + Math.ceil(targeted / 4));
    progressById.set(campaign.id, done);
    sent = done;
    progress = { done, total: targeted };
    if (done >= targeted) {
      campaign.status = 'sent';
      campaign.sentAtUtc = new Date().toISOString();
      progress = null;
    }
  }
  const rate = (part: number, whole: number) => (whole ? Math.round((part / whole) * 1000) / 10 : null);
  const counts = (share: number) => {
    const slice = Math.round(sent * share);
    const delivered = Math.round(slice * 0.92);
    const opened = Math.round(slice * 0.18);
    return {
      sent: slice,
      delivered,
      failed: Math.round(slice * 0.01),
      opened,
      deliveredRate: rate(delivered, slice),
      openedRate: rate(opened, slice),
    };
  };
  const waiting = campaign.status === 'scheduled' && !!campaign.notBeforeUtc;
  const state: CampaignResults['state'] = progress
    ? 'sending'
    : waiting
      ? 'waiting'
      : campaign.status === 'sent'
        ? 'done'
        : campaign.status === 'scheduled'
          ? 'queued'
          : campaign.status === 'cancelled'
            ? 'cancelled'
            : 'draft';
  const skipped = progress ? 0 : Math.round(sent * 0.1);
  const actions = Math.round(sent * 0.03);
  return {
    status: campaign.status,
    progress,
    state,
    nextAtUtc: waiting ? (campaign.notBeforeUtc ?? null) : null,
    archived: false,
    totals: {
      ...counts(1),
      targeted: progress ? targeted : sent + skipped,
      skipped,
      actions,
      actionsByName: actions ? { 'plan-paid': actions } : {},
    },
    skippedByReason: skipped
      ? [
          { reason: 'optedOut', count: Math.round(sent * 0.05) },
          { reason: 'noDevice', count: Math.round(sent * 0.02) },
          { reason: 'weeklyCap', count: Math.round(sent * 0.015) },
          { reason: 'noLanguage', count: Math.round(sent * 0.005) },
        ]
      : [],
    failedByReason: sent
      ? [
          { reason: 'tokenNotRegistered', count: Math.round(sent * 0.007) },
          { reason: 'providerRejected', count: Math.round(sent * 0.003) },
        ]
      : [],
    byLanguage: [
      { language: 'en', ...counts(0.7) },
      { language: 'hi', ...counts(0.3) },
    ],
    byDevice: [
      { device: 'android', ...counts(0.72) },
      { device: 'ios', ...counts(0.1) },
      { device: 'browser', ...counts(0.18) },
    ],
    byDay: [
      { date: '2026-11-08', ...counts(0.8) },
      { date: '2026-11-09', ...counts(0.2) },
    ],
    byHour: [
      { hourUtc: '2026-11-08T04:00:00Z', ...counts(0.5) },
      { hourUtc: '2026-11-08T05:00:00Z', ...counts(0.3) },
      { hourUtc: '2026-11-09T04:00:00Z', ...counts(0.2) },
    ],
  };
}

const people: RecipientResult[] = Array.from({ length: 57 }, (_, index) => {
  const status = (['delivered', 'opened', 'failed', 'skipped', 'sent'] as const)[index % 5]!;
  return {
    name: ['Priya S', 'Arjun K', 'Fatima R', 'Wei L', null][index % 5] ?? null,
    reference: `shop-${1000 + index}`,
    status,
    reason:
      status === 'failed'
        ? 'tokenNotRegistered'
        : status === 'skipped'
          ? (['optedOut', 'weeklyCap', 'noDevice'] as const)[index % 3]!
          : null,
    device: (['android', 'ios', 'browser'] as const)[index % 3]!,
    devices: [(['android', 'ios', 'browser'] as const)[index % 3]!],
    language: index % 2 ? 'hi' : 'en',
    atUtc: status === 'skipped' ? null : '2026-11-08T04:31:00Z',
  };
});

function details(page: number, status: string | null) {
  const rows = people.filter((row) => !status || row.status === status);
  const pageSize = 20;
  return { items: rows.slice((page - 1) * pageSize, page * pageSize), total: rows.length, page, pageSize };
}

/** The people as CSV: names and references only, never device tokens. */
function csv(): string {
  const lines = people.map((row) =>
    [row.name ?? '', row.reference ?? '', row.status, row.reason ?? '', row.device ?? '', row.language ?? ''].join(','),
  );
  return ['Name,Reference,Status,Reason,Device,Language', ...lines].join('\n');
}

/** A JSON answer, as the server gives it. */
function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
}

/** A problem details answer (RFC 9457), with any extra fields (the 409 confirmation adds its numbers). */
function problem(status: number, title: string, errors?: Record<string, string[]>, extensions: Record<string, unknown> = {}): Response {
  return new Response(JSON.stringify({ type: 'about:blank', title, status, detail: title, errors, ...extensions }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  });
}

function readAsDataUrl(file: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result));
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(file);
  });
}

async function handle(method: string, url: URL, body: unknown): Promise<Response> {
  const path = url.pathname.slice(MOCK_BASE.length);
  const query = (name: string) => url.searchParams.get(name);
  const find = (id: string) => campaigns.find((campaign) => campaign.id === id);
  let match: RegExpExecArray | null;

  if (method === 'GET' && path === '/config') return json(config);
  if (method === 'GET' && (match = /^\/dimensions\/([^/]+)\/options$/.exec(path))) {
    return json(options[decodeURIComponent(match[1]!)] ?? []);
  }
  if (method === 'GET' && path === '/festivals') return json(festivals[Number(query('year'))] ?? []);
  if (method === 'POST' && path === '/audience/count') return json(countFor(body as AudienceCountRequest));
  if (method === 'POST' && path === '/images') {
    const form = body instanceof FormData ? body : null;
    const file = form?.get('file');
    if (!(file instanceof Blob)) return problem(400, 'One picture file is needed.');
    const theme = form?.get('theme') === 'dark' ? 'dark' : 'light';
    const address = await readAsDataUrl(file);
    const key = `campaigns/demo/${nextPicture++}.jpg`;
    pictures.set(key, address);
    return json({ key, url: address, width: 1024, height: 512, bytes: file.size, contentType: 'image/jpeg', theme, warnings: [] }, 201);
  }

  if (path === '/campaigns' && method === 'GET') {
    const status = query('status');
    const page = Number(query('page') ?? 1);
    const pageSize = Number(query('pageSize') ?? 20);
    const rows = campaigns
      .filter((campaign) => !status || campaign.status === status)
      .sort((first, second) => second.createdAtUtc.localeCompare(first.createdAtUtc))
      .map(listItem);
    return json({ items: rows.slice((page - 1) * pageSize, page * pageSize), total: rows.length, page, pageSize });
  }
  if (path === '/campaigns' && method === 'POST') {
    const request = body as CampaignRequest | null;
    if (!request?.name) return problem(400, 'One or more validation errors occurred.', { name: ['Give the campaign a name.'] });
    const campaign: Stored = {
      ...request,
      id: String(nextId++),
      status: 'draft',
      scheduledAtUtc: null,
      createdAtUtc: new Date().toISOString(),
      createdBy: 'admin',
    };
    campaigns.push(campaign);
    return json(withAddresses(campaign), 201);
  }

  if (method === 'GET' && /^\/campaigns\/[^/]+\/results\.csv$/.test(path)) {
    return new Response(csv(), { status: 200, headers: { 'Content-Type': 'text/csv' } });
  }

  if ((match = /^\/campaigns\/([^/]+)(?:\/([a-z]+))?$/.exec(path))) {
    const campaign = find(decodeURIComponent(match[1]!));
    if (!campaign) return problem(404, 'No such campaign.');
    const action = match[2];
    if (!action && method === 'GET') return json(withAddresses(campaign));
    if (!action && method === 'PUT') {
      if (campaign.status !== 'draft' && campaign.status !== 'scheduled') return problem(409, 'The campaign is sending.');
      Object.assign(campaign, body as CampaignRequest);
      return json(withAddresses(campaign));
    }
    if (!action && method === 'DELETE') {
      if (campaign.status !== 'draft' && campaign.status !== 'cancelled') {
        return problem(409, 'Only drafts and cancelled campaigns can be deleted.');
      }
      campaigns.splice(campaigns.indexOf(campaign), 1);
      return new Response(null, { status: 204 });
    }
    if (action === 'schedule' && method === 'POST') {
      const { sendAtUtc, confirm } = body as ScheduleRequest;
      const estimate = countFor(campaign.audience);
      if (!confirm && estimate.people > (config.confirmAudienceAbove ?? 1000)) {
        const detail = `This campaign reaches about ${estimate.people} people. Send again with "confirm": true to schedule it.`;
        return problem(409, detail, undefined, { confirmationNeeded: true, people: estimate.people, devices: estimate.devices });
      }
      campaign.status = sendAtUtc ? 'scheduled' : 'sending';
      campaign.scheduledAtUtc = sendAtUtc ?? new Date().toISOString();
      campaign.scheduledBy = 'admin';
      campaign.targeted = estimate.people;
      return json(withAddresses(campaign));
    }
    if (action === 'cancel' && method === 'POST') {
      campaign.status = 'cancelled';
      return json(withAddresses(campaign));
    }
    if (action === 'duplicate' && method === 'POST') {
      const copy: Stored = {
        ...structuredClone(campaign),
        id: String(nextId++),
        name: `${campaign.name} (copy)`,
        status: 'draft',
        scheduledAtUtc: null,
        sentAtUtc: null,
        notBeforeUtc: null,
        scheduledBy: null,
        targeted: null,
        createdAtUtc: new Date().toISOString(),
        createdBy: 'admin',
      };
      campaigns.push(copy);
      return json(withAddresses(copy), 201);
    }
    if (action === 'test' && method === 'POST') return json({ devices: 2, sent: 2, failed: 0, error: null });
    if (action === 'results' && method === 'GET') {
      return query('details') === 'true' ? json(details(Number(query('page') ?? 1), query('status'))) : json(results(campaign));
    }
  }
  return problem(404, `The demo server has no ${method} ${path}.`);
}

/** Waits like a real server would, and stops when the call is aborted. */
function wait(milliseconds: number, signal: AbortSignal | null | undefined): Promise<void> {
  return new Promise((resolve, reject) => {
    const abortError = () => new DOMException('The request was aborted.', 'AbortError');
    if (signal?.aborted) {
      reject(abortError());
      return;
    }
    const onAbort = () => {
      clearTimeout(timer);
      reject(abortError());
    };
    const timer = setTimeout(() => {
      signal?.removeEventListener('abort', onAbort);
      resolve();
    }, milliseconds);
    signal?.addEventListener('abort', onAbort, { once: true });
  });
}

/** How long each pretend answer takes (tests set it to 0). */
export const mockDelay = { milliseconds: 250 };

/**
 * A `fetch` that answers `/api/push/*` from memory, a little slowly, like a real server; any other address goes to
 * the browser's own `fetch`.
 */
export const mockPushFetch: typeof fetch = async (input, init) => {
  const request = input instanceof Request ? input : null;
  const url = new URL(request ? request.url : String(input), globalThis.location?.href ?? 'http://demo.local/');
  if (!url.pathname.startsWith(MOCK_BASE)) return fetch(input, init);
  const method = (init?.method ?? request?.method ?? 'GET').toUpperCase();
  const rawBody = init?.body ?? null;
  const body: unknown =
    rawBody instanceof FormData ? rawBody : typeof rawBody === 'string' && rawBody ? (JSON.parse(rawBody) as unknown) : null;
  await wait(mockDelay.milliseconds, init?.signal ?? request?.signal);
  return handle(method, url, body);
};
