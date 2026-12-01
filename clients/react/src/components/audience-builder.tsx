import {
  audienceRequest,
  availableDimensions,
  isDaysOperator,
  newCondition,
  operatorsFor,
  type AudienceCount,
  type ConditionDraft,
  type ConditionOperator,
  type PushDeviceKind,
  type PushDimension,
  type PushEditorConfig,
} from '@hexta/push-campaigns-core';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useAudienceCount, useDimensionOptions } from '../hooks/campaigns';
import { usePushCampaigns } from '../provider';

export interface AudienceBuilderProps {
  /** `GET /config`. */
  config: PushEditorConfig;
  devices: readonly PushDeviceKind[];
  onDevicesChange: (devices: PushDeviceKind[]) => void;
  conditions: readonly ConditionDraft[];
  onConditionsChange: (conditions: ConditionDraft[]) => void;
  disabled?: boolean;
  /** The latest count (null while counting or when it failed). */
  onCounted?: (count: AudienceCount | null) => void;
}

/**
 * Who gets the campaign: devices plus conditions on the configured dimensions (all must match). Shows "About N people,
 * M devices" from `POST /audience/count`, counted again a moment after each change; unfinished conditions are not
 * counted.
 */
export function AudienceBuilder({
  config,
  devices,
  onDevicesChange,
  conditions,
  onConditionsChange,
  disabled = false,
  onCounted,
}: AudienceBuilderProps) {
  const { settings, names } = usePushCampaigns();
  const labels = settings.labels;
  const id = useId();
  const addable = availableDimensions(config, conditions);
  const request = useMemo(() => audienceRequest(config, devices, conditions), [config, devices, conditions]);
  const { count, counting, failed } = useAudienceCount(request);

  const countedRef = useRef(onCounted);
  countedRef.current = onCounted;
  useEffect(() => {
    countedRef.current?.(counting ? null : count);
  }, [count, counting]);

  const toggleDevice = (device: PushDeviceKind, checked: boolean) => {
    const chosen = new Set(devices);
    if (checked) chosen.add(device);
    else chosen.delete(device);
    onDevicesChange(config.devices.filter((item) => chosen.has(item)));
  };

  const add = (key: string) => {
    const dimension = addable.find((item) => item.key === key);
    if (dimension) onConditionsChange([...conditions, newCondition(dimension)]);
  };

  return (
    <div className="hpc hpc-audience">
      {config.devices.length > 1 && (
        <fieldset className="hpc-audience__devices" disabled={disabled}>
          <legend className="hpc-label">{labels.audienceDevices}</legend>
          <div className="hpc-audience__row">
            {config.devices.map((device) => (
              <label key={device} className="hpc-check">
                <input
                  type="checkbox"
                  checked={devices.includes(device)}
                  onChange={(event) => toggleDevice(device, event.target.checked)}
                />
                <span>{names.deviceName(device)}</span>
              </label>
            ))}
          </div>
          {devices.length === 0 && <p className="hpc-error">{labels.audienceDevicesRequired}</p>}
        </fieldset>
      )}

      {conditions.length === 0 && <p className="hpc-hint">{labels.audienceEveryone}</p>}
      {conditions.map((condition) => {
        const dimension = config.dimensions.find((item) => item.key === condition.key);
        return dimension ? (
          <ConditionEditor
            key={condition.id}
            config={config}
            dimension={dimension}
            condition={condition}
            disabled={disabled}
            onChange={(changed) => onConditionsChange(conditions.map((item) => (item.id === condition.id ? changed : item)))}
            onRemove={() => onConditionsChange(conditions.filter((item) => item.id !== condition.id))}
          />
        ) : null;
      })}

      {addable.length > 0 && !disabled && (
        <div className="hpc-audience__add">
          <label className="hpc-label" htmlFor={`${id}-add`}>
            {labels.audienceAddLabel}
          </label>
          <select
            id={`${id}-add`}
            className="hpc-select"
            value=""
            data-no-dirty=""
            onChange={(event) => add(event.target.value)}
          >
            <option value="">{labels.audienceChoose}</option>
            {addable.map((dimension) => (
              <option key={dimension.key} value={dimension.key}>
                {dimension.label}
              </option>
            ))}
          </select>
        </div>
      )}

      <div className="hpc-audience__count" role="status" aria-live="polite" data-testid="audience-count">
        {counting ? (
          <span className="hpc-hint">{labels.audienceCounting}</span>
        ) : failed ? (
          <span className="hpc-error">{labels.audienceCountFailed}</span>
        ) : count ? (
          <>
            <strong>
              {count.people === 0
                ? labels.audienceNobody
                : settings.text('audienceCount', {
                    people: settings.number(count.people),
                    devices: settings.number(count.devices),
                  })}
            </strong>
            {(count.skippedOptedOut > 0 || count.skippedCap > 0) && (
              <span className="hpc-hint">
                (
                {settings.text('audienceSkipped', {
                  optedOut: settings.number(count.skippedOptedOut),
                  cap: settings.number(count.skippedCap),
                })}
                )
              </span>
            )}
          </>
        ) : null}
      </div>
    </div>
  );
}

function operatorLabel(op: ConditionOperator, labels: ReturnType<typeof usePushCampaigns>['settings']['labels']): string {
  switch (op) {
    case 'in':
      return labels.audienceIn;
    case 'notIn':
      return labels.audienceNotIn;
    case 'eq':
      return labels.audienceEq;
    case 'withinDays':
      return labels.audienceWithinDays;
    default:
      return labels.audienceOlderThanDays;
  }
}

