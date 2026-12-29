import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { cropToTarget, type CropArea, type NotificationImageRules } from '@hexta/push-campaigns-core';
import { providePushCampaigns } from '../options';
import { ImagePickerComponent, PushImageTheme } from './image-picker.component';

type Testable = {
  measure: (file: Blob) => Promise<{ width: number; height: number }>;
  render: (source: Blob, rules: unknown) => Promise<Blob | null>;
  crop: (source: Blob, area: CropArea, rules: NotificationImageRules) => Promise<Blob | null>;
  cropTheme: () => PushImageTheme | null;
};

describe('ImagePickerComponent', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<ImagePickerComponent>;
  let picker: ImagePickerComponent & Testable;
  let light: (string | null)[];
  let dark: (string | null)[];
  let lightKeys: (string | null)[];
  let size: { width: number; height: number };
  let rendered: Blob[];
  let crops: { area: CropArea; rules: NotificationImageRules }[];
  let cropResult: () => Promise<Blob | null>;

  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await new Promise((resolve) => setTimeout(resolve, 2));
      TestBed.tick();
    }
  }

  const root = () => fixture.nativeElement as HTMLElement;
  const file = (type: string, bytes = 1000) => new File([new Uint8Array(bytes)], 'offer.' + type.split('/')[1], { type });
  const buttonNamed = (label: string) =>
    [...root().querySelectorAll('button')].find((button) => button.textContent?.trim() === label) as HTMLButtonElement;
  const frame = () => root().querySelector('[role="group"][aria-label="Crop area. Use the arrow keys to move it."]') as HTMLElement;

  beforeEach(() => {
    // jsdom has no object URLs; the cropper shows the picture through one.
    if (!URL.createObjectURL) {
      URL.createObjectURL = () => 'blob:test';
      URL.revokeObjectURL = () => {};
    }
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'platform' })],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ImagePickerComponent);
    fixture.componentRef.setInput('limits', { maxBytes: 1048576, aspectRatio: '2:1' });
    picker = fixture.componentInstance as ImagePickerComponent & Testable;
    light = [];
    dark = [];
    rendered = [];
    crops = [];
    picker.imageUrlChange.subscribe((url) => light.push(url));
    picker.imageUrlDarkChange.subscribe((url) => dark.push(url));
    lightKeys = [];
    picker.imageKeyChange.subscribe((key) => lightKeys.push(key));
    size = { width: 1024, height: 512 };
    picker.measure = async () => size;
    picker.render = async (source) => {
      rendered.push(source);
      return new Blob([new Uint8Array(500)], { type: 'image/jpeg' });
    };
    cropResult = async () => new Blob([new Uint8Array(800)], { type: 'image/jpeg' });
    picker.crop = async (_source, area, rules) => {
      crops.push({ area, rules });
      return cropResult();
    };
  });

  afterEach(() => http.verify());

  it('has light and dark slots, the dark one optional, and explains the sizes', async () => {
    await settle();
    expect(root().querySelector('[data-testid="slot-light"]')?.textContent).toContain('Light mode');
    expect(root().querySelector('[data-testid="slot-dark"]')?.textContent).toContain('Dark mode (optional)');
    expect(root().textContent).toContain('A 1024 × 512 picture is used as it is');
    expect(root().querySelector('input[type="file"]')?.getAttribute('accept')).toBe('image/jpeg,image/png,image/webp');
  });

  it('uploads an exact 1024 × 512 picture as it is', async () => {
    const original = file('image/png');
    const choosing = picker.choose('light', original);
    await settle();
    const request = http.expectOne({ method: 'POST', url: '/api/push/images' });
    expect(((request.request.body as FormData).get('file') as File).name).toBe(original.name);
    expect((request.request.body as FormData).get('theme')).toBe('light');
    request.flush({ key: 'campaigns/2026/12/l.png', url: 'https://cdn.example.com/light.png', warnings: ['The picture is not 2:1.'] });
    await choosing;
    expect(lightKeys).toEqual(['campaigns/2026/12/l.png']);
    expect(light).toEqual(['https://cdn.example.com/light.png']);
    await settle();
    expect(root().textContent).toContain('The picture is not 2:1.');
    expect(rendered).toEqual([]);
  });

  it('scales a larger 2:1 picture on a canvas, into the dark slot', async () => {
    size = { width: 2048, height: 1024 };
    const choosing = picker.choose('dark', file('image/jpeg'));
    await settle();
    const request = http.expectOne('/api/push/images');
    expect(((request.request.body as FormData).get('file') as File).name).toBe('push-dark.jpg');
    request.flush({ url: 'https://cdn.example.com/dark.jpg' });
    await choosing;
    expect(rendered.length).toBe(1);
    expect(dark).toEqual(['https://cdn.example.com/dark.jpg']);
    expect(light).toEqual([]);
  });

  it('opens the built-in cropper for other shapes, and uploads the 1024 × 512 crop of the frame', async () => {
    size = { width: 1000, height: 1000 };
    await picker.choose('light', file('image/webp'));
    await settle();
    http.expectNone('/api/push/images');
    expect(picker.cropTheme()).toBe('light');
    expect(root().querySelector('[data-testid="cropper"]')?.textContent).toContain('Crop the Light mode picture to 1024 × 512 (2:1)');
    expect(root().textContent).toContain('Original 1000 × 1000');
    expect(root().querySelector<HTMLButtonElement>('button[aria-label="Choose Light mode picture"]')!.disabled).toBe(true);

    // Move the frame down with the keyboard: 10 pixels per press (1 % of 1000).
    frame().dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true, cancelable: true }));
    await settle();
    buttonNamed('Upload cropped picture').click();
    await settle();
    expect(crops).toHaveLength(1);
    expect(crops[0]!.area).toEqual({ x: 0, y: 260, width: 1000, height: 500 });
    expect(crops[0]!.rules).toMatchObject({ targetWidth: 1024, targetHeight: 512, aspectRatio: 2 });
    const request = http.expectOne('/api/push/images');
    expect(((request.request.body as FormData).get('file') as File).name).toBe('push-light.jpg');
    request.flush({ url: 'https://cdn.example.com/crop.jpg' });
    await settle();
    expect(light).toEqual(['https://cdn.example.com/crop.jpg']);
    expect(picker.cropTheme()).toBeNull();
    expect(root().querySelector('[data-testid="cropper"]')).toBeNull();
  });

  it('says when even the lowest quality is too big, and cancels the crop', async () => {
    size = { width: 300, height: 400 };
    cropResult = async () => null;
    await picker.choose('light', file('image/png'));
    await settle();
    buttonNamed('Upload cropped picture').click();
    await settle();
    expect(root().querySelector('[role="alert"]')?.textContent).toContain(
      'Even at lower quality this picture is over 1 MB. Try a simpler picture.',
    );
    http.expectNone('/api/push/images');
    buttonNamed('Cancel').click();
    await settle();
    expect(root().querySelector('[data-testid="cropper"]')).toBeNull();
  });

  it('says so when the picture cannot be drawn for cropping', async () => {
    size = { width: 300, height: 400 };
    cropResult = async () => {
      throw new Error('Failed to load image');
    };
    await picker.choose('light', file('image/png'));
    await settle();
    buttonNamed('Upload cropped picture').click();
    await settle();
    expect(root().querySelector('[role="alert"]')?.textContent).toContain('This picture could not be opened for cropping.');
    expect(root().querySelector('[data-testid="cropper"]')).toBeNull();
  });

  it('draws the frame at 1024 × 512 as JPEG, stepping the quality down to fit the limit', async () => {
    const drawn: number[][] = [];
    const qualities: number[] = [];
    const canvas = {
      width: 0,
      height: 0,
      getContext: () => ({
        fillStyle: '',
        imageSmoothingQuality: '',
        fillRect: () => {},
        drawImage: (...args: unknown[]) => drawn.push(args.slice(1) as number[]),
      }),
      toBlob: (done: (blob: Blob) => void, type: string, quality: number) => {
        qualities.push(quality);
        // Over the 1 MB limit until the quality is 0.78.
        done(new Blob([new Uint8Array(quality > 0.8 ? 2 * 1048576 : 900_000)], { type }));
      },
    };
    const createElement = document.createElement.bind(document);
    const canvasSpy = vi
      .spyOn(document, 'createElement')
      .mockImplementation(((tag: string) =>
        tag === 'canvas' ? (canvas as unknown as HTMLCanvasElement) : createElement(tag)) as typeof document.createElement);
    const OriginalImage = globalThis.Image;
    globalThis.Image = class {
      onload: (() => void) | null = null;
      onerror: (() => void) | null = null;
      set src(_url: string) {
        setTimeout(() => this.onload?.());
      }
    } as unknown as typeof Image;
    try {
      size = { width: 3000, height: 2000 };
      picker.crop = cropToTarget;
      await picker.choose('dark', file('image/png'));
      await settle();
      buttonNamed('Upload cropped picture').click();
      await settle();
      expect(canvas.width).toBe(1024);
      expect(canvas.height).toBe(512);
      expect(drawn).toEqual([[0, 250, 3000, 1500, 0, 0, 1024, 512]]);
      expect(qualities).toEqual([0.92, 0.85, 0.78]);
      const request = http.expectOne('/api/push/images');
      const uploaded = (request.request.body as FormData).get('file') as File;
      expect(uploaded.type).toBe('image/jpeg');
      expect(uploaded.size).toBe(900_000);
      expect((request.request.body as FormData).get('theme')).toBe('dark');
      request.flush({ url: 'https://cdn.example.com/dark.jpg' });
      await settle();
      expect(dark).toEqual(['https://cdn.example.com/dark.jpg']);
    } finally {
      canvasSpy.mockRestore();
      globalThis.Image = OriginalImage;
    }
  });

  it('refuses other types and big files before uploading', async () => {
    await picker.choose('light', file('image/gif'));
    await settle();
    expect(root().querySelector('[role="alert"]')?.textContent).toContain('Choose a JPG, PNG or WebP picture.');
    await picker.choose('light', file('image/png', 2 * 1048576));
    await settle();
    expect(root().querySelector('[role="alert"]')?.textContent).toContain('The limit is 1 MB');
    http.expectNone('/api/push/images');
  });

  it('shows the server’s refusal clearly', async () => {
    const choosing = picker.choose('light', file('image/png'));
    await settle();
    http
      .expectOne('/api/push/images')
      .flush(
        { title: 'One or more validation errors occurred.', status: 400, errors: { file: ['The picture is larger than 1 MB.'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await choosing;
    await settle();
    expect(root().querySelector('[role="alert"]')?.textContent).toContain('The server did not accept this picture: The picture is larger than 1 MB.');
    expect(light).toEqual([]);
  });

  it('shows each picture with alt text and removes it', async () => {
    fixture.componentRef.setInput('imageUrl', 'https://cdn.example.com/l.png');
    fixture.componentRef.setInput('imageUrlDark', 'https://cdn.example.com/d.png');
    fixture.componentRef.setInput('alt', 'Picture for தமிழ்');
    await settle();
    expect(root().querySelector('[data-testid="thumb-dark"]')?.getAttribute('alt')).toBe('Picture for தமிழ் (Dark mode (optional))');
    const remove = [...root().querySelectorAll('button')].find((button) => button.textContent?.trim() === 'Remove Dark mode (optional) picture')!;
    remove.click();
    expect(dark).toEqual([null]);
    expect(light).toEqual([]);
  });

  it('uses a picture by its web address, without a key or an upload, and refuses one that is not https', async () => {
    await settle();
    const field = root().querySelector<HTMLInputElement>('input[aria-label="Light mode picture web address"]')!;
    const type = (value: string) => {
      field.value = value;
      field.dispatchEvent(new Event('input'));
    };
    type('http://cdn.example.com/a.png');
    field.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', cancelable: true }));
    await settle();
    expect(light).toEqual([]);
    expect(field.getAttribute('aria-invalid')).toBe('true');
    expect(root().querySelector('[role="alert"]')?.textContent).toContain('starting with https://');

    type(' https://minio.example.com/push/a.png?X-Amz-Signature=ab%2Fc ');
    field.dispatchEvent(new Event('blur'));
    await settle();
    expect(lightKeys).toEqual([null]);
    expect(light).toEqual(['https://minio.example.com/push/a.png?X-Amz-Signature=ab%2Fc']);
    expect(field.value).toBe('');
    expect(root().querySelector('[role="alert"]')).toBeNull();
    http.expectNone('/api/push/images');
  });

  it('says when the picture does not load', async () => {
    fixture.componentRef.setInput('imageUrl', 'https://cdn.example.com/missing.png');
    await settle();
    root().querySelector('[data-testid="thumb-light"]')!.dispatchEvent(new Event('error'));
    await settle();
    expect(root().textContent).toContain('This picture could not be loaded.');
  });

  it('offers only the web address when the server has no picture store', async () => {
    fixture.componentRef.setInput('limits', { maxBytes: 1048576, aspectRatio: '2:1', upload: false });
    await settle();
    expect(root().querySelector('input[type="file"]')).toBeNull();
    expect(root().querySelectorAll('input[type="url"]')).toHaveLength(2);
  });
});
