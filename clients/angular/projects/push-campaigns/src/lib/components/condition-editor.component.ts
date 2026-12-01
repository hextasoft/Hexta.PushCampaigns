import { httpResource } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { PushCampaignsApi } from '../api';
import { ConditionDraft, isDaysOperator, operatorsFor } from '../logic/audience';
import { ConditionOperator, PushDimension, PushEditorConfig, PushOption } from '../models';
import { PushCampaignsSettings } from '../options';
import { HPC_BASE_STYLES } from '../ui/styles';

let conditionIds = 0;

/** One audience condition: the rule (any of / none of / is / within / more than) and its values or days. */
@Component({
  selector: 'hpc-condition-editor',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <fieldset class="condition" [disabled]="disabled()">
      <legend class="hpc-label">{{ dimension().label }}</legend>
      @if (!disabled()) {
        <button
          type="button"
          class="hpc-btn hpc-btn--ghost hpc-btn--sm remove"
          [attr.aria-label]="settings.text('audienceRemove', { label: dimension().label })"
          (click)="removed.emit()"
        >
          <span aria-hidden="true">✕</span>
        </button>
        }

      <div class="rule">
        @if (operators().length > 1) {
          <select
            class="hpc-select op"
            [attr.aria-label]="settings.text('audienceOperator', { label: dimension().label })"
            [value]="condition().op"
            (change)="setOperator($any($event.target).value)"
          >
            @for (op of operators(); track op) {
              <option [value]="op" [selected]="op === condition().op">{{ operatorLabel(op) }}</option>
            }
          </select>
        } @else {
          <span class="op-text">{{ operatorLabel(condition().op) }}</span>
        }

        @if (isDays()) {
          <input
            class="hpc-input days"
            type="number"
            inputmode="numeric"
            min="1"
            step="1"
            [attr.aria-label]="settings.text('audienceDays', { label: dimension().label })"
            [value]="condition().days ?? ''"
            (input)="setDays($any($event.target).value)"
          />
          <span class="op-text">{{ condition().op === 'withinDays' ? settings.labels.audienceDaysSuffixWithin : settings.labels.audienceDaysSuffixOlder }}</span>
        }
      </div>

      @if (!isDays()) {
        @if (optionsLoading()) {
          <p class="hpc-hint">{{ settings.labels.loading }}</p>
        } @else if (optionsFailed()) {
          <p class="hpc-error" role="alert">
            {{ settings.text('audienceOptionsFailed', { label: dimension().label }) }}
            <button type="button" class="hpc-link" (click)="reload()">{{ settings.labels.retry }}</button>
          </p>
        } @else if (condition().op === 'eq') {
          <div class="choices" role="radiogroup" [attr.aria-label]="settings.text('audienceValues', { label: dimension().label })">
            @for (option of options(); track option.value) {
              <label class="hpc-check">
                <input
                  type="radio"
                  [name]="id"
                  [value]="option.value"
                  [checked]="condition().values[0] === option.value"
                  (change)="setValues([option.value])"
                />
                <span>{{ option.label }}</span>
              </label>
            }
          </div>
        } @else {
          @if (options().length > 8) {
            <div class="tools">
              <input
                class="hpc-input search"
                type="search"
                data-no-dirty
                [attr.aria-label]="settings.text('audienceSearch', { label: dimension().label })"
                [placeholder]="settings.text('audienceSearch', { label: dimension().label })"
                [value]="search()"
                (input)="search.set($any($event.target).value)"
              />
              <button type="button" class="hpc-btn hpc-btn--sm" (click)="selectAllShown()">{{ settings.labels.audienceSelectAll }}</button>
              <button type="button" class="hpc-btn hpc-btn--sm" (click)="setValues([])">{{ settings.labels.audienceClear }}</button>
            </div>
          }
          <div class="choices grid" role="group" [attr.aria-label]="settings.text('audienceValues', { label: dimension().label })">
            @for (option of shownOptions(); track option.value) {
              <label class="hpc-check">
                <input type="checkbox" [checked]="selected().has(option.value)" (change)="toggle(option.value, $any($event.target).checked)" />
                <span>{{ option.label }}</span>
              </label>
            }
          </div>
          <p class="hpc-hint" aria-live="polite">{{ settings.text('audienceSelected', { count: condition().values.length }) }}</p>
        }
      }
    </fieldset>
  `,
  styles: [
    HPC_BASE_STYLES,
    `
      .condition { position: relative; margin: 0; padding: 12px 14px; border: 1px solid var(--_border); border-radius: var(--_radius-sm); min-width: 0; }
      legend { padding: 0 4px; }
      .remove { position: absolute; top: 4px; right: 4px; width: 32px; padding: 0; }
      .rule { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; margin-bottom: 8px; }
      .op { width: auto; min-width: 140px; }
      .op-text { font-size: 0.875rem; color: var(--_muted); }
      .days { width: 96px; }
      .tools { display: flex; gap: 8px; flex-wrap: wrap; margin-bottom: 8px; }
      .search { flex: 1 1 180px; width: auto; }
      .choices { display: flex; flex-wrap: wrap; gap: 0 16px; }
      .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(180px, 1fr)); max-height: 240px; overflow: auto; }
    `,
  ],
})
export class ConditionEditorComponent {
  protected readonly settings = inject(PushCampaignsSettings);
  private readonly api = inject(PushCampaignsApi);
  protected readonly id = `hpc-condition-${++conditionIds}`;

  readonly config = input.required<PushEditorConfig>();
  readonly dimension = input.required<PushDimension>();
  readonly condition = input.required<ConditionDraft>();
  readonly disabled = input(false);
  readonly conditionChange = output<ConditionDraft>();
  readonly removed = output<void>();

  protected readonly search = signal('');
  protected readonly operators = computed(() => operatorsFor(this.dimension().type));
  protected readonly isDays = computed(() => isDaysOperator(this.condition().op));
  protected readonly selected = computed(() => new Set(this.condition().values));

  /** Language options come from the configuration; others from `GET /dimensions/{key}/options`. */
  private readonly remoteOptions = httpResource<PushOption[]>(() => {
    const dimension = this.dimension();
    if (dimension.type !== 'multiSelect' && dimension.type !== 'choice') return undefined;
    return this.api.read(this.api.dimensionOptionsUrl(dimension.key));
  });

  protected readonly options = computed<PushOption[]>(() => {
    if (this.dimension().type === 'language') {
      return this.config().languages.map((language) => ({ value: language.code, label: language.name }));
    }
    return this.remoteOptions.hasValue() ? (this.remoteOptions.value() ?? []) : [];
  });
  protected readonly optionsLoading = computed(
    () => this.dimension().type !== 'language' && this.remoteOptions.isLoading(),
  );
  protected readonly optionsFailed = computed(
    () => this.dimension().type !== 'language' && this.remoteOptions.status() === 'error',
  );
  protected readonly shownOptions = computed(() => {
    const term = this.search().trim().toLowerCase();
    const options = this.options();
    if (!term) return options;
    return options.filter(
      (option) => option.label.toLowerCase().includes(term) || this.selected().has(option.value),
    );
  });

  protected operatorLabel(op: ConditionOperator): string {
    const labels = this.settings.labels;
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

  protected reload(): void {
    this.remoteOptions.reload();
  }

  protected setOperator(op: ConditionOperator): void {
    const current = this.condition();
    this.conditionChange.emit({
      ...current,
      op,
      days: isDaysOperator(op) ? (current.days ?? 30) : null,
    });
  }

  protected setDays(raw: string): void {
    const days = raw === '' ? null : Number(raw);
    this.conditionChange.emit({ ...this.condition(), days: days === null || Number.isNaN(days) ? null : days });
  }

  protected setValues(values: string[]): void {
    this.conditionChange.emit({ ...this.condition(), values });
  }

  protected toggle(value: string, checked: boolean): void {
    const values = this.condition().values.filter((item) => item !== value);
    if (checked) values.push(value);
    // Keep the options' order, so the saved list is stable.
    const order = this.options().map((option) => option.value);
    values.sort((first, second) => order.indexOf(first) - order.indexOf(second));
    this.setValues(values);
  }

  protected selectAllShown(): void {
    const values = new Set(this.condition().values);
    for (const option of this.shownOptions()) values.add(option.value);
    this.setValues(this.options().map((option) => option.value).filter((value) => values.has(value)));
  }
}
