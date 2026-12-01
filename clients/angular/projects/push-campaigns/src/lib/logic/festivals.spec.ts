import { Festival } from '../models';
import { sampleConfig } from '../testing/fixtures';
import { toApiCondition } from './audience';
import { emptyDraft } from './editor-model';
import { applyFestival, festivalYears, upcomingFestivals } from './festivals';

const calendar: Festival[] = [
  { key: 'pongal', name: 'Pongal', date: '2027-01-14', states: ['33'], dateConfirmed: true },
  { key: 'christmas', name: 'Christmas', date: '2026-12-25', states: [], dateConfirmed: true },
  { key: 'diwali', name: 'Diwali', date: '2026-11-08', states: [], dateConfirmed: true },
  { key: 'holi', name: 'Holi', date: '2027-03-22', states: [], dateConfirmed: false },
];

describe('festival ideas', () => {
  it('lists festivals from today up to the days ahead, soonest first', () => {
    expect(upcomingFestivals(calendar, '2026-12-01', 60).map((festival) => festival.key)).toEqual(['christmas', 'pongal']);
    expect(upcomingFestivals(calendar, '2026-12-25', 0).map((festival) => festival.key)).toEqual(['christmas']);
  });

  it('asks for next year too near the end of the year', () => {
    expect(festivalYears('2026-12-01', 60)).toEqual([2026, 2027]);
    expect(festivalYears('2026-03-01', 60)).toEqual([2026]);
  });

  it('names, schedules and targets the campaign', () => {
    const config = sampleConfig();
    const draft = applyFestival(emptyDraft(config), calendar[0]!, config, 'state', (festival) => `${festival.name} 2027`);
    expect(draft.name).toBe('Pongal 2027');
    expect(draft.festival).toBe('pongal');
    expect(draft.scheduleMode).toBe('later');
    expect(draft.scheduleDate).toBe('2027-01-14');
    expect(draft.scheduleTime).toBe('10:00');
    expect(draft.conditions.map(toApiCondition)).toEqual([{ key: 'state', op: 'in', values: ['33'] }]);
  });

  it('keeps a name the user typed', () => {
    const config = sampleConfig();
    const named = { ...emptyDraft(config), name: 'My offer' };
    expect(applyFestival(named, calendar[0]!, config, 'state', () => 'x').name).toBe('My offer');
  });
});
