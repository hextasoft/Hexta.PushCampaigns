import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  input,
  model,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { catchError, debounceTime, distinctUntilChanged, map, of, switchMap, tap } from 'rxjs';
import { PushCampaignsApi } from '../api';
import { PushConfigStore } from '../config-store';
import {
  ConditionDraft,
  audienceRequest,
  availableDimensions,
  newCondition,
} from '../logic/audience';
import { AudienceCount, PushDeviceKind, PushEditorConfig } from '../models';
import { PushCampaignsSettings } from '../options';
import { HPC_BASE_STYLES } from '../ui/styles';
import { ConditionEditorComponent } from './condition-editor.component';

let builderIds = 0;

/**
 * Who gets the campaign: devices plus conditions on the configured dimensions (all must match). Shows "about N
 * people, M devices" from `POST /audience/count`, counted again a moment after each change.
 */
@Component({
  selector: 'hpc-audience-builder',
  imports: [ConditionEditorComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="builder">
      @if (config().devices.length > 1) {
        <fieldset class="devices" [disabled]="disabled()">
          <legend class="hpc-label">{{ settings.labels.audienceDevices }}</legend>
          <div class="row">
            @for (device of config().devices; track device) {
              <label class="hpc-check">
                <input type="checkbox" [checked]="devices().includes(device)" (change)="toggleDevice(device, $any($event.target).checked)" />
                <span>{{ store.deviceName(device) }}</span>
              </label>
            }
          </div>
          @if (devices().length === 0) {
            <p class="hpc-error">{{ settings.labels.audienceDevicesRequired }}</p>
          }
        </fieldset>
      }

      @if (conditions().length === 0) {
        <p class="hpc-hint">{{ settings.labels.audienceEveryone }}</p>
      }
      @for (condition of conditions(); track condition.id) {
        @if (dimensionFor(condition.key); as dimension) {
          <hpc-condition-editor
            [config]="config()"
            [dimension]="dimension"
            [condition]="condition"
            [disabled]="disabled()"
            (conditionChange)="replace(condition.id, $event)"
            (removed)="remove(condition.id)"
          />
        }
      }

      @if (addable().length && !disabled()) {
        <div class="add">
          <label class="hpc-label" [for]="id + '-add'">{{ settings.labels.audienceAddLabel }}</label>
          <select [id]="id + '-add'" class="hpc-select" (change)="add($any($event.target))">
            <option value="" selected>{{ settings.labels.audienceChoose }}</option>
            @for (dimension of addable(); track dimension.key) {
              <option [value]="dimension.key">{{ dimension.label }}</option>
            }
          </select>
        </div>
      }

      <div class="count" role="status" aria-live="polite" data-testid="audience-count">
        @if (counting()) {
          <span class="hpc-hint">{{ settings.labels.audienceCounting }}</span>
        } @else if (countFailed()) {
          <span class="hpc-error">{{ settings.labels.audienceCountFailed }}</span>
        } @else if (count(); as result) {
          @if (result.people === 0) {
            <strong>{{ settings.labels.audienceNobody }}</strong>
          } @else {
            <strong>{{ settings.text('audienceCount', { people: settings.number(result.people), devices: settings.number(result.devices) }) }}</strong>
          }
          @if (result.skippedOptedOut || result.skippedCap) {
            <span class="hpc-hint">
              ({{ settings.text('audienceSkipped', { optedOut: settings.number(result.skippedOptedOut), cap: settings.number(result.skippedCap) }) }})
            </span>
          }
        }
      </div>
    </div>
  `,
  styles: [
    HPC_BASE_STYLES,
    `
      .builder { display: flex; flex-direction: column; gap: 12px; }
      .devices { margin: 0; padding: 0; border: 0; }
      .devices .row { display: flex; flex-wrap: wrap; gap: 0 20px; }
      .add { display: flex; flex-direction: column; gap: 6px; max-width: 320px; }
      .count {
        display: flex; flex-wrap: wrap; gap: 4px 8px; align-items: baseline; padding: 12px 14px;
        border-radius: var(--_radius-sm); background: var(--_primary-soft); color: var(--_text); min-height: 44px;
      }
    `,
  ],
})
export class AudienceBuilderComponent {
  protected readonly settings = inject(PushCampaignsSettings);
  protected readonly store = inject(PushConfigStore);
  private readonly api = inject(PushCampaignsApi);
  protected readonly id = `hpc-audience-${++builderIds}`;

  readonly config = input.required<PushEditorConfig>();
  readonly devices = model.required<PushDeviceKind[]>();
  readonly conditions = model.required<ConditionDraft[]>();
  readonly disabled = input(false);
  /** The latest count (null while counting or when it failed). */
  readonly counted = output<AudienceCount | null>();

  protected readonly count = signal<AudienceCount | null>(null);
  protected readonly counting = signal(false);
  protected readonly countFailed = signal(false);

  protected readonly addable = computed(() => availableDimensions(this.config(), this.conditions()));
  private readonly request = computed(() => audienceRequest(this.config(), this.devices(), this.conditions()));

  constructor() {
    toObservable(this.request)
      .pipe(
        map((request) => JSON.stringify(request)),
        distinctUntilChanged(),
        tap(() => this.counting.set(true)),
        debounceTime(this.settings.audienceCountDebounceMs),
        switchMap((body) => {
          const request = JSON.parse(body);
          if (request.devices.length === 0) {
            return of<AudienceCount | null>({ people: 0, devices: 0, skippedOptedOut: 0, skippedCap: 0 });
          }
          return this.api.countAudience(request).pipe(catchError(() => of(null)));
        }),
        takeUntilDestroyed(inject(DestroyRef)),
      )
      .subscribe((result) => {
        this.counting.set(false);
        this.countFailed.set(result === null);
        this.count.set(result);
        this.counted.emit(result);
      });
  }

  protected dimensionFor(key: string) {
    return this.config().dimensions.find((dimension) => dimension.key === key) ?? null;
  }

  protected toggleDevice(device: PushDeviceKind, checked: boolean): void {
    const chosen = new Set(this.devices());
    if (checked) chosen.add(device);
    else chosen.delete(device);
    this.devices.set(this.config().devices.filter((item) => chosen.has(item)));
  }

  protected add(select: HTMLSelectElement): void {
    const dimension = this.addable().find((item) => item.key === select.value);
    select.value = '';
    if (!dimension) return;
    this.conditions.set([...this.conditions(), newCondition(dimension)]);
  }

  protected replace(id: number, condition: ConditionDraft): void {
    this.conditions.set(this.conditions().map((item) => (item.id === id ? condition : item)));
  }

  protected remove(id: number): void {
    this.conditions.set(this.conditions().filter((item) => item.id !== id));
  }
}
