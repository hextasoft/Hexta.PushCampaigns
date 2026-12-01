import { Festival, PushEditorConfig } from '../models';
import { applyFestivalStates } from './audience';
import { DEFAULT_SCHEDULE_TIME, EditorDraft } from './editor-model';

function dayNumber(isoDate: string): number {
  const [year, month, day] = isoDate.split('-').map(Number);
  return Date.UTC(year!, month! - 1, day!) / 86_400_000;
}

/** Festivals from today (in the configured time zone) up to `daysAhead` days, soonest first, each key once. */
export function upcomingFestivals(festivals: readonly Festival[], today: string, daysAhead: number): Festival[] {
  const start = dayNumber(today);
  const seen = new Set<string>();
  return [...festivals]
    .filter((festival) => {
      const offset = dayNumber(festival.date) - start;
      return offset >= 0 && offset <= daysAhead;
    })
    .sort((first, second) => first.date.localeCompare(second.date))
    .filter((festival) => {
      const id = `${festival.key}|${festival.date}`;
      if (seen.has(id)) return false;
      seen.add(id);
      return true;
    });
}

/** Years whose calendars cover today … today + daysAhead (one or two). */
export function festivalYears(today: string, daysAhead: number): number[] {
  const startYear = Number(today.slice(0, 4));
  const end = new Date((dayNumber(today) + daysAhead) * 86_400_000).getUTCFullYear();
  return end > startYear ? [startYear, end] : [startYear];
}

/**
 * Uses a festival in the draft: names an unnamed campaign, schedules it for the festival day (keeping a time already
 * picked) and preselects the festival's states.
 */
export function applyFestival(
  draft: EditorDraft,
  festival: Festival,
  config: PushEditorConfig,
  statesDimension: string | null,
  nameFor: (festival: Festival) => string,
): EditorDraft {
  return {
    ...draft,
    name: draft.name.trim() ? draft.name : nameFor(festival),
    festival: festival.key,
    scheduleMode: 'later',
    scheduleDate: festival.date,
    scheduleTime: draft.scheduleTime || DEFAULT_SCHEDULE_TIME,
    conditions: applyFestivalStates(config, draft.conditions, festival, statesDimension),
  };
}