/** One audience condition: the rule (any of / none of / is / within / more than) and its values or days. */
function ConditionEditor({
  config,
  dimension,
  condition,
  disabled,
  onChange,
  onRemove,
}: {
  config: PushEditorConfig;
  dimension: PushDimension;
  condition: ConditionDraft;
  disabled: boolean;
  onChange: (condition: ConditionDraft) => void;
  onRemove: () => void;
}) {
  const { settings } = usePushCampaigns();
  const labels = settings.labels;
  const id = useId();
  const [search, setSearch] = useState('');
  const operators = operatorsFor(dimension.type);
  const isDays = isDaysOperator(condition.op);
  const selected = new Set(condition.values);
  const optionsResource = useDimensionOptions(dimension, config);
  const options = optionsResource.data ?? [];
  const term = search.trim().toLowerCase();
  const shownOptions = term
    ? options.filter((option) => option.label.toLowerCase().includes(term) || selected.has(option.value))
    : options;
  const label = dimension.label;

  const setValues = (values: string[]) => onChange({ ...condition, values });
  const toggle = (value: string, checked: boolean) => {
    const values = condition.values.filter((item) => item !== value);
    if (checked) values.push(value);
    // Keep the options' order, so the saved list is stable.
    const order = options.map((option) => option.value);
    values.sort((first, second) => order.indexOf(first) - order.indexOf(second));
    setValues(values);
  };
  const selectAllShown = () => {
    const values = new Set(condition.values);
    for (const option of shownOptions) values.add(option.value);
    setValues(options.map((option) => option.value).filter((value) => values.has(value)));
  };

  return (
    <fieldset className="hpc-condition" disabled={disabled}>
      <legend className="hpc-label">{label}</legend>
      {!disabled && (
        <button
          type="button"
          className="hpc-btn hpc-btn--ghost hpc-btn--sm hpc-condition__remove"
          aria-label={settings.text('audienceRemove', { label })}
          onClick={onRemove}
        >
          <span aria-hidden="true">✕</span>
        </button>
      )}

      <div className="hpc-condition__rule">
        {operators.length > 1 ? (
          <select
            className="hpc-select hpc-condition__op"
            aria-label={settings.text('audienceOperator', { label })}
            value={condition.op}
            onChange={(event) => {
              const op = event.target.value as ConditionOperator;
              onChange({ ...condition, op, days: isDaysOperator(op) ? (condition.days ?? 30) : null });
            }}
          >
            {operators.map((op) => (
              <option key={op} value={op}>
                {operatorLabel(op, labels)}
              </option>
            ))}
          </select>
        ) : (
          <span className="hpc-condition__op-text">{operatorLabel(condition.op, labels)}</span>
        )}
        {isDays && (
          <>
            <input
              className="hpc-input hpc-condition__days"
              type="number"
              inputMode="numeric"
              min={1}
              step={1}
              aria-label={settings.text('audienceDays', { label })}
              value={condition.days ?? ''}
              onChange={(event) => {
                const raw = event.target.value;
                const days = raw === '' ? null : Number(raw);
                onChange({ ...condition, days: days === null || Number.isNaN(days) ? null : days });
              }}
            />
            <span className="hpc-condition__op-text">
              {condition.op === 'withinDays' ? labels.audienceDaysSuffixWithin : labels.audienceDaysSuffixOlder}
            </span>
          </>
        )}
      </div>

      {!isDays &&
        (optionsResource.isLoading && !optionsResource.data ? (
          <p className="hpc-hint">{labels.loading}</p>
        ) : optionsResource.status === 'error' ? (
          <p className="hpc-error" role="alert">
            {settings.text('audienceOptionsFailed', { label })}{' '}
            <button type="button" className="hpc-link" onClick={optionsResource.reload}>
              {labels.retry}
            </button>
          </p>
        ) : condition.op === 'eq' ? (
          <div className="hpc-condition__choices" role="radiogroup" aria-label={settings.text('audienceValues', { label })}>
            {options.map((option) => (
              <label key={option.value} className="hpc-check">
                <input
                  type="radio"
                  name={id}
                  value={option.value}
                  checked={condition.values[0] === option.value}
                  onChange={() => setValues([option.value])}
                />
                <span>{option.label}</span>
              </label>
            ))}
          </div>
        ) : (
          <>
            {options.length > 8 && (
              <div className="hpc-condition__tools" data-no-dirty="">
                <input
                  className="hpc-input hpc-condition__search"
                  type="search"
                  aria-label={settings.text('audienceSearch', { label })}
                  placeholder={settings.text('audienceSearch', { label })}
                  value={search}
                  onChange={(event) => setSearch(event.target.value)}
                />
                <button type="button" className="hpc-btn hpc-btn--sm" onClick={selectAllShown}>
                  {labels.audienceSelectAll}
                </button>
                <button type="button" className="hpc-btn hpc-btn--sm" onClick={() => setValues([])}>
                  {labels.audienceClear}
                </button>
              </div>
            )}
            <div
              className="hpc-condition__choices hpc-condition__grid"
              role="group"
              aria-label={settings.text('audienceValues', { label })}
            >
              {shownOptions.map((option) => (
                <label key={option.value} className="hpc-check">
                  <input
                    type="checkbox"
                    checked={selected.has(option.value)}
                    onChange={(event) => toggle(option.value, event.target.checked)}
                  />
                  <span lang={dimension.type === 'language' ? option.value : undefined}>{option.label}</span>
                </label>
              ))}
            </div>
            <p className="hpc-hint" aria-live="polite">
              {settings.text('audienceSelected', { count: condition.values.length })}
            </p>
          </>
        ))}
    </fieldset>
  );
}
