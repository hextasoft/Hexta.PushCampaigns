import {
  AfterViewInit,
  ApplicationRef,
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  EnvironmentInjector,
  Injectable,
  createComponent,
  inject,
  input,
  output,
  viewChild,
} from '@angular/core';
import { DOCUMENT } from '@angular/common';
import { PushCampaignsSettings, PushConfirmRequest } from '../options';
import { pushCampaignsNotConfigured } from '../not-configured';
import { HPC_BASE_STYLES } from './styles';

/** The built-in confirmation: a native modal `<dialog>` (focus trap, Esc = cancel). */
@Component({
  selector: 'hpc-confirm-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <dialog #dialog aria-labelledby="hpc-confirm-title" aria-describedby="hpc-confirm-message" (cancel)="answer(false, $event)">
      <h2 id="hpc-confirm-title">{{ request().title }}</h2>
      <p id="hpc-confirm-message">{{ request().message }}</p>
      <div class="actions">
        <button type="button" class="hpc-btn" (click)="answer(false)">{{ request().cancelLabel }}</button>
        <button
          #confirmButton
          type="button"
          class="hpc-btn"
          [class.hpc-btn--danger]="request().tone === 'danger'"
          [class.hpc-btn--primary]="request().tone !== 'danger'"
          (click)="answer(true)"
        >
          {{ request().confirmLabel }}
        </button>
      </div>
    </dialog>
  `,
  styles: [
    HPC_BASE_STYLES,
    `
      dialog {
        width: min(440px, calc(100vw - 32px)); padding: 24px; border: 1px solid var(--_border);
        border-radius: var(--_radius); background: var(--_surface); color: var(--_text); box-shadow: 0 20px 50px rgba(15, 23, 42, 0.25);
      }
      dialog::backdrop { background: var(--hexta-push-overlay, rgba(15, 23, 42, 0.5)); }
      p { margin-top: 8px; color: var(--_muted); line-height: 1.5; }
      .actions { display: flex; justify-content: flex-end; gap: 8px; margin-top: 20px; flex-wrap: wrap; }
    `,
  ],
})
export class ConfirmDialogComponent implements AfterViewInit {
  readonly request = input.required<PushConfirmRequest>();
  readonly answered = output<boolean>();
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  private readonly confirmButton = viewChild.required<ElementRef<HTMLButtonElement>>('confirmButton');

  ngAfterViewInit(): void {
    const dialog = this.dialog().nativeElement;
    if (typeof dialog.showModal === 'function') dialog.showModal();
    else dialog.setAttribute('open', '');
    // Danger: the safe choice gets focus first.
    if (this.request().tone !== 'danger') this.confirmButton().nativeElement.focus();
  }

  protected answer(confirmed: boolean, event?: Event): void {
    event?.preventDefault();
    this.dialog().nativeElement.close?.();
    this.answered.emit(confirmed);
  }
}

/** Asks the user to confirm. Uses the product's dialog when `providePushCampaigns({ confirm })` gives one. */
@Injectable({ providedIn: 'root', useFactory: pushCampaignsNotConfigured })
export class PushConfirmService {
  private readonly settings = inject(PushCampaignsSettings);
  private readonly appRef = inject(ApplicationRef);
  private readonly injector = inject(EnvironmentInjector);
  private readonly document = inject(DOCUMENT);

  ask(request: Partial<PushConfirmRequest> & { message: string }): Promise<boolean> {
    const labels = this.settings.labels;
    const full: PushConfirmRequest = {
      title: request.title ?? labels.confirmTitle,
      message: request.message,
      confirmLabel: request.confirmLabel ?? labels.confirmYes,
      cancelLabel: request.cancelLabel ?? labels.confirmNo,
      tone: request.tone ?? 'default',
    };
    if (this.settings.options.confirm) return this.settings.options.confirm(full);

    return new Promise<boolean>((resolve) => {
      const previousFocus = this.document.activeElement as HTMLElement | null;
      const host = this.document.createElement('hpc-confirm-dialog');
      this.document.body.appendChild(host);
      const ref = createComponent(ConfirmDialogComponent, {
        environmentInjector: this.injector,
        hostElement: host,
      });
      ref.setInput('request', full);
      const subscription = ref.instance.answered.subscribe((confirmed) => {
        subscription.unsubscribe();
        this.appRef.detachView(ref.hostView);
        ref.destroy();
        host.remove();
        previousFocus?.focus?.();
        resolve(confirmed);
      });
      this.appRef.attachView(ref.hostView);
      ref.changeDetectorRef.detectChanges();
    });
  }
}
