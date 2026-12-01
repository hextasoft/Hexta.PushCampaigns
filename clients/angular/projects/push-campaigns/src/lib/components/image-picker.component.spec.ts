import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { providePushCampaigns } from '../options';
import { ImagePickerComponent, PushImageTheme } from './image-picker.component';

type Testable = {
  measure: (file: Blob) => Promise<{ width: number; height: number }>;
  render: (source: Blob, rules: unknown) => Promise<Blob | null>;
  cropTheme: () => PushImageTheme | null;
  onCropped(event: { blob: Blob; width: number; height: number }): void;
  uploadCropped(): Promise<void>;
};

describe('ImagePickerComponent (ported from ZippDrive)', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<ImagePickerComponent>;
  let picker: ImagePickerComponent & Testable;
  let light: (string | null)[];
  let dark: (string | null)[];
  let lightKeys: (string | null)[];
  let size: { width: number; height: number };
  let rendered: Blob[];

  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await new Promise((resolve) => setTimeout(resolve, 2));
      TestBed.tick();
    }
  }

  const root = () => fixture.nativeElement as HTMLElement;
  const file = (type: string, bytes = 1000) => new File([new Uint8Array(bytes)], 'offer.' + type.split('/')[1], { type });

  beforeEach(() => {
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

  it('opens the cropper for other shapes, and uploads the 1024 × 512 crop', async () => {
    size = { width: 1000, height: 1000 };
    await picker.choose('light', file('image/webp'));
    await settle();
    http.expectNone('/api/push/images');
    expect(picker.cropTheme()).toBe('light');
    expect(root().querySelector('[data-testid="cropper"]')?.textContent).toContain('Crop the Light mode picture to 1024 × 512 (2:1)');
    expect(root().textContent).toContain('Original 1000 × 1000');

    picker.onCropped({ blob: new Blob([new Uint8Array(800)], { type: 'image/jpeg' }), width: 1024, height: 512 });
    const uploading = picker.uploadCropped();
    await settle();
    http.expectOne('/api/push/images').flush({ url: 'https://cdn.example.com/crop.jpg' });
    await uploading;
    await settle();
    expect(light).toEqual(['https://cdn.example.com/crop.jpg']);
    expect(picker.cropTheme()).toBeNull();
  });

  it('refuses a crop of the wrong size, and re-encodes a crop over the size limit', async () => {
    size = { width: 300, height: 400 };
    await picker.choose('light', file('image/png'));
    picker.onCropped({ blob: new Blob([new Uint8Array(10)]), width: 600, height: 300 });
    await settle();
    expect(root().querySelector('[role="alert"]')?.textContent).toContain('The crop came out 600 × 300; it must be 1024 × 512.');

    picker.onCropped({ blob: new Blob([new Uint8Array(2 * 1048576)]), width: 1024, height: 512 });
    const uploading = picker.uploadCropped();
    await settle();
    expect(rendered.length).toBe(1);
    const request = http.expectOne('/api/push/images');
    expect(((request.request.body as FormData).get('file') as File).size).toBe(500);
    request.flush({ url: 'https://cdn.example.com/smaller.jpg' });
    await uploading;
    expect(light).toEqual(['https://cdn.example.com/smaller.jpg']);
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
});
