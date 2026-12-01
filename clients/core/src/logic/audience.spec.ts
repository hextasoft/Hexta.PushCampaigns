import { sampleConfig } from '../testing/fixtures';
import {
  ConditionDraft,
  applyFestivalStates,
  audienceRequest,
  availableDimensions,
  conditionDimensions,
  fromApiCondition,
  isConditionComplete,
  newCondition,
  operatorsFor,
  toApiCondition,
} from './audience';

function draft(partial: Partial<ConditionDraft> & Pick<ConditionDraft, 'key' | 'op'>): ConditionDraft {
  return { id: 0, values: [], days: null, ...partial };
}

describe('audience builder logic', () => {
  it('offers the operators http-api.md gives each dimension type', () => {
    expect(operatorsFor('multiSelect')).toEqual(['in', 'notIn']);
    expect(operatorsFor('choice')).toEqual(['eq']);
    expect(operatorsFor('daysAgo')).toEqual(['withinDays', 'olderThanDays']);
    expect(operatorsFor('language')).toEqual(['in']);
    expect(operatorsFor('device')).toEqual([]);
  });

  it('leaves the device dimension to the devices list', () => {
    const keys = conditionDimensions(sampleConfig()).map((dimension) => dimension.key);
    expect(keys).toEqual(['state', 'plan', 'role', 'lastActive', 'language']);
  });

  it('allows one condition per dimension', () => {
    const config = sampleConfig();
    const used = [newCondition(config.dimensions[0]!)];
    expect(availableDimensions(config, used).map((dimension) => dimension.key)).not.toContain('state');
  });

  it('starts conditions with the first operator, and 30 days for days-ago dimensions', () => {
    const config = sampleConfig();
    const state = newCondition(config.dimensions.find((item) => item.key === 'state')!);
    const lastActive = newCondition(config.dimensions.find((item) => item.key === 'lastActive')!);
    expect(state).toMatchObject({ key: 'state', op: 'in', values: [], days: null });
    expect(lastActive).toMatchObject({ key: 'lastActive', op: 'withinDays', days: 30 });
    expect(state.id).not.toBe(lastActive.id);
    expect(() => newCondition({ key: 'device', label: 'Device', type: 'device' })).toThrow();
  });

  it('knows when a condition is complete', () => {
    expect(isConditionComplete(draft({ key: 'state', op: 'in' }))).toBe(false);
    expect(isConditionComplete(draft({ key: 'state', op: 'in', values: ['33'] }))).toBe(true);
    expect(isConditionComplete(draft({ key: 'role', op: 'eq', values: ['owners'] }))).toBe(true);
    expect(isConditionComplete(draft({ key: 'role', op: 'eq', values: ['owners', 'everyone'] }))).toBe(false);
    expect(isConditionComplete(draft({ key: 'lastActive', op: 'withinDays', days: 30 }))).toBe(true);
    expect(isConditionComplete(draft({ key: 'lastActive', op: 'withinDays', days: 0 }))).toBe(false);
    expect(isConditionComplete(draft({ key: 'lastActive', op: 'olderThanDays', days: 2.5 }))).toBe(false);
    expect(isConditionComplete(draft({ key: 'lastActive', op: 'olderThanDays', days: null }))).toBe(false);
  });

  it('sends conditions in the http-api.md shapes', () => {
    expect(toApiCondition(draft({ key: 'state', op: 'in', values: ['33'] }))).toEqual({ key: 'state', op: 'in', values: ['33'] });
    expect(toApiCondition(draft({ key: 'plan', op: 'notIn', values: ['gold'] }))).toEqual({ key: 'plan', op: 'notIn', values: ['gold'] });
    expect(toApiCondition(draft({ key: 'role', op: 'eq', values: ['owners'] }))).toEqual({ key: 'role', op: 'eq', values: ['owners'] });
    expect(toApiCondition(draft({ key: 'lastActive', op: 'withinDays', days: 30, values: ['ignored'] }))).toEqual({
      key: 'lastActive',
      op: 'withinDays',
      days: 30,
    });
    expect(toApiCondition(draft({ key: 'language', op: 'in', values: ['ta', 'hi'] }))).toEqual({
      key: 'language',
      op: 'in',
      values: ['ta', 'hi'],
    });
  });

  it('reads saved conditions back', () => {
    expect(fromApiCondition({ key: 'lastActive', op: 'olderThanDays', days: 60 })).toMatchObject({
      key: 'lastActive',
      op: 'olderThanDays',
      values: [],
      days: 60,
    });
    expect(fromApiCondition({ key: 'state', op: 'in', values: ['33'] })).toMatchObject({ values: ['33'], days: null });
  });

  it('builds the audience count body from complete conditions only, devices in configured order', () => {
    const request = audienceRequest(sampleConfig(), ['browser', 'android'], [
      draft({ key: 'state', op: 'in', values: ['33'] }),
      draft({ key: 'plan', op: 'in' }),
      draft({ key: 'lastActive', op: 'withinDays', days: 30 }),
    ]);
    expect(request).toEqual({
      devices: ['android', 'browser'],
      conditions: [
        { key: 'state', op: 'in', values: ['33'] },
        { key: 'lastActive', op: 'withinDays', days: 30 },
      ],
    });
  });

  describe('festival states', () => {
    const pongal = { key: 'pongal', name: 'Pongal', date: '2027-01-14', states: ['33', '34'], dateConfirmed: true };

    it('adds a states condition', () => {
      const result = applyFestivalStates(sampleConfig(), [], pongal, 'state');
      expect(result.map(toApiCondition)).toEqual([{ key: 'state', op: 'in', values: ['33', '34'] }]);
    });

    it('replaces an existing states condition and keeps the others', () => {
      const existing = [draft({ id: 7, key: 'state', op: 'notIn', values: ['07'] }), draft({ key: 'plan', op: 'in', values: ['free'] })];
      const result = applyFestivalStates(sampleConfig(), existing, pongal, 'state');
      expect(result[0]).toMatchObject({ id: 7, op: 'in', values: ['33', '34'] });
      expect(result[1]).toBe(existing[1]);
    });

    it('changes nothing for all-India festivals, a missing dimension or none configured', () => {
      const existing = [draft({ key: 'plan', op: 'in', values: ['free'] })];
      expect(applyFestivalStates(sampleConfig(), existing, { ...pongal, states: [] }, 'state')).toEqual(existing);
      expect(applyFestivalStates(sampleConfig(), existing, pongal, 'region')).toEqual(existing);
      expect(applyFestivalStates(sampleConfig(), existing, pongal, null)).toEqual(existing);
    });
  });
});
