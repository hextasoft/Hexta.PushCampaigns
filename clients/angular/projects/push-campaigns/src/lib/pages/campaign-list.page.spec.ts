import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CampaignListItem } from '../models';
import { PushConfirmRequest, providePushCampaigns } from '../options';
import { pushCampaignsRoutes } from '../routes';
import { sampleConfig } from '../testing/fixtures';

const rows: CampaignListItem[] = [
  { id: '1', name: 'Diwali offer', status: 'sent', scheduledAtUtc: null, sentAtUtc: '2026-11-08T04:30:00Z', audienceCount: 1000, sent: 940, opened: 169 },
  { id: '2', name: 'New themes', status: 'scheduled', scheduledAtUtc: '2026-12-05T04:30:00Z', sentAtUtc: null, audienceCount: 500, sent: 0, opened: 0 },
  { id: '3', name: 'Come back', status: 'draft', scheduledAtUtc: null, sentAtUtc: null, audienceCount: null, sent: 0, opened: 0 },
];

describe('CampaignListPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let asked: PushConfirmRequest[];

  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await new Promise((resolve) => setTimeout(resolve, 2));
      TestBed.tick();
    }
  }

  function text(): string {
    return harness.routeNativeElement!.textContent ?? '';
  }

  function button(label: string, rowName: string): HTMLButtonElement {
    const row = [...harness.routeNativeElement!.querySelectorAll('tbody tr')].find((item) => item.textContent?.includes(rowName))!;
    return [...row.querySelectorAll('button')].find((item) => item.textContent?.trim() === label)!;
  }

  beforeEach(async () => {
    asked = [];
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'campaigns', children: pushCampaignsRoutes }]),
        providePushCampaigns({
          apiBaseUrl: '/api/push',
          sender: 'platform',
          locale: 'en-IN',
          confirm: async (request) => {
            asked.push(request);
            return true;
          },
        }),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    void TestBed.inject(Router).navigateByUrl('/campaigns');
    await settle();
    http.match('/api/push/config').forEach((request) => request.flush(sampleConfig()));
  });

  it('lists campaigns with status, sent and opened, and actions by status', async () => {
    const list = http.expectOne((request) => request.url === '/api/push/campaigns');
    expect(list.request.params.toString()).toBe('page=1&pageSize=20');
    list.flush({ items: rows, total: 3, page: 1, pageSize: 20 });
    await settle();

    expect(text()).toContain('Diwali offer');
    expect(text()).toContain('169 (18%)');
    expect(button('Delete', 'Come back')).toBeTruthy();
    expect(button('Delete', 'Diwali offer')).toBeUndefined();
    expect(button('Cancel sending', 'New themes')).toBeTruthy();
    expect(harness.routeNativeElement!.querySelector('a[href="/campaigns/1/results"]')).toBeTruthy();
    expect(harness.routeNativeElement!.querySelector('a[href="/campaigns/3"]')).toBeTruthy();
  });

  it('filters by status tab and goes back to page 1', async () => {
    http.expectOne((request) => request.url === '/api/push/campaigns').flush({ items: rows, total: 45, page: 1, pageSize: 20 });
    await settle();
    const next = [...harness.routeNativeElement!.querySelectorAll('nav button')].find((item) => item.textContent?.includes('Next page')) as HTMLButtonElement;
    next.click();
    await settle();
    expect(http.expectOne((request) => request.url === '/api/push/campaigns').request.params.get('page')).toBe('2');

    const sentTab = [...harness.routeNativeElement!.querySelectorAll('[role="tab"]')].find((item) => item.textContent?.trim() === 'Sent') as HTMLButtonElement;
    sentTab.click();
    await settle();
    const filtered = http.expectOne((request) => request.url === '/api/push/campaigns');
    expect(filtered.request.params.toString()).toBe('page=1&pageSize=20&status=sent');
  });

  it('deletes after confirming, then reloads', async () => {
    http.expectOne((request) => request.url === '/api/push/campaigns').flush({ items: rows, total: 3, page: 1, pageSize: 20 });
    await settle();
    button('Delete', 'Come back').click();
    await settle();
    expect(asked[0]).toMatchObject({ title: 'Delete this campaign?', tone: 'danger' });
    expect(asked[0]!.message).toContain('Come back');
    http.expectOne({ method: 'DELETE', url: '/api/push/campaigns/3' }).flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    http.expectOne((request) => request.url === '/api/push/campaigns').flush({ items: rows.slice(0, 2), total: 2, page: 1, pageSize: 20 });
    await settle();
    expect(text()).toContain('Campaign deleted.');
    expect(text()).not.toContain('Come back');
  });

  it('cancels a scheduled campaign after confirming', async () => {
    http.expectOne((request) => request.url === '/api/push/campaigns').flush({ items: rows, total: 3, page: 1, pageSize: 20 });
    await settle();
    button('Cancel sending', 'New themes').click();
    await settle();
    expect(asked[0]?.title).toBe('Cancel this campaign?');
    http.expectOne({ method: 'POST', url: '/api/push/campaigns/2/cancel' }).flush(null);
    await settle();
    http.expectOne((request) => request.url === '/api/push/campaigns').flush({ items: rows, total: 3, page: 1, pageSize: 20 });
  });

  it('offers "Use again" for past campaigns (a new draft with the text and pictures) and opens it', async () => {
    http.expectOne((request) => request.url === '/api/push/campaigns').flush({ items: rows, total: 3, page: 1, pageSize: 20 });
    await settle();
    expect(button('Duplicate', 'Diwali offer')).toBeUndefined();
    expect(button('Duplicate', 'Come back')).toBeTruthy();
    button('Use again', 'Diwali offer').click();
    await settle();
    expect(asked[0]).toMatchObject({ title: 'Use this campaign again?', confirmLabel: 'Make a new draft' });
    http.expectOne({ method: 'POST', url: '/api/push/campaigns/1/duplicate' }).flush({ id: '9', name: 'Diwali offer', status: 'draft' });
    await settle();
    expect(TestBed.inject(Router).url).toBe('/campaigns/9');
  });

  it('shows the server’s problem message when an action fails', async () => {
    http.expectOne((request) => request.url === '/api/push/campaigns').flush({ items: rows, total: 3, page: 1, pageSize: 20 });
    await settle();
    button('Delete', 'Come back').click();
    await settle();
    http
      .expectOne({ method: 'DELETE', url: '/api/push/campaigns/3' })
      .flush({ title: 'Only drafts and cancelled campaigns can be deleted.', status: 409 }, { status: 409, statusText: 'Conflict' });
    await settle();
    expect(text()).toContain('Only drafts and cancelled campaigns can be deleted.');
  });
});
