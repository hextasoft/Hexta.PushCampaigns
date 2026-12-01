import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CampaignResults } from '../models';
import { providePushCampaigns } from '../options';
import { pushCampaignsRoutes } from '../routes';
import { sampleCampaign, sampleConfig } from '../testing/fixtures';
import { REPORT_REFRESH_MS, funnel, percentOf } from './campaign-results.page';

function report(overrides: Partial<CampaignResults> = {}): CampaignResults {
  return {
    status: 'sent',
    progress: null,
    totals: { targeted: 1200, sent: 1000, delivered: 900, opened: 180, failed: 12, skipped: 200, actions: 25 },
    skippedByReason: [
      { reason: 'optedOut', count: 120 },
      { reason: 'noDevice', count: 40 },
      { reason: 'noLanguage', count: 10 },
      { reason: 'weeklyCap', count: 25 },
    ],
    failedByReason: [
      { reason: 'tokenNotRegistered', count: 10 },
      { reason: 'somethingNew', count: 2 },
    ],
    byLanguage: [
      { language: 'en', sent: 700, delivered: 640, failed: 8, opened: 120, deliveredRate: 91.4, openedRate: 17.1 },
      { language: 'ta', sent: 300, delivered: 260, failed: 4, opened: 60 },
    ],
    byDevice: [
      { device: 'android', sent: 800, delivered: 780, failed: 10, opened: 150 },
      { device: 'ios', sent: 200, delivered: 120, failed: 2, opened: 30 },
    ],
    byDay: [{ date: '2027-01-14', sent: 1000, delivered: 900, failed: 12, opened: 180 }],
    byHour: [
      { hourUtc: '2027-01-14T03:00:00Z', sent: 600, delivered: 550, failed: 6, opened: 100 },
      { hourUtc: '2027-01-14T04:00:00Z', sent: 400, delivered: 350, failed: 6, opened: 80 },
    ],
    ...overrides,
  };
}

describe('delivery report logic', () => {
  it('builds the funnel with % of sent', () => {
    const steps = funnel(report().totals);
    expect(steps.map((step) => [step.key, step.count, step.percentOfSent, step.width])).toEqual([
      ['targeted', 1200, null, 100],
      ['sent', 1000, 100, 83],
      ['delivered', 900, 90, 75],
      ['opened', 180, 18, 15],
    ]);
    expect(percentOf(1, 3)).toBe(33.3);
    expect(percentOf(1, 0)).toBeNull();
  });
});

