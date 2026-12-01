import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CampaignRequest } from '../models';
import { PushConfirmRequest, providePushCampaigns } from '../options';
import { pushCampaignsRoutes } from '../routes';
import { sampleCampaign, sampleConfig } from '../testing/fixtures';
import { CampaignEditorPage } from './campaign-editor.page';

describe('CampaignEditorPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let asked: PushConfirmRequest[];
  let answer: boolean;

  /** Lets timers, HTTP callbacks and effects run. (Not whenStable: it waits for HTTP calls the test hasn't answered.) */
  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await new Promise((resolve) => setTimeout(resolve, 2));
      TestBed.tick();
    }
  }

  /** Starts a navigation without waiting for it (the page's requests are answered by the test). */
  async function open(url: string): Promise<() => CampaignEditorPage> {
    void TestBed.inject(Router).navigateByUrl(url);
    await settle();
    return () => harness.routeDebugElement!.componentInstance as CampaignEditorPage;
  }

  function element<T extends HTMLElement>(selector: string): T {
    const found = harness.routeNativeElement!.querySelector<T>(selector);
    if (!found) throw new Error(`No element ${selector}`);
    return found;
  }

  function button(text: string): HTMLButtonElement {
    const found = [...harness.routeNativeElement!.querySelectorAll('button')].find(
      (item) => item.textContent?.trim() === text,
    );
    if (!found) throw new Error(`No button "${text}"`);
    return found;
  }

  function type(selector: string, value: string): void {
    const input = element<HTMLInputElement | HTMLTextAreaElement>(selector);
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  function flushSetup(config = sampleConfig()): void {
    http.expectOne('/api/push/config').flush(config);
  }

  async function flushSideRequests(): Promise<TestRequest[]> {
    await settle();
    for (const request of http.match((item) => item.url.startsWith('/api/push/festivals'))) request.flush([]);
    await settle();
    return http.match('/api/push/audience/count');
  }

  beforeEach(async () => {
    asked = [];
    answer = true;
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'campaigns', children: pushCampaignsRoutes }]),
        providePushCampaigns({
          apiBaseUrl: '/api/push',
          sender: 'platform',
          audienceCountDebounceMs: 0,
          confirm: async (request) => {
            asked.push(request);
            return answer;
          },
        }),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  it('creates a draft, then sends it now', async () => {
    const page = await open('/campaigns/new');
    flushSetup();
    const editor = page();
    const counts = await flushSideRequests();
    expect(counts.length).toBeGreaterThan(0);
    expect(counts.at(-1)!.request.body).toEqual({ devices: ['android', 'ios', 'browser'], conditions: [] });
    counts.forEach((request) => request.flush({ people: 1200, devices: 1500, skippedOptedOut: 40, skippedCap: 12 }));
    await settle();
    expect(element('[data-testid="audience-count"]').textContent).toContain('About 1,200 people, 1,500 devices');
    expect(editor.hasUnsavedChanges()).toBe(false);

    type('#hpc-name', 'Pongal offer');
    type('#hpc-title', 'Happy Pongal!');
    type('#hpc-body', 'Gold at 30% off');
    await settle();
    expect(editor.hasUnsavedChanges()).toBe(true);
    expect(element('#hpc-title-count').textContent?.trim()).toBe('13 / 65');

    button('Save draft').click();
    await settle();
    const create = http.expectOne({ method: 'POST', url: '/api/push/campaigns' });
    expect(create.request.body as CampaignRequest).toEqual({
      name: 'Pongal offer',
      content: [
        { language: 'en', title: 'Happy Pongal!', body: 'Gold at 30% off', imageUrl: null, imageKey: null, imageUrlDark: null, imageKeyDark: null, link: null },
      ],
      audience: { devices: ['android', 'ios', 'browser'], conditions: [] },
      festival: null,
    });
    create.flush({ ...sampleCampaign(), id: 'new-1', status: 'draft' }, { status: 201, statusText: 'Created' });
    await settle();
    expect(editor.hasUnsavedChanges()).toBe(false);
    expect(TestBed.inject(Router).url).toBe('/campaigns/new'); // address shown via replaceState, no navigation
    expect(element('[role="status"] .hpc-note').textContent).toContain('Draft saved.');

    const askedBefore = asked.length;
    button('Send').click();
    await settle();
    // 1,200 people is over the default "large audience" (1,000): no dialog yet, the server's own count asks once.
    expect(asked.length).toBe(askedBefore);
    const schedule = http.expectOne({ method: 'POST', url: '/api/push/campaigns/new-1/schedule' });
    expect(schedule.request.body).toEqual({ sendAtUtc: null });
    // The server counts again and asks for confirmation with its own numbers (409).
    schedule.flush(
      { title: 'Conflict', status: 409, detail: 'This campaign reaches about 1,250 people.', confirmationNeeded: true, people: 1250, devices: 1610 },
      { status: 409, statusText: 'Conflict' },
    );
    await settle();
    expect(asked.at(-1)?.title).toBe('Send to about 1,250 people?');
    expect(asked.at(-1)?.message).toContain('1,610 devices');
    expect(asked.at(-1)?.tone).toBe('danger');
    expect(asked.length).toBe(askedBefore + 1);
    const confirmed = http.expectOne({ method: 'POST', url: '/api/push/campaigns/new-1/schedule' });
    expect(confirmed.request.body).toEqual({ sendAtUtc: null, confirm: true });
    confirmed.flush({ ...sampleCampaign(), id: 'new-1', status: 'sending' });
    await settle();
    http.match(() => true).filter((request) => !request.cancelled).forEach((request) => request.flush({ items: [], total: 0, page: 1, pageSize: 20 }));
    expect(TestBed.inject(Router).url).toBe('/campaigns');
  });

  it('adds a right-to-left language, counts what people see, and previews the default picture', async () => {
    const config = sampleConfig();
    config.languages = [
      { code: 'en', name: 'English' },
      { code: 'ar', name: 'العربية', direction: 'Rtl' },
      { code: 'zh', name: '中文' },
      { code: 'ur', name: 'اردو' },
    ];
    const page = await open('/campaigns/new');
    flushSetup(config);
    await flushSideRequests();
    const editor = page();

    const pick = element<HTMLSelectElement>('#hpc-add-language');
    expect([...pick.options].map((option) => option.textContent?.trim())).toEqual(['Choose a language…', 'العربية', '中文', 'اردو']);
    // Only the default language at first: no remove button for it.
    expect(harness.routeNativeElement!.textContent).not.toContain('Remove English');

    // English with a picture.
    type('#hpc-title', 'Eid offer');
    type('#hpc-body', 'Gold at 30% off');
    (editor as unknown as { setContent(field: string, value: string): void }).setContent('imageUrl', 'https://cdn.example.com/en.png');
    await settle();

    pick.value = 'ar';
    button('Add').click();
    await settle();
    expect(element('[role="tab"][aria-selected="true"]').textContent?.trim()).toBe('العربية');
    const title = element<HTMLInputElement>('#hpc-title');
    expect(title.getAttribute('dir')).toBe('rtl');
    expect(title.getAttribute('lang')).toBe('ar');
    type('#hpc-title', 'عيد مبارك 👨‍👩‍👧‍👦');
    await settle();
    expect(element('#hpc-title-count').textContent?.trim()).toBe('11 / 65');

    const preview = element('[data-testid="preview-android"] .text');
    expect(preview.getAttribute('dir')).toBe('rtl');
    expect(preview.textContent).toContain('عيد مبارك');
    expect(element('[data-testid="preview-android"] img').getAttribute('src')).toBe('https://cdn.example.com/en.png');
    expect(element('[data-testid="preview-image-note"]').textContent).toContain('العربية has no picture of its own, so people get the English picture.');

    // Urdu has no configured direction: right to left from its tag.
    pick.value = 'ur';
    button('Add').click();
    await settle();
    expect(element<HTMLInputElement>('#hpc-title').getAttribute('dir')).toBe('rtl');
    button('Remove اردو').click();
    await settle();
    expect([...harness.routeNativeElement!.querySelectorAll('[role="tab"][id^="hpc-lang-"]')].map((tab) => tab.textContent?.trim())).toEqual([
      'English (required)',
      'العربية',
    ]);
  });

  it('shows problems instead of saving', async () => {
    await open('/campaigns/new');
    flushSetup();
    (await flushSideRequests()).forEach((request) => request.flush({ people: 0, devices: 0, skippedOptedOut: 0, skippedCap: 0 }));
    await settle();

    button('Save draft').click();
    await settle();
    http.expectNone('/api/push/campaigns');
    const alert = element('[role="alert"]').textContent ?? '';
    expect(alert).toContain('Give the campaign a name.');
    expect(alert).toContain('Write the message in English');
  });

  it('loads a campaign, schedules it for a picked time in the configured time zone', async () => {
    const campaign = { ...sampleCampaign(), scheduledAtUtc: '2099-01-14T03:30:00Z' };
    await open('/campaigns/c-1');
    flushSetup();
    await settle();
    http.expectOne('/api/push/campaigns/c-1').flush(campaign);
    (await flushSideRequests()).forEach((request) => request.flush({ people: 50, devices: 60, skippedOptedOut: 0, skippedCap: 0 }));
    await settle();

    expect(element<HTMLInputElement>('#hpc-name').value).toBe('Pongal 2027 – Gold offer');
    expect(element<HTMLInputElement>('#hpc-date').value).toBe('2099-01-14');
    expect(element<HTMLInputElement>('#hpc-time').value).toBe('09:00');

    type('#hpc-time', '22:00');
    await settle();
    expect(harness.routeNativeElement!.textContent).toContain('That time is in quiet hours');

    button('Schedule').click();
    await settle();
    expect(asked.at(-1)?.title).toBe('Schedule this campaign?');
    // Nothing but the time changed, so no PUT; the time goes to /schedule in UTC.
    http.expectNone({ method: 'PUT', url: '/api/push/campaigns/c-1' });
    const schedule = http.expectOne({ method: 'POST', url: '/api/push/campaigns/c-1/schedule' });
    expect(schedule.request.body).toEqual({ sendAtUtc: '2099-01-14T16:30:00Z' });
    schedule.flush({ ...campaign, status: 'scheduled' });
    await settle();
    http.match(() => true).filter((request) => !request.cancelled).forEach((request) => request.flush({ items: [], total: 0, page: 1, pageSize: 20 }));
  });

  it('is read-only once sent', async () => {
    const page = await open('/campaigns/c-1');
    flushSetup();
    await settle();
    http.expectOne('/api/push/campaigns/c-1').flush({ ...sampleCampaign(), status: 'sent' });
    const editor = page();
    await flushSideRequests();
    await settle();
    expect(harness.routeNativeElement!.textContent).toContain('can no longer be changed');
    expect(element<HTMLFieldSetElement>('fieldset.form').disabled).toBe(true);
    expect(editor.hasUnsavedChanges()).toBe(false);
  });

  it('asks before leaving with unsaved changes', async () => {
    await open('/campaigns/new');
    flushSetup();
    await flushSideRequests();
    type('#hpc-name', 'Half done');
    await settle();

    answer = false;
    expect(await TestBed.inject(Router).navigateByUrl('/campaigns')).toBe(false);
    expect(asked.at(-1)?.title).toBe('Leave this page?');
    answer = true;
    expect(await TestBed.inject(Router).navigateByUrl('/campaigns')).toBe(true);
  });
});
