import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  effect,
  inject,
  input,
  linkedSignal,
  output,
  signal,
  viewChild,
} from '@angular/core';
import {
  cropStep,
  initialCrop,
  maxCropWidth,
  minCropWidth,
  moveCrop,
  resizeCrop,
  type CropArea,
  type PictureSize,
} from '@hexta/push-campaigns-core';
import { PushCampaignsSettings } from '../options';
import { HPC_BASE_STYLES } from '../ui/styles';

let cropperIds = 0;

/**
 * A small cropper with a frame locked to one shape (the same as the React library's, on the shared core logic): drag
 * the frame or move it with the arrow keys (Shift moves further), make it bigger or smaller with + and − or the size
 * slider. The frame is kept in the picture's own pixels and drawn as percentages, so nothing depends on the layout.
 * The image picker draws the frame's part of the picture at the target size (`cropToTarget`).
 */
@Component({
  selector: 'hpc-cropper',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: [HPC_BASE_STYLES, `
    :host { display: block; }
    .cropper { display: flex; flex-direction: column; gap: 8px; max-width: 640px; }
    .stage { position: relative; width: 100%; overflow: hidden; border-radius: var(--_radius-sm); background: #111827; touch-action: none; user-select: none; }
    .image { position: absolute; inset: 0; width: 100%; height: 100%; display: block; pointer-events: none; }
    .frame {
      position: absolute; cursor: move; box-sizing: border-box; border: 2px solid #ffffff; outline: 1px solid rgba(0, 0, 0, 0.6);
      box-shadow: 0 0 0 9999px rgba(15, 23, 42, 0.55);
    }
    .frame:focus-visible { box-shadow: 0 0 0 9999px rgba(15, 23, 42, 0.55), var(--_focus); border-color: var(--_primary); }
    .size { display: flex; align-items: center; gap: 10px; }
    .size input { flex: 1; accent-color: var(--_primary); }
  `],
  template: `
    <div class="cropper">
      <div class="stage" #stage [style.aspect-ratio]="size().width + ' / ' + size().height">
        @if (source(); as url) {
          <img class="image" [src]="url" [alt]="settings.labels.imageAlt" draggable="false" />
        }
        <div
          class="frame"
          role="group"
          tabindex="0"
          [attr.aria-label]="settings.labels.cropFrame"
          [attr.aria-describedby]="description()"
          aria-keyshortcuts="ArrowLeft ArrowRight ArrowUp ArrowDown Shift+ArrowLeft + -"
          data-testid="crop-frame"
          [style.left]="percent(area().x, size().width)"
          [style.top]="percent(area().y, size().height)"
          [style.width]="percent(area().width, size().width)"
          [style.height]="percent(area().height, size().height)"
          (keydown)="onKeyDown($event)"
          (pointerdown)="onPointerDown($event)"
          (pointermove)="onPointerMove($event)"
          (pointerup)="onPointerUp($event)"
          (pointercancel)="onPointerUp($event)"
        ></div>
      </div>
      @if (widest() > smallest()) {
        <div class="size">
          <label class="hpc-label" [for]="id + '-size'">{{ settings.labels.cropSize }}</label>
          <input
            [id]="id + '-size'"
            type="range"
            [min]="round(smallest())"
            [max]="round(widest())"
            step="1"
            [value]="round(area().width)"
            (input)="onSizeInput($any($event.target).value)"
          />
        </div>
      }
    </div>
  `,
})
export class PushCropperComponent {
  protected readonly settings = inject(PushCampaignsSettings);
  protected readonly id = `hpc-cropper-${++cropperIds}`;

  /** The picture. */
  readonly file = input.required<Blob>();
  /** The picture's pixel size. */
  readonly size = input.required<PictureSize>();
  /** Width / height, e.g. 2. */
  readonly aspectRatio = input.required<number>();
  /** Id of the text that explains the cropper. */
  readonly description = input<string | null>(null);
  /** The frame, in picture pixels, whenever it changes (and once at the start). */
  readonly areaChange = output<CropArea>();

  /** The frame; back to the widest centred frame when the picture, its size or the shape changes. */
  protected readonly area = linkedSignal<CropArea>(() => {
    this.file();
    return initialCrop(this.size(), this.aspectRatio());
  });
  protected readonly source = signal<string | null>(null);
  private readonly stage = viewChild.required<ElementRef<HTMLElement>>('stage');
  private drag: { pointer: number; startX: number; startY: number; area: CropArea } | null = null;

  constructor() {
    effect((onCleanup) => {
      const url = URL.createObjectURL(this.file());
      this.source.set(url);
      onCleanup(() => URL.revokeObjectURL(url));
    });
    effect(() => this.areaChange.emit(this.area()));
  }

  protected widest(): number {
    return maxCropWidth(this.size(), this.aspectRatio());
  }

  protected smallest(): number {
    return minCropWidth(this.size(), this.aspectRatio());
  }

  protected percent(value: number, of: number): string {
    return `${(value / of) * 100}%`;
  }

  protected round(value: number): number {
    return Math.round(value);
  }

  protected onKeyDown(event: KeyboardEvent): void {
    const size = this.size();
    const ratio = this.aspectRatio();
    const area = this.area();
    const step = cropStep(size, event.shiftKey);
    let next: CropArea | null = null;
    if (event.key === 'ArrowLeft') next = moveCrop(area, -step, 0, size, ratio);
    else if (event.key === 'ArrowRight') next = moveCrop(area, step, 0, size, ratio);
    else if (event.key === 'ArrowUp') next = moveCrop(area, 0, -step, size, ratio);
    else if (event.key === 'ArrowDown') next = moveCrop(area, 0, step, size, ratio);
    else if (event.key === '+' || event.key === '=') next = resizeCrop(area, 1.1, size, ratio);
    else if (event.key === '-' || event.key === '_') next = resizeCrop(area, 1 / 1.1, size, ratio);
    if (!next) return;
    event.preventDefault();
    this.area.set(next);
  }

  protected onSizeInput(value: string): void {
    const area = this.area();
    this.area.set(resizeCrop(area, Number(value) / area.width, this.size(), this.aspectRatio()));
  }

  protected onPointerDown(event: PointerEvent): void {
    if (event.button !== 0) return;
    (event.currentTarget as HTMLElement | null)?.setPointerCapture?.(event.pointerId);
    this.drag = { pointer: event.pointerId, startX: event.clientX, startY: event.clientY, area: this.area() };
  }

  protected onPointerMove(event: PointerEvent): void {
    const current = this.drag;
    if (!current || current.pointer !== event.pointerId) return;
    const factor = this.pixelsPerScreenPixel();
    this.area.set(
      moveCrop(
        current.area,
        (event.clientX - current.startX) * factor,
        (event.clientY - current.startY) * factor,
        this.size(),
        this.aspectRatio(),
      ),
    );
  }

  protected onPointerUp(event: PointerEvent): void {
    if (this.drag?.pointer === event.pointerId) this.drag = null;
  }

  /** Picture pixels per screen pixel. */
  private pixelsPerScreenPixel(): number {
    const width = this.stage().nativeElement.getBoundingClientRect().width;
    return width > 0 ? this.size().width / width : 1;
  }
}
