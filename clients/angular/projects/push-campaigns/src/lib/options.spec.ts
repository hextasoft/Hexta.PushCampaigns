import { TestBed } from '@angular/core/testing';
import { DEFAULT_PUSH_CAMPAIGN_LABELS, formatLabel } from './labels';
import { PushCampaignsSettings, providePushCampaigns } from './options';

describe('labels and settings', () => {
  it('fills placeholders and leaves unknown ones visible', () => {
    expect(formatLabel('About {people} people, {devices} devices', { people: '1,200', devices: 1500 })).toBe(
      'About 1,200 people, 1500 devices',
    );
    expect(formatLabel('Hello {name}')).toBe('Hello {name}');
  });

  it('uses English defaults and the product’s overrides', () => {
    TestBed.configureTestingModule({
      providers: [
        providePushCampaigns({
          apiBaseUrl: '/api/push',
          sender: 'tenant',
          labels: { listTitle: 'Offers to customers', audienceCount: 'Environ {people} personnes' },
          locale: 'en-IN',
        }),
      ],
    });
    const settings = TestBed.inject(PushCampaignsSettings);
    expect(settings.labels.listTitle).toBe('Offers to customers');
    expect(settings.labels.listNew).toBe(DEFAULT_PUSH_CAMPAIGN_LABELS.listNew);
    expect(settings.text('audienceCount', { people: 5 })).toBe('Environ 5 personnes');
    expect(settings.number(1234567)).toBe('12,34,567');
    expect(settings.festivalStatesDimension).toBe('state');
    expect(settings.sender).toBe('tenant');
  });

  it('shows UTC times in the configured time zone, or through the product’s formatter', () => {
    TestBed.configureTestingModule({
      providers: [providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'platform', locale: 'en-GB' })],
    });
    const settings = TestBed.inject(PushCampaignsSettings);
    expect(settings.dateTime('2027-01-14T03:30:00Z', 'Asia/Kolkata')).toContain('14 Jan 2027');
    expect(settings.dateTime('2027-01-14T03:30:00Z', 'Asia/Kolkata')).toContain('9:00');
    expect(settings.dateTime(null, 'Asia/Kolkata')).toBe('—');
    expect(settings.calendarDate('2027-01-14')).toBe('14 Jan 2027');
    expect(settings.bytes(1048576)).toBe('1 MB');
  });

  it('takes a date formatter function', () => {
    TestBed.configureTestingModule({
      providers: [
        providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'platform', dateFormat: (utc, zone) => `${utc}@${zone}` }),
      ],
    });
    expect(TestBed.inject(PushCampaignsSettings).dateTime('2027-01-14T03:30:00Z', 'Asia/Kolkata')).toBe(
      '2027-01-14T03:30:00Z@Asia/Kolkata',
    );
  });

  it('explains what is missing when not configured', () => {
    expect(() => TestBed.inject(PushCampaignsSettings)).toThrow(/providePushCampaigns/);
  });
});
