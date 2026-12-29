import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { cropToTarget, roundCrop, type CropArea } from '@hexta/push-campaigns-core';
import { firstValueFrom } from 'rxjs';
import { PushCampaignsApi } from '../api';
import { isHttpsUrl } from '../logic/editor-model';
import { checkImageFile, readImageSize } from '../logic/image-check';
import { notificationImageRules, planImage, renderToTarget } from '../logic/notification-image';
import { PushCampaignsSettings } from '../options';
import { problemMessages } from '../ui/problem';
import { HPC_BASE_STYLES } from '../ui/styles';
import { PushCropperComponent } from './cropper.component';

export type PushImageTheme = 'light' | 'dark';

let pickerIds = 0;

/**
 * Light and dark pictures for one language, based on our earlier notification picture picker:
 * - type and size are checked against the configuration first;
 * - a picture of exactly the target size (1024 × 512 for 2:1) is uploaded as it is;
 * - a larger picture of the right shape is scaled down on a canvas;
 * - anything else opens the built-in cropper (`hpc-cropper`, the same as the React library's) locked to the shape;
 *   the frame's part of the picture is drawn at exactly the target size;
 * - scaled and cropped pictures are encoded as JPEG, lowering the quality until they fit the size limit;
 * - uploads go to `POST /images` (multipart: the file and its theme → `{ key, url, … }`); the key is what the campaign
 *   keeps (`imageKeyChange`), the address is for the preview (`imageUrlChange`); a refusal is shown as the server
 *   gives it, and the server's warnings are shown with the upload notice.
 * Or a picture that is already online is used by its https address (any storage or CDN): the key is null then, nothing is
 * uploaded, and it is the only way when the server has no picture store (`limits.upload` false).
 * The dark picture is optional: phones in dark mode fall back to the light one.
 */
