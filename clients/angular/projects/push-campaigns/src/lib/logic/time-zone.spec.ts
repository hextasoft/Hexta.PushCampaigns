import { displayClockTime, isInQuietHours, utcToZoned, zonedToUtcIso } from './time-zone';

describe('time zone', () => {
  it('turns a wall-clock time in India into UTC (the http-api.md example: 9 AM IST = 03:30 UTC)', () => {
    expect(zonedToUtcIso('2027-01-14', '09:00', 'Asia/Kolkata')).toBe('2027-01-14T03:30:00Z');
  });

  it('crosses the date line backwards for early morning times', () => {
    expect(zonedToUtcIso('2027-01-14', '02:00', 'Asia/Kolkata')).toBe('2027-01-13T20:30:00Z');
  });

  it('follows daylight saving time', () => {
    expect(zonedToUtcIso('2027-01-15', '09:00', 'America/New_York')).toBe('2027-01-15T14:00:00Z');
    expect(zonedToUtcIso('2027-07-15', '09:00', 'America/New_York')).toBe('2027-07-15T13:00:00Z');
  });

  it('returns null for incomplete or impossible input', () => {
    expect(zonedToUtcIso('', '09:00', 'Asia/Kolkata')).toBeNull();
    expect(zonedToUtcIso('2027-01-14', '', 'Asia/Kolkata')).toBeNull();
    expect(zonedToUtcIso('2027-13-01', '09:00', 'Asia/Kolkata')).toBeNull();
    expect(zonedToUtcIso('2027-01-14', '24:00', 'Asia/Kolkata')).toBeNull();
  });

  it('turns UTC back into the wall clock', () => {
    expect(utcToZoned('2027-01-14T03:30:00Z', 'Asia/Kolkata')).toEqual({ date: '2027-01-14', time: '09:00' });
    expect(utcToZoned('2027-01-13T20:30:00Z', 'Asia/Kolkata')).toEqual({ date: '2027-01-14', time: '02:00' });
    expect(utcToZoned(new Date('2027-01-13T18:29:00Z'), 'Asia/Kolkata')).toEqual({ date: '2027-01-13', time: '23:59' });
  });

  it('round-trips', () => {
    const zoned = utcToZoned(zonedToUtcIso('2026-12-31', '23:45', 'Asia/Kolkata')!, 'Asia/Kolkata');
    expect(zoned).toEqual({ date: '2026-12-31', time: '23:45' });
  });
});

describe('quiet hours', () => {
  const window = { from: '21:00', to: '09:00' };

  it('covers the evening and the early morning when the window crosses midnight', () => {
    expect(isInQuietHours('21:00', window)).toBe(true);
    expect(isInQuietHours('23:30', window)).toBe(true);
    expect(isInQuietHours('00:00', window)).toBe(true);
    expect(isInQuietHours('08:59', window)).toBe(true);
  });

  it('lets sending start at the end of the window', () => {
    expect(isInQuietHours('09:00', window)).toBe(false);
    expect(isInQuietHours('12:00', window)).toBe(false);
    expect(isInQuietHours('20:59', window)).toBe(false);
  });

  it('handles a window inside one day', () => {
    const lunch = { from: '13:00', to: '14:00' };
    expect(isInQuietHours('13:30', lunch)).toBe(true);
    expect(isInQuietHours('14:00', lunch)).toBe(false);
    expect(isInQuietHours('12:59', lunch)).toBe(false);
  });

  it('is never quiet without a window', () => {
    expect(isInQuietHours('23:00', null)).toBe(false);
    expect(isInQuietHours('23:00', { from: '', to: '' })).toBe(false);
    expect(isInQuietHours('23:00', { from: '10:00', to: '10:00' })).toBe(false);
  });

  it('shows clock times in the locale', () => {
    expect(displayClockTime('21:00', 'en-US')).toBe('9:00 PM');
    expect(displayClockTime('09:00', 'en-US')).toBe('9:00 AM');
    expect(displayClockTime('bad', 'en-US')).toBe('bad');
  });
});
