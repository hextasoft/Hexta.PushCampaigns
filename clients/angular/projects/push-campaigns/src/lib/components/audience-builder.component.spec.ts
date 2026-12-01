import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ConditionDraft } from '../logic/audience';
import { PushDeviceKind } from '../models';
import { providePushCampaigns } from '../options';
import { sampleConfig } from '../testing/fixtures';
import { AudienceBuilderComponent } from './audience-builder.component';

@Component({
  imports: [AudienceBuilderComponent],
  template: `<hpc-audience-builder [config]="config" [(devices)]="devices" [(conditions)]="conditions" />`,
})
class HostComponent {
  readonly config = sampleConfig();
  readonly devices = signal<PushDeviceKind[]>(['android', 'ios', 'browser']);
  readonly conditions = signal<ConditionDraft[]>([]);
}

describe('AudienceBuilderComponent', () => {
  let http: HttpTestingController;

  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await new Promise((resolve) => setTimeout(resolve, 2));
      TestBed.tick();
    }
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'platform', audienceCountDebounceMs: 0, locale: 'en-IN' }),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  it('builds conditions from the configured dimensions and counts the audience', async () => {
    const fixture = TestBed.createComponent(HostComponent);
    const root = fixture.nativeElement as HTMLElement;
    await settle();

    const first = http.expectOne('/api/push/audience/count');
    expect(first.request.body).toEqual({ devices: ['android', 'ios', 'browser'], conditions: [] });
    first.flush({ people: 12480, devices: 16224, skippedOptedOut: 499, skippedCap: 250 });
    await settle();
    expect(root.textContent).toContain('About 12,480 people, 16,224 devices');
    expect(root.textContent).toContain('499 opted out, 250 at the weekly limit');

    // The "add" list has every dimension except device.
    const add = root.querySelector('select.hpc-select') as HTMLSelectElement;
    expect([...add.options].map((option) => option.value)).toEqual(['', 'state', 'plan', 'role', 'lastActive', 'language']);

    // States: options from GET /dimensions/state/options, pick Tamil Nadu.
    add.value = 'state';
    add.dispatchEvent(new Event('change'));
    await settle();
    http.expectOne('/api/push/dimensions/state/options').flush([
      { value: '29', label: 'Karnataka' },
      { value: '33', label: 'Tamil Nadu' },
    ]);
    await settle();
    // An unfinished condition is not counted (no new request with it).
    http.match('/api/push/audience/count').forEach((request) => {
      expect(request.request.body.conditions).toEqual([]);
      request.flush({ people: 1, devices: 1, skippedOptedOut: 0, skippedCap: 0 });
    });
    const tamilNadu = [...root.querySelectorAll('label')].find((label) => label.textContent?.includes('Tamil Nadu'))!;
    (tamilNadu.querySelector('input') as HTMLInputElement).click();
    await settle();

    // Last active: within the last 30 days by default.
    const addAgain = root.querySelector('.add select') as HTMLSelectElement;
    addAgain.value = 'lastActive';
    addAgain.dispatchEvent(new Event('change'));
    await settle();

    // Phones only.
    const browser = [...root.querySelectorAll('label')].find((label) => label.textContent?.trim() === 'Browser')!;
    (browser.querySelector('input') as HTMLInputElement).click();
    await settle();

    const last = http.match('/api/push/audience/count').at(-1)!;
    expect(last.request.body).toEqual({
      devices: ['android', 'ios'],
      conditions: [
        { key: 'state', op: 'in', values: ['33'] },
        { key: 'lastActive', op: 'withinDays', days: 30 },
      ],
    });
    expect(fixture.componentInstance.conditions().map((condition) => condition.key)).toEqual(['state', 'lastActive']);
  });

  it('uses the configured languages for a language condition and choices for eq', async () => {
    const fixture = TestBed.createComponent(HostComponent);
    fixture.componentInstance.conditions.set([
      { id: 101, key: 'language', op: 'in', values: [], days: null },
      { id: 102, key: 'role', op: 'eq', values: [], days: null },
    ]);
    const root = fixture.nativeElement as HTMLElement;
    await settle();
    http.expectOne('/api/push/dimensions/role/options').flush([
      { value: 'owners', label: 'Owners only' },
      { value: 'everyone', label: 'Everyone' },
    ]);
    await settle();
    expect(root.textContent).toContain('हिन्दी');
    const owners = [...root.querySelectorAll('label')].find((label) => label.textContent?.includes('Owners only'))!;
    expect((owners.querySelector('input') as HTMLInputElement).type).toBe('radio');
    (owners.querySelector('input') as HTMLInputElement).click();
    await settle();
    expect(fixture.componentInstance.conditions()[1]).toMatchObject({ key: 'role', op: 'eq', values: ['owners'] });
    http.match('/api/push/audience/count').filter((request) => !request.cancelled).forEach((request) => request.flush({ people: 1, devices: 1, skippedOptedOut: 0, skippedCap: 0 }));
  });
});
