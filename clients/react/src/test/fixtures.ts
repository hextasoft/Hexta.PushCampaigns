import type { Campaign, CampaignResults, PushEditorConfig } from '@hexta/push-campaigns-core';

/** `GET /config` as in docs/http-api.md, with the dimensions of campaigns-design.md §4. */
export function sampleConfig(): PushEditorConfig {
  return {
    sender: 'platform',
    timeZone: 'Asia/Kolkata',
    quietHours: { from: '21:00', to: '09:00' },
    weeklyCap: 2,
    defaultLanguage: 'en',
    languages: [
      { code: 'en', name: 'English' },
      { code: 'hi', name: 'हिन्दी' },
      { code: 'ta', name: 'தமிழ்' },
    ],
    text: { titleMax: 65, bodyMax: 240 },
    image: { maxBytes: 1048576, aspectRatio: '2:1' },
    devices: ['android', 'ios', 'browser'],
    dimensions: [
      { key: 'state', label: 'States', type: 'multiSelect' },
      { key: 'plan', label: 'Plan', type: 'multiSelect' },
      { key: 'role', label: 'Who', type: 'choice' },
      { key: 'lastActive', label: 'Last active', type: 'daysAgo' },
      { key: 'language', label: 'Language', type: 'language' },
      { key: 'device', label: 'Device', type: 'device' },
    ],
    links: [{ key: 'plan', label: 'Plan & billing', path: '/business/plan' }],
  };
}

/** The campaign example of docs/http-api.md. */
export function sampleCampaign(): Campaign {
  return {
    id: 'c-1',
    name: 'Pongal 2027 – Gold offer',
    status: 'draft',
    content: [
      {
        language: 'en',
        title: 'Happy Pongal!',
        body: 'Gold at 30% off till 20 Jan',
        imageUrl: 'https://cdn.example.com/campaigns/2026/12/p.jpg',
        imageKey: 'campaigns/2026/12/p.jpg',
        imageUrlDark: null,
        imageKeyDark: null,
        link: 'plan',
      },
      { language: 'ta', title: 'பொங்கல் நல்வாழ்த்துகள்!', body: 'தங்கம் 30% தள்ளுபடி', imageUrl: null, imageKey: null, imageUrlDark: null, imageKeyDark: null, link: 'plan' },
    ],
    audience: {
      devices: ['android', 'ios'],
      conditions: [
        { key: 'state', op: 'in', values: ['33'] },
        { key: 'plan', op: 'in', values: ['free', 'silver'] },
        { key: 'lastActive', op: 'withinDays', days: 30 },
      ],
    },
    scheduledAtUtc: '2027-01-14T03:30:00Z',
    festival: 'pongal',
  };
}

/** A delivery report with every part filled in. */
export function sampleReport(overrides: Partial<CampaignResults> = {}): CampaignResults {
  return {
    status: 'sent',
    progress: null,
    totals: { targeted: 1200, sent: 1000, delivered: 900, opened: 180, failed: 12, skipped: 200, actions: 25 },
    skippedByReason: [
      { reason: 'optedOut', count: 120 },
      { reason: 'noDevice', count: 40 },
      { reason: 'noLanguage', count: 10 },
      { reason: 'weeklyCap', count: 25 },
    ],
    failedByReason: [
      { reason: 'tokenNotRegistered', count: 10 },
      { reason: 'somethingNew', count: 2 },
    ],
    byLanguage: [
      { language: 'en', sent: 700, delivered: 640, failed: 8, opened: 120, deliveredRate: 91.4, openedRate: 17.1 },
      { language: 'ta', sent: 300, delivered: 260, failed: 4, opened: 60 },
    ],
    byDevice: [
      { device: 'android', sent: 800, delivered: 780, failed: 10, opened: 150 },
      { device: 'ios', sent: 200, delivered: 120, failed: 2, opened: 30 },
    ],
    byDay: [{ date: '2027-01-14', sent: 1000, delivered: 900, failed: 12, opened: 180 }],
    byHour: [
      { hourUtc: '2027-01-14T03:00:00Z', sent: 600, delivered: 550, failed: 6, opened: 100 },
      { hourUtc: '2027-01-14T04:00:00Z', sent: 400, delivered: 350, failed: 6, opened: 80 },
    ],
    ...overrides,
  };
}
