import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  input,
  model,
  viewChildren,
} from '@angular/core';
import { HPC_BASE_STYLES } from './styles';

export interface HpcTabOption<T extends string = string> {
  value: T;
  label: string;
}

/**
 * Segmented tabs (WAI-ARIA tablist). Arrow keys, Home and End move between tabs; only the selected tab is in the
 * tab order.
 */
@Component({
  selector: 'hpc-tabs',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="list" role="tablist" [attr.aria-label]="label()">
      @for (tab of options(); track tab.value; let index = $index) {
        <button
          #tabButton
          type="button"
          role="tab"
          [attr.id]="idPrefix() ? idPrefix() + '-' + tab.value : null"
          [attr.aria-controls]="panelId()"
          [attr.aria-selected]="tab.value === value()"
          [attr.tabindex]="tab.value === value() ? 0 : -1"
          (click)="value.set(tab.value)"
          (keydown)="onKey($event, index)"
        >
          {{ tab.label }}
        </button>
      }
    </div>
  `,
  styles: [
    HPC_BASE_STYLES,
    `
      .list { display: flex; flex-wrap: wrap; gap: 4px; padding: 4px; border-radius: var(--_radius); background: var(--_surface-muted); }
      button {
        flex: 1 0 auto; min-height: 36px; padding: 0 12px; border: 0; border-radius: var(--_radius-sm);
        background: transparent; color: var(--_muted); font: inherit; font-weight: 600; font-size: 0.875rem; cursor: pointer;
      }
      button:hover { color: var(--_text); }
      button[aria-selected='true'] { background: var(--_surface); color: var(--_text); box-shadow: var(--_shadow); }
    `,
  ],
})
export class HpcTabsComponent<T extends string = string> {
  readonly options = input.required<HpcTabOption<T>[]>();
  readonly value = model.required<T>();
  readonly label = input.required<string>();
  readonly idPrefix = input<string | null>(null);
  readonly panelId = input<string | null>(null);

  private readonly buttons = viewChildren<ElementRef<HTMLButtonElement>>('tabButton');

  protected onKey(event: KeyboardEvent, index: number): void {
    const count = this.options().length;
    let next = -1;
    if (event.key === 'ArrowRight') next = (index + 1) % count;
    else if (event.key === 'ArrowLeft') next = (index - 1 + count) % count;
    else if (event.key === 'Home') next = 0;
    else if (event.key === 'End') next = count - 1;
    if (next < 0) return;
    event.preventDefault();
    const option = this.options()[next];
    if (!option) return;
    this.value.set(option.value);
    this.buttons()[next]?.nativeElement.focus();
  }
}
