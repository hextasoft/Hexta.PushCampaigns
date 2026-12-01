import { ChangeDetectionStrategy, Component, computed, inject, input, model } from '@angular/core';
import { PushCampaignsSettings } from '../options';
import { HPC_BASE_STYLES } from './styles';

/** "Page 2 of 5" with previous and next. Hidden when everything fits on one page. */
@Component({
  selector: 'hpc-pagination',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (pages() > 1) {
      <nav [attr.aria-label]="settings.labels.pagination">
        <button type="button" class="hpc-btn hpc-btn--sm" [disabled]="page() <= 1" (click)="go(page() - 1)">
          <span aria-hidden="true">‹</span> {{ settings.labels.pagePrevious }}
        </button>
        <span class="where" aria-live="polite">{{ settings.text('pageOf', { page: page(), pages: pages() }) }}</span>
        <button type="button" class="hpc-btn hpc-btn--sm" [disabled]="page() >= pages()" (click)="go(page() + 1)">
          {{ settings.labels.pageNext }} <span aria-hidden="true">›</span>
        </button>
      </nav>
    }
  `,
  styles: [
    HPC_BASE_STYLES,
    `
      nav { display: flex; align-items: center; justify-content: center; gap: 12px; padding: 12px 0; flex-wrap: wrap; }
      .where { font-size: 0.875rem; color: var(--_muted); }
    `,
  ],
})
export class HpcPaginationComponent {
  protected readonly settings = inject(PushCampaignsSettings);
  readonly page = model(1);
  readonly pageSize = input(20);
  readonly total = input(0);

  protected readonly pages = computed(() => Math.max(1, Math.ceil(this.total() / Math.max(1, this.pageSize()))));

  protected go(page: number): void {
    this.page.set(Math.min(Math.max(1, page), this.pages()));
  }
}
