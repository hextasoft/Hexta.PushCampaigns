import {
  AudienceCondition,
  AudienceCountRequest,
  ConditionOperator,
  DimensionType,
  Festival,
  PushDeviceKind,
  PushDimension,
  PushEditorConfig,
} from '../models';

/** A condition while it is being edited (it may be incomplete). */
export interface ConditionDraft {
  /** Stable id for the list (not sent). */
  id: number;
  key: string;
  op: ConditionOperator;
  values: string[];
  days: number | null;
}

let nextConditionId = 1;

/** Operators a dimension type allows (docs/http-api.md): device is the `devices` list, not a condition. */
export function operatorsFor(type: DimensionType): ConditionOperator[] {
  switch (type) {
    case 'multiSelect':
      return ['in', 'notIn'];
    case 'choice':
      return ['eq'];
    case 'daysAgo':
      return ['withinDays', 'olderThanDays'];
    case 'language':
      return ['in'];
    default:
      return [];
  }
}

export function isDaysOperator(op: ConditionOperator): boolean {
  return op === 'withinDays' || op === 'olderThanDays';
}

/** Dimensions that can be added as conditions (all but `device`, which is the devices picker). */
export function conditionDimensions(config: PushEditorConfig): PushDimension[] {
  return config.dimensions.filter((dimension) => operatorsFor(dimension.type).length > 0);
}

/** Dimensions not used yet (one condition per dimension). */
export function availableDimensions(
  config: PushEditorConfig,
  conditions: readonly ConditionDraft[],
): PushDimension[] {
  const used = new Set(conditions.map((condition) => condition.key));
  return conditionDimensions(config).filter((dimension) => !used.has(dimension.key));
}

export function newCondition(dimension: PushDimension): ConditionDraft {
  const op = operatorsFor(dimension.type)[0];
  if (!op) throw new Error(`Dimension "${dimension.key}" (${dimension.type}) cannot be a condition.`);
  return {
    id: nextConditionId++,
    key: dimension.key,
    op,
    values: [],
    days: isDaysOperator(op) ? 30 : null,
  };
}

/** Whether a condition can be sent: values picked, or a whole number of days of at least 1. */
export function isConditionComplete(condition: ConditionDraft): boolean {
  if (isDaysOperator(condition.op)) {
    return (
      condition.days !== null && Number.isInteger(condition.days) && condition.days >= 1
    );
  }
  if (condition.op === 'eq') return condition.values.length === 1 && condition.values[0] !== '';
  return condition.values.length > 0;
}

/** The API shape of a complete condition. */
export function toApiCondition(condition: ConditionDraft): AudienceCondition {
  if (isDaysOperator(condition.op)) {
    return { key: condition.key, op: condition.op, days: condition.days ?? 0 };
  }
  return { key: condition.key, op: condition.op, values: [...condition.values] };
}

export function fromApiCondition(condition: AudienceCondition): ConditionDraft {
  return {
    id: nextConditionId++,
    key: condition.key,
    op: condition.op,
    values: [...(condition.values ?? [])],
    days: isDaysOperator(condition.op) ? (condition.days ?? null) : null,
  };
}

/** Body for `POST /audience/count` (and the audience part of a save): only complete conditions, devices in config order. */
export function audienceRequest(
  config: PushEditorConfig,
  devices: readonly PushDeviceKind[],
  conditions: readonly ConditionDraft[],
): AudienceCountRequest {
  const chosen = new Set(devices);
  return {
    devices: config.devices.filter((device) => chosen.has(device)),
    conditions: conditions.filter(isConditionComplete).map(toApiCondition),
  };
}

/**
 * Picks a festival's states: replaces the condition on the states dimension, or adds it. Unchanged when the
 * dimension isn't configured or the festival is for every state (no states listed).
 */
export function applyFestivalStates(
  config: PushEditorConfig,
  conditions: readonly ConditionDraft[],
  festival: Festival,
  statesDimension: string | null,
): ConditionDraft[] {
  if (!statesDimension || festival.states.length === 0) return [...conditions];
  const dimension = config.dimensions.find((item) => item.key === statesDimension);
  if (!dimension || !operatorsFor(dimension.type).includes('in')) return [...conditions];
  const existing = conditions.find((condition) => condition.key === statesDimension);
  const replacement: ConditionDraft = {
    id: existing?.id ?? nextConditionId++,
    key: statesDimension,
    op: 'in',
    values: [...festival.states],
    days: null,
  };
  return existing
    ? conditions.map((condition) => (condition === existing ? replacement : condition))
    : [...conditions, replacement];
}
