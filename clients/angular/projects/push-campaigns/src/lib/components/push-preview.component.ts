import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { applyTokens } from '../logic/text';
import { PushDeviceKind } from '../models';
import { PushCampaignsSettings } from '../options';
import { HPC_BASE_STYLES } from '../ui/styles';
import { HpcTabOption, HpcTabsComponent } from '../ui/tabs';

let previewIds = 0;

/**
 * How the push looks on Android, iPhone and in a browser, in light or dark mode (the light/dark toggle and the
 * `{FirstName}` sample come from our earlier send page). A close likeness, not a pixel copy: each system decides the
 * final look, and phones show the picture when the notification is expanded.
 */
@Component({
  selector: 'hpc-push-preview',
  imports: [HpcTabsComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="bar">
      @if (tabs().length > 1) {
        <hpc-tabs [options]="tabs()" [(value)]="device" [label]="settings.labels.sectionPreview" [idPrefix]="id" [panelId]="id + '-panel'" />
      }
      <div class="theme" role="group" [attr.aria-label]="settings.labels.previewTheme">
        <button type="button" [attr.aria-pressed]="theme() === 'light'" (click)="theme.set('light')">{{ settings.labels.previewLight }}</button>
        <button type="button" [attr.aria-pressed]="theme() === 'dark'" (click)="theme.set('dark')">{{ settings.labels.previewDark }}</button>
      </div>
    </div>
    <div
      class="stage"
      [class.dark]="theme() === 'dark'"
      [id]="id + '-panel'"
      role="tabpanel"
      [attr.aria-labelledby]="tabs().length > 1 ? id + '-' + device() : null"
      [attr.data-theme]="theme()"
    >
      @switch (device()) {
        @case ('android') {
          <div class="card android" data-testid="preview-android">
            <div class="row">
              <span class="app-icon" aria-hidden="true">{{ initial() }}</span>
              <span class="app">{{ appName() }}</span>
              <span class="dot" aria-hidden="true">•</span>
              <span class="time">{{ settings.labels.previewNow }}</span>
            </div>
            <div class="text" [attr.dir]="dir()" [attr.lang]="lang()">
              <strong>{{ shownTitle() }}</strong>
              <span>{{ shownBody() }}</span>
            </div>
            @if (shownImage()) {
              <img [src]="shownImage()" [alt]="settings.labels.imageAlt" class="picture" />
            }
          </div>
        }
        @case ('ios') {
          <div class="card ios" data-testid="preview-ios">
            <div class="row">
              <span class="app-icon" aria-hidden="true">{{ initial() }}</span>
              <span class="app">{{ appName() }}</span>
              <span class="time">{{ settings.labels.previewNow }}</span>
            </div>
            <div class="ios-body">
              <div class="text" [attr.dir]="dir()" [attr.lang]="lang()">
                <strong>{{ shownTitle() }}</strong>
                <span>{{ shownBody() }}</span>
              </div>
              @if (shownImage()) {
                <img [src]="shownImage()" [alt]="settings.labels.imageAlt" class="thumb" />
              }
            </div>
          </div>
        }
        @default {
          <div class="card browser" data-testid="preview-browser">
            <div class="row">
              <span class="app-icon" aria-hidden="true">{{ initial() }}</span>
              <span class="app">{{ appName() }}</span>
              <span class="site">{{ site() }}</span>
            </div>
            @if (shownImage()) {
              <img [src]="shownImage()" [alt]="settings.labels.imageAlt" class="picture" />
            }
            <div class="text" [attr.dir]="dir()" [attr.lang]="lang()">
              <strong>{{ shownTitle() }}</strong>
              <span>{{ shownBody() }}</span>
            </div>
          </div>
        }
      }
    </div>
    @if (imageNote()) {
      <p class="hpc-hint note" data-testid="preview-image-note">{{ imageNote() }}</p>
    }
    @if (shownImage() && device() !== 'browser') {
      <p class="hpc-hint note">{{ settings.labels.previewNote }}</p>
    }
    @for (item of usedTokens(); track item.token) {
      <p class="hpc-hint note" data-testid="preview-token">{{ settings.text('previewSample', { token: '{' + item.token + '}', sample: item.sample }) }}</p>
    }
  `,
  styles: [
    HPC_BASE_STYLES,
    `
      .bar { display: flex; flex-direction: column; gap: 8px; }
      .theme { display: inline-flex; align-self: flex-end; gap: 2px; padding: 2px; border-radius: var(--_radius-sm); background: var(--_surface-muted); }
      .theme button { border: 0; background: transparent; color: var(--_muted); font: inherit; font-size: 0.75rem; font-weight: 600; padding: 4px 10px; border-radius: 6px; cursor: pointer; }
      .theme button[aria-pressed='true'] { background: var(--_surface); color: var(--_text); box-shadow: var(--_shadow); }
      .stage { margin-top: 10px; padding: 16px; border-radius: var(--_radius); background: linear-gradient(160deg, #e2e8f0, #cbd5e1); }
      .stage.dark { background: linear-gradient(160deg, #334155, #0f172a); }
      .card { font-family: system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif; color: #1c1c1e; overflow: hidden; }
      .android { background: #f8fafc; border-radius: 20px; padding: 12px 14px; }
      .ios { background: rgba(242, 242, 247, 0.95); border-radius: 18px; padding: 10px 12px; }
      .browser { background: #ffffff; border-radius: 8px; padding: 10px 12px; box-shadow: 0 6px 20px rgba(0, 0, 0, 0.25); max-width: 360px; margin-left: auto; }
      .dark .android { background: #2b2d31; color: #f2f2f7; }
      .dark .ios { background: rgba(28, 28, 30, 0.95); color: #ffffff; }
      .dark .browser { background: #202124; color: #e8eaed; }
      .row { display: flex; align-items: center; gap: 6px; font-size: 0.75rem; color: #636366; }
      .dark .row { color: rgba(255, 255, 255, 0.65); }
      .app-icon {
        display: inline-grid; place-items: center; width: 18px; height: 18px; border-radius: 5px;
        background: var(--_primary); color: var(--_on-primary); font-size: 0.625rem; font-weight: 700;
      }
      .ios .app-icon { width: 20px; height: 20px; border-radius: 6px; }
      .app { font-weight: 600; }
      .ios .app { text-transform: uppercase; letter-spacing: 0.02em; font-weight: 500; }
      .ios .time { margin-left: auto; }
      .site { margin-left: auto; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; max-width: 50%; }
      .text { display: flex; flex-direction: column; gap: 2px; margin-top: 6px; font-size: 0.875rem; line-height: 1.35; min-width: 0; }
      .text[dir='rtl'] { text-align: right; }
      .text strong { font-weight: 600; overflow-wrap: anywhere; }
      .text span { opacity: 0.85; overflow-wrap: anywhere; display: -webkit-box; -webkit-line-clamp: 4; -webkit-box-orient: vertical; overflow: hidden; }
      .ios-body { display: flex; gap: 10px; align-items: flex-start; }
      .ios-body .text { flex: 1; }
      .thumb { width: 44px; height: 44px; border-radius: 8px; object-fit: cover; margin-top: 6px; flex: none; }
      .picture { display: block; width: 100%; aspect-ratio: 2 / 1; object-fit: cover; border-radius: 10px; margin-top: 8px; }
      .browser .picture { border-radius: 4px; margin: 8px 0 0; }
      .note { margin-top: 8px; }
    `,
  ],
})
export class PushPreviewComponent {
  protected readonly settings = inject(PushCampaignsSettings);
  protected readonly id = `hpc-preview-${++previewIds}`;

  readonly title = input('');
  readonly body = input('');
  /** Light-mode picture. */
  readonly imageUrl = input<string | null>(null);
  /** Dark-mode picture; falls back to the light one (and the other way round). */
  readonly imageUrlDark = input<string | null>(null);
  /** Writing direction of the text. */
  readonly dir = input<'ltr' | 'rtl'>('ltr');
  /** Language tag of the text. */
  readonly lang = input<string | null>(null);
  /** Shown under the mock-ups, e.g. that the picture comes from the default language. */
  readonly imageNote = input<string | null>(null);
  /** Which previews to offer (the devices the sender reaches). */
  readonly devices = input<PushDeviceKind[]>(['android', 'ios', 'browser']);
  /** Shown as the app (and in the browser, as the site). Defaults to the `appName` label. */
  readonly appLabel = input<string | null>(null);

  protected readonly device = signal<PushDeviceKind>('android');
  /** Phone theme shown. */
  readonly theme = signal<'light' | 'dark'>('light');

  protected readonly tabs = computed<HpcTabOption<PushDeviceKind>[]>(() => {
    const names: Record<PushDeviceKind, string> = {
      android: this.settings.labels.previewAndroid,
      ios: this.settings.labels.previewIos,
      browser: this.settings.labels.previewBrowser,
    };
    const devices = this.devices().length ? this.devices() : (['android', 'ios', 'browser'] as PushDeviceKind[]);
    return devices.map((value) => ({ value, label: names[value] }));
  });

  protected readonly appName = computed(() => this.appLabel() || this.settings.labels.appName);
  protected readonly initial = computed(() => this.appName().trim().charAt(0).toUpperCase() || '•');
  protected readonly shownTitle = computed(
    () => applyTokens(this.title().trim(), this.settings.tokens) || this.settings.labels.previewTitlePlaceholder,
  );
  protected readonly shownBody = computed(
    () => applyTokens(this.body().trim(), this.settings.tokens) || this.settings.labels.previewBodyPlaceholder,
  );
  protected readonly shownImage = computed(() =>
    this.theme() === 'dark' ? this.imageUrlDark() || this.imageUrl() : this.imageUrl() || this.imageUrlDark(),
  );
  /** Tokens the text uses, for the "{FirstName} shows as Priya" line. */
  protected readonly usedTokens = computed(() => {
    const text = `${this.title()} ${this.body()}`.toLowerCase();
    return this.settings.tokens.filter((item) => text.includes(`{${item.token.toLowerCase()}}`));
  });
  protected readonly site = computed(() => {
    try {
      return globalThis.location?.host ?? '';
    } catch {
      return '';
    }
  });

  constructor() {
    // Keep the chosen tab valid when the devices change.
    effect(() => {
      const tabs = this.tabs();
      if (tabs.length && !tabs.some((tab) => tab.value === this.device())) this.device.set(tabs[0]!.value);
    });
  }
}
