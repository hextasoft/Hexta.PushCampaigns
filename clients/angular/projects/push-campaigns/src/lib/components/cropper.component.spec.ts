import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { CropArea } from '@hexta/push-campaigns-core';
import { providePushCampaigns } from '../options';
import { PushCropperComponent } from './cropper.component';

describe('PushCropperComponent', () => {
  let fixture: ComponentFixture<PushCropperComponent>;
  let areas: CropArea[];

  const root = () => fixture.nativeElement as HTMLElement;
  const frame = () => root().querySelector('[role="group"]') as HTMLElement;
  const last = () => areas.at(-1)!;

  async function press(key: string, shiftKey = false): Promise<void> {
    const event = new KeyboardEvent('keydown', { key, shiftKey, bubbles: true, cancelable: true });
    frame().dispatchEvent(event);
    await fixture.whenStable();
  }

  async function start(size: { width: number; height: number }, aspectRatio = 2): Promise<void> {
    fixture.componentRef.setInput('file', new Blob(['x'], { type: 'image/png' }));
    fixture.componentRef.setInput('size', size);
    fixture.componentRef.setInput('aspectRatio', aspectRatio);
    await fixture.whenStable();
  }

  beforeEach(() => {
    if (!URL.createObjectURL) {
      URL.createObjectURL = () => 'blob:test';
      URL.revokeObjectURL = () => {};
    }
    TestBed.configureTestingModule({ providers: [providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'platform' })] });
    fixture = TestBed.createComponent(PushCropperComponent);
    areas = [];
    fixture.componentInstance.areaChange.subscribe((area) => areas.push(area));
  });

  it('starts with the widest 2:1 frame, centred, labelled for keyboard and screen reader users', async () => {
    await start({ width: 3000, height: 2000 });
    fixture.componentRef.setInput('description', 'crop-help');
    await fixture.whenStable();
    expect(last()).toEqual({ x: 0, y: 250, width: 3000, height: 1500 });
    expect(frame().getAttribute('aria-label')).toBe('Crop area. Use the arrow keys to move it.');
    expect(frame().getAttribute('aria-describedby')).toBe('crop-help');
    expect(frame().getAttribute('tabindex')).toBe('0');
    expect(frame().getAttribute('aria-keyshortcuts')).toContain('ArrowLeft');
    expect(frame().style.width).toBe('100%');
    expect(root().querySelector('img')?.getAttribute('alt')).toBe('Picture for the push');
  });

  it('moves with the arrow keys (further with Shift), resizes with + and − and the slider, and stays inside', async () => {
    await start({ width: 3000, height: 2000 });

    await press('-');
    expect(Math.round(last().width)).toBe(2727);

    const slider = root().querySelector('input[type="range"]') as HTMLInputElement;
    expect(root().querySelector(`label[for="${slider.id}"]`)?.textContent).toBe('Frame size');
    expect(slider.min).toBe('600');
    expect(slider.max).toBe('3000');
    slider.value = '1500';
    slider.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(last()).toEqual({ x: 750, y: 625, width: 1500, height: 750 }); // around the centre

    await press('ArrowRight', true);
    expect(last().x).toBe(1050); // 10 % of the width
    await press('ArrowRight', true);
    await press('ArrowRight', true);
    expect(last().x).toBe(1500); // stopped at the edge
    await press('ArrowUp');
    expect(last().y).toBe(595); // 1 %
    await press('ArrowLeft');
    expect(last().x).toBe(1470);
    await press('ArrowDown');
    expect(last().y).toBe(625);
    await press('+');
    expect(last().width).toBeCloseTo(1650);
    expect(parseFloat(frame().style.left)).toBeCloseTo((last().x / 3000) * 100);
  });

  it('keeps the shape locked whatever the keys do', async () => {
    await start({ width: 1000, height: 1000 });
    expect(last()).toEqual({ x: 0, y: 250, width: 1000, height: 500 });
    for (const key of ['-', '-', '-', 'ArrowDown', '+', '=', '_', 'ArrowRight', '+', '+', '+', '+', '+']) {
      await press(key);
      expect(last().width / last().height).toBeCloseTo(2);
      expect(last().x).toBeGreaterThanOrEqual(0);
      expect(last().y).toBeGreaterThanOrEqual(0);
      expect(last().x + last().width).toBeLessThanOrEqual(1000);
      expect(last().y + last().height).toBeLessThanOrEqual(1000);
    }
    expect(last().width).toBe(1000); // never wider than the picture allows
  });

  it('ignores other keys and lets them through', async () => {
    await start({ width: 3000, height: 2000 });
    const before = areas.length;
    const event = new KeyboardEvent('keydown', { key: 'Tab', bubbles: true, cancelable: true });
    frame().dispatchEvent(event);
    await fixture.whenStable();
    expect(event.defaultPrevented).toBe(false);
    expect(areas.length).toBe(before);
  });

  it('moves with a drag, in picture pixels', async () => {
    await start({ width: 3000, height: 2000 });
    await press('-');
    const stage = root().querySelector('.stage') as HTMLElement;
    vi.spyOn(stage, 'getBoundingClientRect').mockReturnValue({ width: 300 } as DOMRect); // 10 picture pixels per screen pixel
    const startArea = last();
    const pointer = (type: string, clientX: number, clientY: number) => {
      const event = new MouseEvent(type, { clientX, clientY, button: 0, bubbles: true }) as MouseEvent & { pointerId: number };
      Object.defineProperty(event, 'pointerId', { value: 1 });
      frame().dispatchEvent(event);
    };
    pointer('pointerdown', 100, 100);
    pointer('pointermove', 90, 105);
    pointer('pointerup', 90, 105);
    await fixture.whenStable();
    expect(last().x).toBeCloseTo(startArea.x - 100);
    expect(last().y).toBeCloseTo(startArea.y + 50);
  });

  it('starts again with a new picture', async () => {
    await start({ width: 3000, height: 2000 });
    await press('-');
    await press('ArrowLeft');
    await start({ width: 800, height: 800 });
    expect(last()).toEqual({ x: 0, y: 200, width: 800, height: 400 });
    expect(root().querySelector('input[type="range"]')).not.toBeNull();
  });
});
