import { DEFAULT_PUSH_CAMPAIGN_LABELS, formatLabel } from './labels';
import { PushNames } from './names';
import { PushSettings, checkPushCampaignsOptions, pushRequestHeaders } from './settings';
import { sampleConfig } from './testing/fixtures';

describe('labels and settings', () => {
  it('fills placeholders and leaves unknown ones visible', () => {
    expect(formatLabel('About {people} people, {devices} devices', { people: '1,200', devices: 1500 })).toBe(
      'About 1,200 people, 1500 devices',
    );
    expect(formatLabel('Hello {name}')).toBe('Hello {name}');
  });

  it('uses English defaults and the product’s overrides', () => {
    const settings = new PushSettings({
      apiBaseUrl: '/api/push/',
      sender: 'tenant',
      labels: { listTitle: 'Offers to customers', audienceCount: 'Environ {people} personnes' },
      locale: 'en-IN',
    });
    expect(settings.apiBaseUrl).toBe('/api/push');
    expect(settings.labels.listTitle).toBe('Offers to customers');
    expect(settings.labels.listNew).toBe(DEFAULT_PUSH_CAMPAIGN_LABELS.listNew);
    expect(settings.text('audienceCount', { people: 5 })).toBe('Environ 5 personnes');
    expect(settings.number(1234567)).toBe('12,34,567');
    expect(settings.number(null)).toBe('—');
    expect(settings.festivalStatesDimension).toBe('state');
    expect(settings.festivalDaysAhead).toBe(60);
    expect(settings.tokens).toEqual([{ token: 'FirstName', sample: 'Priya' }]);
    expect(settings.audienceCountDebounceMs).toBe(400);
    expect(settings.sender).toBe('tenant');
  });

  it('shows UTC times in the configured time zone, or through the product’s formatter', () => {
    const settings = new PushSettings({ apiBaseUrl: '/api/push', sender: 'platform', locale: 'en-GB' });
    expect(settings.dateTime('2027-01-14T03:30:00Z', 'Asia/Kolkata')).toContain('14 Jan 2027');
    expect(settings.dateTime('2027-01-14T03:30:00Z', 'Asia/Kolkata')).toContain('9:00');
    expect(settings.dateTime(null, 'Asia/Kolkata')).toBe('—');
    expect(settings.calendarDate('2027-01-14')).toBe('14 Jan 2027');
    expect(settings.bytes(1048576)).toBe('1 MB');
    expect(settings.bytes(1536)).toBe('1.5 KB');

    const custom = new PushSettings({ apiBaseUrl: '/x', sender: 'platform', dateFormat: (utc, zone) => `${utc}@${zone}` });
    expect(custom.dateTime('2027-01-14T03:30:00Z', 'Asia/Kolkata')).toBe('2027-01-14T03:30:00Z@Asia/Kolkata');
  });

  it('sends the sender header only when asked, with any extra headers', () => {
    expect(pushRequestHeaders({ sender: 'tenant', senderHeader: true, headers: { 'X-Dev-User': 'p01' } })).toEqual({
      'X-Dev-User': 'p01',
      'X-Push-Sender': 'tenant',
    });
    expect(new PushSettings({ apiBaseUrl: '/x', sender: 'platform' }).headers).toEqual({});
  });

  it('explains what is missing', () => {
    expect(() => checkPushCampaignsOptions(null, 'PushCampaignsProvider')).toThrow(/PushCampaignsProvider: apiBaseUrl/);
    expect(() => checkPushCampaignsOptions({ apiBaseUrl: '/x', sender: 'shop' as never }, 'here')).toThrow(/sender must be/);
  });

  it('names languages, devices, statuses and dimensions from the configuration', () => {
    const names = new PushNames(
      { ...sampleConfig(), languages: [...sampleConfig().languages, { code: 'ar', name: 'العربية', direction: 'Rtl' }] },
      DEFAULT_PUSH_CAMPAIGN_LABELS,
    );
    expect(names.languageName('ta')).toBe('தமிழ்');
    expect(names.languageName('xx')).toBe('xx');
    expect(names.languageName(null)).toBe('—');
    expect(names.languageDirection('ar')).toBe('rtl');
    expect(names.languageDirection('ur')).toBe('rtl');
    expect(names.deviceName('ios')).toBe('iPhone');
    expect(names.deviceName('watch')).toBe('watch');
    expect(names.statusName('scheduled')).toBe('Scheduled');
    expect(names.dimensionLabel('lastActive')).toBe('Last active');
    expect(names.timeZone).toBe('Asia/Kolkata');
    expect(new PushNames(null, DEFAULT_PUSH_CAMPAIGN_LABELS).timeZone).toBe('UTC');
  });
});
