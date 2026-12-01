import { TestBed } from '@angular/core/testing';
import { providePushCampaigns } from '../options';
import { PushPreviewComponent } from './push-preview.component';

describe('PushPreviewComponent', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'platform', labels: { appName: 'Shop App' } })],
    });
  });

  async function render(inputs: Record<string, unknown>) {
    const fixture = TestBed.createComponent(PushPreviewComponent);
    for (const [name, value] of Object.entries(inputs)) fixture.componentRef.setInput(name, value);
    await fixture.whenStable();
    return fixture;
  }

  function button(root: HTMLElement, text: string): HTMLButtonElement {
    return [...root.querySelectorAll('button')].find((item) => item.textContent?.trim() === text) as HTMLButtonElement;
  }

  it('shows the title, body and app name, Android first, and renders {FirstName} with a sample', async () => {
    const fixture = await render({ title: 'Hi {FirstName}!', body: 'Gold at 30% off' });
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('[data-testid="preview-android"]')?.textContent).toContain('Hi Priya!');
    expect(root.textContent).toContain('Shop App');
    expect(root.querySelector('[data-testid="preview-token"]')?.textContent).toContain('In the preview, {FirstName} shows as Priya.');
    expect([...root.querySelectorAll('[role="tab"]')].map((tab) => tab.textContent?.trim())).toEqual(['Android', 'iPhone', 'Browser']);
  });

  it('switches device and light/dark, showing the matching picture', async () => {
    const fixture = await render({ title: 'T', body: 'B', imageUrl: 'https://cdn.example.com/l.png', imageUrlDark: 'https://cdn.example.com/d.png' });
    const root = fixture.nativeElement as HTMLElement;
    (root.querySelectorAll('[role="tab"]')[1] as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(root.querySelector('[data-testid="preview-ios"] img')?.getAttribute('src')).toBe('https://cdn.example.com/l.png');
    button(root, 'Dark').click();
    await fixture.whenStable();
    expect(button(root, 'Dark').getAttribute('aria-pressed')).toBe('true');
    expect(root.querySelector('.stage')?.getAttribute('data-theme')).toBe('dark');
    expect(root.querySelector('[data-testid="preview-ios"] img')?.getAttribute('src')).toBe('https://cdn.example.com/d.png');
  });

  it('falls back to the light picture in dark mode', async () => {
    const fixture = await render({ imageUrl: 'https://cdn.example.com/l.png' });
    const root = fixture.nativeElement as HTMLElement;
    button(root, 'Dark').click();
    await fixture.whenStable();
    expect(root.querySelector('[data-testid="preview-android"] img')?.getAttribute('src')).toBe('https://cdn.example.com/l.png');
  });

  it('writes right-to-left text in its direction', async () => {
    const fixture = await render({ title: 'عيد مبارك', dir: 'rtl', lang: 'ar' });
    const text = (fixture.nativeElement as HTMLElement).querySelector('[data-testid="preview-android"] .text')!;
    expect(text.getAttribute('dir')).toBe('rtl');
    expect(text.getAttribute('lang')).toBe('ar');
  });

  it('shows placeholders while empty and only the devices given', async () => {
    const fixture = await render({ title: '', body: '', devices: ['browser'] });
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('[role="tab"]')).toBeNull();
    expect(root.querySelector('[data-testid="preview-browser"]')?.textContent).toContain('Your title');
  });
});
