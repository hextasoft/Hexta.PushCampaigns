import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EnvironmentInjector, createEnvironmentInjector, inject } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, Routes, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PushCampaignsApi } from './api';
import { PushConfigStore } from './config-store';
import { CampaignListItem } from './models';
import { PushCampaignsSettings, PushConfirmRequest, providePushCampaigns } from './options';
import { CampaignEditorPage } from './pages/campaign-editor.page';
import { pushCampaignsRoutes } from './routes';
import { sampleConfig } from './testing/fixtures';
import { PushConfirmService } from './ui/confirm';

const rows: CampaignListItem[] = [
  { id: '3', name: 'Come back', status: 'draft', scheduledAtUtc: null, sentAtUtc: null, audienceCount: null, sent: 0, opened: 0 },
];

/** The pages loaded the way a product loads them: `loadChildren`, a promise of the routes. */
const lazyPages = () => Promise.resolve(pushCampaignsRoutes);

describe('providePushCampaigns on a lazy route', () => {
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
    return harness.routeNativeElement?.textContent ?? '';
  }

  function confirmInto(list: PushConfirmRequest[]) {
    return async (request: PushConfirmRequest) => {
      list.push(request);
      return true;
    };
  }

  async function start(routes: Routes, appProviders: unknown[] = []): Promise<void> {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes), ...(appProviders as never[])],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  }

  async function open(url: string): Promise<void> {
    void TestBed.inject(Router).navigateByUrl(url);
    await settle();
  }

  beforeEach(() => {
    asked = [];
  });

  it('shows the list and asks through the route’s services when only the route provides it', async () => {
    await start([
      {
        path: 'shop/push',
        providers: [providePushCampaigns({ apiBaseUrl: '/api/shop/push', sender: 'tenant', confirm: confirmInto(asked) })],
        loadChildren: lazyPages,
      },
    ]);
    // Nothing at the application level: asked for there, the services say what is missing.
    expect(() => TestBed.inject(PushCampaignsSettings)).toThrow(/providePushCampaigns/);
    expect(() => TestBed.inject(PushCampaignsApi)).toThrow(/providePushCampaigns/);

    await open('/shop/push');
    http.expectOne('/api/shop/push/config').flush(sampleConfig());
    http.expectOne((request) => request.url === '/api/shop/push/campaigns').flush({ items: rows, total: 1, page: 1, pageSize: 20 });
    await settle();
    expect(text()).toContain('Come back');

    const remove = [...harness.routeNativeElement!.querySelectorAll('button')].find((item) => item.textContent?.trim() === 'Delete')!;
    remove.click();
    await settle();
    expect(asked[0]?.title).toBe('Delete this campaign?');
    http.expectOne({ method: 'DELETE', url: '/api/shop/push/campaigns/3' }).flush(null, { status: 204, statusText: 'No Content' });
  });

  it('runs the editor and its leave-this-page guard with the route’s services', async () => {
    await start([
      { path: '', pathMatch: 'full', children: [] },
      {
        path: 'admin/push',
        providers: [providePushCampaigns({ apiBaseUrl: '/api/admin/push', sender: 'platform', confirm: confirmInto(asked) })],
        loadChildren: lazyPages,
      },
    ]);
    await open('/admin/push/new');
    http.expectOne('/api/admin/push/config').flush(sampleConfig());
    await settle();
    http.match((request) => request.url.startsWith('/api/admin/push/')).forEach((request) => request.flush([]));
    await settle();
    const editor = harness.routeDebugElement!.componentInstance as CampaignEditorPage;
    expect(editor).toBeInstanceOf(CampaignEditorPage);

    const name = harness.routeNativeElement!.querySelector<HTMLInputElement>('#hpc-name')!;
    name.value = 'Pongal offer';
    name.dispatchEvent(new Event('input'));
    await settle();
    expect(editor.hasUnsavedChanges()).toBe(true);

    await open('/');
    expect(asked.map((request) => request.title)).toEqual(['Leave this page?']);
    expect(TestBed.inject(Router).url).toBe('/');
  });

  it('keeps two routes with different options apart', async () => {
    await start([
      { path: 'admin/push', providers: [providePushCampaigns({ apiBaseUrl: '/api/admin/push', sender: 'platform' })], loadChildren: lazyPages },
      { path: 'shop/push', providers: [providePushCampaigns({ apiBaseUrl: '/api/shop/push', sender: 'tenant' })], loadChildren: lazyPages },
    ]);
    await open('/admin/push');
    http.expectOne('/api/admin/push/config').flush(sampleConfig());
    http.expectOne((request) => request.url === '/api/admin/push/campaigns').flush({ items: [], total: 0, page: 1, pageSize: 20 });
    await settle();

    await open('/shop/push');
    http.expectOne('/api/shop/push/config').flush(sampleConfig());
    http.expectOne((request) => request.url === '/api/shop/push/campaigns').flush({ items: [], total: 0, page: 1, pageSize: 20 });
    await settle();
    http.verify();
  });

  it('resolves every service from a child environment injector that has the options', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const parent = TestBed.inject(EnvironmentInjector);
    const child = createEnvironmentInjector([providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'tenant' })], parent);

    expect(child.get(PushCampaignsSettings).sender).toBe('tenant');
    expect(child.get(PushCampaignsApi).configUrl()).toBe('/api/push/config');
    expect(child.get(PushConfigStore).timeZone()).toBe('UTC');
    expect(child.get(PushConfirmService)).toBeInstanceOf(PushConfirmService);
    expect(() => parent.get(PushConfigStore)).toThrow(/providePushCampaigns/);
    expect(() => parent.get(PushConfirmService)).toThrow(/providePushCampaigns/);
    child.destroy();
  });

  it('builds the options in the injection context when given a function', () => {
    class ProductDialog {
      readonly asked: string[] = [];
      async ask(request: PushConfirmRequest): Promise<boolean> {
        this.asked.push(request.message);
        return false;
      }
    }
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), ProductDialog] });
    const parent = TestBed.inject(EnvironmentInjector);
    const child = createEnvironmentInjector(
      [
        providePushCampaigns(() => {
          const dialog = inject(ProductDialog);
          return { apiBaseUrl: '/api/admin/push', sender: 'platform', confirm: (request) => dialog.ask(request) };
        }),
      ],
      parent,
    );

    const settings = child.get(PushCampaignsSettings);
    expect(settings.apiBaseUrl).toBe('/api/admin/push');
    void settings.options.confirm!({ title: 'Delete?', message: 'Delete Pongal?', confirmLabel: 'Delete', cancelLabel: 'Keep', tone: 'danger' });
    expect(TestBed.inject(ProductDialog).asked).toEqual(['Delete Pongal?']);

    const broken = createEnvironmentInjector([providePushCampaigns(() => ({ apiBaseUrl: '', sender: 'platform' }))], parent);
    expect(() => broken.get(PushCampaignsSettings)).toThrow(/providePushCampaigns/);
    child.destroy();
    broken.destroy();
  });

  it('still works when the application provides it and the route only loads the pages', async () => {
    await start(
      [{ path: 'campaigns', loadChildren: lazyPages }],
      [providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'platform' })],
    );
    expect(TestBed.inject(PushCampaignsSettings).apiBaseUrl).toBe('/api/push');
    await open('/campaigns');
    http.expectOne('/api/push/config').flush(sampleConfig());
    http.expectOne((request) => request.url === '/api/push/campaigns').flush({ items: rows, total: 1, page: 1, pageSize: 20 });
    await settle();
    expect(text()).toContain('Come back');
  });
});
