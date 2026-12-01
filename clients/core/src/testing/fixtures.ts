import { Campaign, PushEditorConfig } from '../models';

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