@Component({
  selector: 'hpc-image-picker',
  imports: [PushCropperComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './image-picker.component.html',
  styles: [HPC_BASE_STYLES, `
    .nip { display: flex; flex-direction: column; gap: 10px; }
    .grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
    .slot { display: flex; flex-direction: column; gap: 6px; padding: 10px; border: 1px dashed var(--_border); border-radius: var(--_radius-sm); min-width: 0; }
    .slot-label { font-weight: 600; font-size: 0.875rem; }
    .thumb { display: block; width: 100%; aspect-ratio: 2 / 1; object-fit: cover; border-radius: var(--_radius-sm); border: 1px solid var(--_border); background: var(--_surface-muted); }
    .thumb.dark { background: #1c1c1e; }
    .row { display: flex; gap: 6px; flex-wrap: wrap; }
    .address { display: flex; gap: 6px; align-items: center; }
    .address .hpc-input { flex: 1; min-width: 0; }
    .address .hpc-btn { flex: none; }
    .cropper { display: flex; flex-direction: column; gap: 8px; padding: 12px; border: 1px solid var(--_border); border-radius: var(--_radius-sm); background: var(--_surface-muted); }
    .cropper-head { display: flex; justify-content: space-between; align-items: center; gap: 8px; flex-wrap: wrap; }
    @media (max-width: 480px) { .grid { grid-template-columns: minmax(0, 1fr); } }
  `],
})
export class ImagePickerComponent {
  protected readonly settings = inject(PushCampaignsSettings);
  private readonly api = inject(PushCampaignsApi);
  protected readonly id = `hpc-image-${++pickerIds}`;

  readonly imageUrl = input<string | null>(null);
  readonly imageUrlDark = input<string | null>(null);
  /** `GET /config` → `image`. */
  readonly limits = input.required<{ maxBytes: number; aspectRatio: string; upload?: boolean }>();
  readonly disabled = input(false);
  /** Describes the picture for screen readers (e.g. "Picture for தமிழ்"). */
  readonly alt = input<string | null>(null);
  readonly imageUrlChange = output<string | null>();
  readonly imageUrlDarkChange = output<string | null>();
  /** The picture store's key of an uploaded light picture (null when it is removed). Emitted before the address. */
  readonly imageKeyChange = output<string | null>();
  readonly imageKeyDarkChange = output<string | null>();

  protected readonly themes: PushImageTheme[] = ['light', 'dark'];
  protected readonly rules = computed(() => notificationImageRules(this.limits()));
  protected readonly accept = computed(() => this.rules().allowedMimeTypes.join(','));
  protected readonly uploading = signal<PushImageTheme | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);

  protected readonly canUpload = computed(() => this.limits().upload !== false);
  protected readonly typed = signal<Record<PushImageTheme, string>>({ light: '', dark: '' });
  protected readonly invalid = signal<PushImageTheme | null>(null);
  /** The address that did not load, per mode. */
  protected readonly broken = signal<Record<PushImageTheme, string | null>>({ light: null, dark: null });

  // Cropper state
  protected readonly cropTheme = signal<PushImageTheme | null>(null);
  protected readonly cropFile = signal<File | null>(null);
  protected readonly cropSource = signal<{ width: number; height: number } | null>(null);
  /** The cropper's frame, in picture pixels. */
  protected readonly cropArea = signal<CropArea | null>(null);
  protected readonly cropError = signal<string | null>(null);

  protected readonly hint = computed(() =>
    this.settings.text('imageHint', {
      size: this.settings.bytes(this.limits().maxBytes),
      ratio: this.limits().aspectRatio || '2:1',
      exampleWidth: this.rules().targetWidth,
      exampleHeight: this.rules().targetHeight,
    }),
  );
  protected readonly autoNote = computed(() =>
    this.settings.text('imageAutoNote', {
      width: this.rules().targetWidth,
      height: this.rules().targetHeight,
      ratio: this.limits().aspectRatio || '2:1',
    }),
  );

  /** Reads the pixel size (replaceable in tests). */
  protected measure: (file: Blob) => Promise<{ width: number; height: number }> = readImageSize;
  /** Scales or re-encodes on a canvas (replaceable in tests). */
  protected render: typeof renderToTarget = renderToTarget;
  /** Draws the cropper's frame at the target size within the size limit (replaceable in tests). */
  protected crop: typeof cropToTarget = cropToTarget;

  protected slotName(theme: PushImageTheme): string {
    return theme === 'light' ? this.settings.labels.imageLight : this.settings.labels.imageDark;
  }

  protected urlFor(theme: PushImageTheme): string | null {
    return theme === 'light' ? this.imageUrl() : this.imageUrlDark();
  }

  protected async picked(theme: PushImageTheme, input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    input.value = '';
    if (file) await this.choose(theme, file);
  }

  /** Checks a picked file and uploads it, scales it, or opens the cropper (public for tests and drag and drop). */
  async choose(theme: PushImageTheme, file: File): Promise<void> {
    this.invalid.set(null);
    this.error.set(null);
    this.notice.set(null);
    const problem = checkImageFile(file, this.limits());
    if (problem) {
      this.error.set(
        problem.kind === 'notImage'
          ? this.settings.labels.imageNotImage
          : this.settings.text('imageTooBig', {
              size: this.settings.bytes(problem.bytes),
              max: this.settings.bytes(problem.maxBytes),
            }),
      );
      return;
    }
    let size: { width: number; height: number };
    try {
      size = await this.measure(file);
    } catch {
      this.error.set(this.settings.labels.imageUnreadable);
      return;
    }
    const rules = this.rules();
    const plan = planImage(size, rules);
    if (plan === 'asIs') {
      await this.upload(theme, file);
      return;
    }
    if (plan === 'scale') {
      try {
        const scaled = await this.render(file, rules);
        if (scaled) {
          await this.upload(theme, this.asFile(scaled, theme));
          return;
        }
      } catch {
        // Fall through to the cropper, as the original does.
      }
    }
    this.cropTheme.set(theme);
    this.cropFile.set(file);
    this.cropSource.set(size);
    this.cropArea.set(null);
    this.cropError.set(null);
  }

  protected cancelCrop(): void {
    this.cropTheme.set(null);
    this.cropFile.set(null);
    this.cropSource.set(null);
    this.cropArea.set(null);
    this.cropError.set(null);
  }

  /** Draws the frame's part at the target size (JPEG, quality stepped down to fit) and uploads it. */
  protected async uploadCropped(): Promise<void> {
    const theme = this.cropTheme();
    const file = this.cropFile();
    const area = this.cropArea();
    if (!theme || !file || !area) {
      this.cropError.set(this.settings.labels.cropWait);
      return;
    }
    const rules = this.rules();
    let output: Blob | null;
    try {
      output = await this.crop(file, roundCrop(area), rules);
    } catch {
      this.error.set(this.settings.labels.cropFailed);
      this.cancelCrop();
      return;
    }
    if (!output) {
      this.cropError.set(this.settings.text('imageStillTooBig', { max: this.settings.bytes(rules.maxFileSizeBytes) }));
      return;
    }
    if (await this.upload(theme, this.asFile(output, theme))) this.cancelCrop();
  }

  protected clear(theme: PushImageTheme): void {
    if (this.cropTheme() === theme) this.cancelCrop();
    this.invalid.set(null);
    this.error.set(null);
    this.notice.set(null);
    (theme === 'light' ? this.imageKeyChange : this.imageKeyDarkChange).emit(null);
    (theme === 'light' ? this.imageUrlChange : this.imageUrlDarkChange).emit(null);
  }

  protected setTyped(theme: PushImageTheme, value: string): void {
    this.typed.update((all) => ({ ...all, [theme]: value }));
  }

  protected setBroken(theme: PushImageTheme, url: string | null): void {
    this.broken.update((all) => ({ ...all, [theme]: url }));
  }

  /** Uses the typed web address (on Enter, the button, or leaving the field, so a typed address is never lost). */
  protected applyAddress(theme: PushImageTheme): void {
    const address = this.typed()[theme].trim();
    if (!address) {
      if (this.invalid() === theme) {
        this.invalid.set(null);
        this.error.set(null);
      }
      return;
    }
    this.notice.set(null);
    if (!isHttpsUrl(address)) {
      this.invalid.set(theme);
      this.error.set(this.settings.labels.imageAddressInvalid);
      return;
    }
    this.invalid.set(null);
    this.error.set(null);
    this.setTyped(theme, '');
    (theme === 'light' ? this.imageKeyChange : this.imageKeyDarkChange).emit(null);
    (theme === 'light' ? this.imageUrlChange : this.imageUrlDarkChange).emit(address);
    this.notice.set(this.settings.text('imageAddressUsed', { slot: this.slotName(theme) }));
  }

  private asFile(blob: Blob, theme: PushImageTheme): File {
    return new File([blob], `push-${theme}.jpg`, { type: blob.type || 'image/jpeg' });
  }

  private async upload(theme: PushImageTheme, file: File): Promise<boolean> {
    this.uploading.set(theme);
    try {
      const result = await firstValueFrom(this.api.uploadImage(file, theme));
      (theme === 'light' ? this.imageKeyChange : this.imageKeyDarkChange).emit(result.key ?? null);
      (theme === 'light' ? this.imageUrlChange : this.imageUrlDarkChange).emit(result.url);
      const uploaded = this.settings.text('imageUploaded', {
        slot: this.slotName(theme),
        width: result.width ?? this.rules().targetWidth,
        height: result.height ?? this.rules().targetHeight,
      });
      this.notice.set([uploaded, ...(result.warnings ?? [])].join(' '));
      return true;
    } catch (error) {
      const messages = problemMessages(error);
      this.error.set(
        messages.length
          ? this.settings.text('imageRefused', { reason: messages.join(' ') })
          : this.settings.labels.imageUploadFailed,
      );
      return false;
    } finally {
      this.uploading.set(null);
    }
  }
}