describe('CampaignResultsPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await new Promise((resolve) => setTimeout(resolve, 2));
      TestBed.tick();
    }
  }

  function text(): string {
    return harness.routeNativeElement!.textContent ?? '';
  }

  function isReport(request: { url: string; params: { has(name: string): boolean } }): boolean {
    return request.url === '/api/push/campaigns/c-1/results' && !request.params.has('details');
  }

  function isDetails(request: { url: string; params: { get(name: string): string | null } }): boolean {
    return request.url === '/api/push/campaigns/c-1/results' && request.params.get('details') === 'true';
  }

  const people = {
    items: [
      { name: 'Priya S', reference: 'shop-1042', status: 'failed', reason: 'tokenNotRegistered', device: 'android', language: 'en', atUtc: '2027-01-14T03:31:00Z' },
      { name: null, reference: 'shop-2077', status: 'skipped', reason: 'weeklyCap', device: 'ios', language: 'ta', atUtc: null },
    ],
    total: 2,
    page: 1,
    pageSize: 50,
  };

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'campaigns', children: pushCampaignsRoutes }]),
        providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'platform', locale: 'en-IN' }),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    void TestBed.inject(Router).navigateByUrl('/campaigns/c-1/results');
    await settle();
    http.match('/api/push/config').forEach((request) => request.flush(sampleConfig()));
    http.expectOne('/api/push/campaigns/c-1').flush({ ...sampleCampaign(), status: 'sent', sentAtUtc: '2027-01-14T03:30:00Z' });
  });

  afterEach(() => vi.useRealTimers());

  it('shows the funnel, skipped and failed reasons, breakdowns and people', async () => {
    http.expectOne(isReport).flush(report());
    const details = http.expectOne(isDetails);
    expect(details.request.params.get('page')).toBe('1');
    expect(details.request.params.has('status')).toBe(false);
    details.flush(people);
    await settle();

    expect(text()).toContain('Delivery report: “Pongal 2027 – Gold offer”');
    const funnelItems = [...harness.routeNativeElement!.querySelectorAll('.funnel li')].map((item) =>
      [...item.querySelectorAll('.step-name, .step-count, .step-head .hpc-hint')].map((part) => part.textContent?.trim()).join(' '),
    );
    expect(funnelItems).toEqual(['Targeted 1,200', 'Sent 1,000 100% of sent', 'Delivered 900 90% of sent', 'Opened 180 18% of sent']);
    expect(harness.routeNativeElement!.querySelector('[data-testid="delivered-note"]')?.textContent).toContain('iPhone delivery is best-effort');

    const skipped = harness.routeNativeElement!.querySelector('[data-testid="skipped"]')!.textContent!;
    for (const reason of ['Turned offers off', 'No device to send to', 'No device in the chosen languages', 'Weekly limit reached']) {
      expect(skipped).toContain(reason);
    }
    expect(skipped).not.toContain('Quiet hours');
    const failed = harness.routeNativeElement!.querySelector('[data-testid="failed"]')!.textContent!;
    expect(failed).toContain('App removed or sign-in expired');
    expect(failed).toContain('somethingNew');
    expect(text()).toContain('91.4%');
    expect(text()).toContain('17.1%');
    expect(harness.routeNativeElement!.querySelector('[data-testid="targeted-of"]')?.textContent).toContain('Reached 1,000 of 1,200 people.');
    expect(text()).toContain('தமிழ்');
    expect(text()).toContain('iPhone');

    const peopleTable = harness.routeNativeElement!.querySelector('[data-testid="people"]')!.textContent!;
    expect(peopleTable).toContain('Priya S');
    expect(peopleTable).toContain('shop-2077');
    expect(peopleTable).toContain('Weekly limit reached');
    expect(peopleTable).toContain('App removed or sign-in expired');
    expect(harness.routeNativeElement!.querySelector('a.back')?.getAttribute('href')).toBe('/campaigns');
  });

  it('says until when a waiting campaign is held for quiet hours, and when only totals are kept', async () => {
    http.expectOne(isReport).flush(
      report({ status: 'scheduled', state: 'waiting', nextAtUtc: '2027-01-14T03:30:00Z', progress: { done: 10, total: 15 }, archived: true }),
    );
    http.expectOne(isDetails).flush(people);
    await settle();
    // 03:30 UTC is 9:00 am in Asia/Kolkata, the configured time zone.
    const held = harness.routeNativeElement!.querySelector('[data-testid="held-until"]')!.textContent!;
    expect(held).toContain('sending continues at');
    expect(held).toMatch(/9:00/);
    expect(harness.routeNativeElement!.querySelector('[data-testid="archived"]')).not.toBeNull();
  });

  it('switches over time between days and hours (hours in the configured time zone)', async () => {
    http.expectOne(isReport).flush(report());
    http.expectOne(isDetails).flush(people);
    await settle();
    expect(harness.routeNativeElement!.querySelector('[data-testid="over-time"]')!.textContent).toContain('14 Jan 2027');
    const hourTab = [...harness.routeNativeElement!.querySelectorAll('[role="tab"]')].find((tab) => tab.textContent?.trim() === 'Hour') as HTMLButtonElement;
    hourTab.click();
    await settle();
    const rows = harness.routeNativeElement!.querySelector('[data-testid="over-time"]')!.textContent!;
    expect(rows).toContain('08:30');
    expect(rows).toContain('09:30');
  });

  it('filters people by status and downloads the CSV', async () => {
    http.expectOne(isReport).flush(report());
    http.expectOne(isDetails).flush(people);
    await settle();
    const failedTab = [...harness.routeNativeElement!.querySelectorAll('[role="tab"]')].find((tab) => tab.textContent?.trim() === 'Failed') as HTMLButtonElement;
    failedTab.click();
    await settle();
    const filtered = http.expectOne(isDetails);
    expect(filtered.request.params.get('status')).toBe('failed');
    expect(filtered.request.params.get('page')).toBe('1');
    filtered.flush({ ...people, items: people.items.slice(0, 1), total: 1 });
    await settle();

    const createObjectURL = vi.fn(() => 'blob:csv');
    (URL as unknown as { createObjectURL: unknown }).createObjectURL = createObjectURL;
    (URL as unknown as { revokeObjectURL: unknown }).revokeObjectURL = vi.fn();
    const download = [...harness.routeNativeElement!.querySelectorAll('button')].find((button) => button.textContent?.trim() === 'Download CSV')!;
    download.click();
    await settle();
    const csv = http.expectOne('/api/push/campaigns/c-1/results.csv');
    expect(csv.request.responseType).toBe('blob');
    csv.flush(new Blob(['name,status\n'], { type: 'text/csv' }));
    await settle();
    expect(createObjectURL).toHaveBeenCalled();
  });

  it('shows "Sending n of N" and refreshes until done', async () => {
    http.expectOne(isReport).flush(report({ status: 'sending', progress: { done: 400, total: 1000 } }));
    http.expectOne(isDetails).flush(people);
    await settle();
    const progress = harness.routeNativeElement!.querySelector('[data-testid="sending-progress"]')!;
    expect(progress.textContent).toContain('Sending 400 of 1,000');
    expect(progress.querySelector('[role="progressbar"]')?.getAttribute('aria-valuenow')).toBe('400');

    await new Promise((resolve) => setTimeout(resolve, REPORT_REFRESH_MS + 100));
    TestBed.tick();
    http.expectOne(isReport).flush(report({ status: 'sent', progress: null }));
    http.match(isDetails).forEach((request) => request.flush(people));
    await settle();
    expect(harness.routeNativeElement!.querySelector('[data-testid="sending-progress"]')).toBeNull();

    await new Promise((resolve) => setTimeout(resolve, REPORT_REFRESH_MS + 100));
    TestBed.tick();
    http.expectNone(isReport);
  }, 20_000);
});
