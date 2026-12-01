/**
 * Date and time in a named time zone (IANA, e.g. "Asia/Kolkata"), without a date library: the browser's Intl data
 * does the zone rules.
 */

export interface ZonedDateTime {
  /** `YYYY-MM-DD`. */
  date: string;
  /** `HH:mm`, 24-hour. */
  time: string;
}

const formatters = new Map<string, Intl.DateTimeFormat>();

function formatterFor(timeZone: string): Intl.DateTimeFormat {
  let formatter = formatters.get(timeZone);
  if (!formatter) {
    formatter = new Intl.DateTimeFormat('en-US', {
      timeZone,
      hourCycle: 'h23',
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
    });
    formatters.set(timeZone, formatter);
  }
  return formatter;
}

function wallClockParts(instantMs: number, timeZone: string): Record<string, number> {
  const parts: Record<string, number> = {};
  for (const part of formatterFor(timeZone).formatToParts(new Date(instantMs))) {
    if (part.type !== 'literal') parts[part.type] = Number(part.value);
  }
  return parts;
}

/** The zone's offset from UTC at an instant, in milliseconds (positive east of Greenwich). */
export function timeZoneOffsetMs(instantMs: number, timeZone: string): number {
  const parts = wallClockParts(instantMs, timeZone);
  const asUtc = Date.UTC(
    parts['year']!,
    parts['month']! - 1,
    parts['day']!,
    parts['hour']! % 24,
    parts['minute']!,
    parts['second']!,
  );
  const wholeSeconds = Math.floor(instantMs / 1000) * 1000;
  return asUtc - wholeSeconds;
}

/** A wall-clock date and time in the zone → the UTC instant as ISO 8601 (`…Z`). Null when the input is not valid. */
export function zonedToUtcIso(date: string, time: string, timeZone: string): string | null {
  const dateMatch = /^(\d{4})-(\d{2})-(\d{2})$/.exec(date);
  const timeMatch = /^(\d{2}):(\d{2})$/.exec(time);
  if (!dateMatch || !timeMatch) return null;
  const [, year, month, day] = dateMatch.map(Number);
  const [, hour, minute] = timeMatch.map(Number);
  if (month! < 1 || month! > 12 || day! < 1 || day! > 31 || hour! > 23 || minute! > 59) return null;
  const wallAsUtc = Date.UTC(year!, month! - 1, day!, hour!, minute!);
  // The offset depends on the instant, which depends on the offset: two passes settle it (also across DST changes).
  const firstOffset = timeZoneOffsetMs(wallAsUtc, timeZone);
  let instant = wallAsUtc - firstOffset;
  const secondOffset = timeZoneOffsetMs(instant, timeZone);
  if (secondOffset !== firstOffset) instant = wallAsUtc - secondOffset;
  return new Date(instant).toISOString().replace('.000Z', 'Z');
}

/** A UTC instant → wall-clock date and time in the zone. */
export function utcToZoned(utc: string | Date | number, timeZone: string): ZonedDateTime {
  const instant = utc instanceof Date ? utc.getTime() : typeof utc === 'number' ? utc : Date.parse(utc);
  const parts = wallClockParts(instant, timeZone);
  const pad = (value: number) => String(value).padStart(2, '0');
  return {
    date: `${parts['year']}-${pad(parts['month']!)}-${pad(parts['day']!)}`,
    time: `${pad(parts['hour']! % 24)}:${pad(parts['minute']!)}`,
  };
}

function minutesOf(time: string): number | null {
  const match = /^(\d{1,2}):(\d{2})$/.exec(time ?? '');
  if (!match) return null;
  return Number(match[1]) * 60 + Number(match[2]);
}

/**
 * Whether a wall-clock time (`HH:mm`) falls inside quiet hours. The window may cross midnight (21:00–09:00). `from`
 * is inside the window, `to` is not (sending starts at `to`). No window (null, empty or equal ends) is never quiet.
 */
export function isInQuietHours(
  time: string,
  quietHours: { from: string; to: string } | null | undefined,
): boolean {
  if (!quietHours) return false;
  const from = minutesOf(quietHours.from);
  const to = minutesOf(quietHours.to);
  const at = minutesOf(time);
  if (from === null || to === null || at === null || from === to) return false;
  return from < to ? at >= from && at < to : at >= from || at < to;
}

/** `21:00` → `9:00 PM` style text in the locale (falls back to the input). */
export function displayClockTime(time: string, locale?: string): string {
  const minutes = minutesOf(time);
  if (minutes === null) return time;
  return new Intl.DateTimeFormat(locale, {
    hour: 'numeric',
    minute: '2-digit',
    timeZone: 'UTC',
  }).format(new Date(Date.UTC(2000, 0, 1, Math.floor(minutes / 60), minutes % 60)));
}
