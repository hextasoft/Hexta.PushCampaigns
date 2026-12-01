import { act, fireEvent, render, renderHook, screen, waitFor } from '@testing-library/react';
import type { ReactNode } from 'react';
import { useAudienceCount, useCampaignReport, usePushConfig } from './hooks/campaigns';
import { useResource } from './hooks/use-resource';
import { useWebPush } from './hooks/web-push';
import { PushCampaignsProvider, usePushConfirm, usePushSettings } from './provider';
import { FakeServer } from './test/server';
import { sampleConfig, sampleReport } from './test/fixtures';
import { NavLink, pushRoutePath } from './ui/nav';

function wrapperFor(server: FakeServer, props: Record<string, unknown> = {}) {
  return ({ children }: { children: ReactNode }) => (
    <PushCampaignsProvider apiBaseUrl="/api/push" sender="platform" fetch={server.fetch} {...props}>
      {children}
    </PushCampaignsProvider>
  );
}

describe('PushCampaignsProvider', () => {
  it('applies the product’s labels and locale, and loads the configuration once for everything under it', async () => {
    const server = new FakeServer().on('GET /config', sampleConfig());
    function Probe() {
      const settings = usePushSettings();
      const config = usePushConfig();
      return (
        <p>
          {settings.labels.listTitle} · {settings.number(1234567)} · {config.data?.timeZone ?? 'loading'}
        </p>
      );
    }
    render(
      <PushCampaignsProvider apiBaseUrl="/api/push/" sender="tenant" fetch={server.fetch} locale="en-IN" labels={{ listTitle: 'Offers to customers' }}>
        <Probe />
        <Probe />
      </PushCampaignsProvider>,
    );
    await waitFor(() => expect(screen.getAllByText('Offers to customers · 12,34,567 · Asia/Kolkata')).toHaveLength(2));
    expect(server.callsTo('GET /config')).toHaveLength(1);
  });

  it('sends the sender header and headers worked out per request', async () => {
    const server = new FakeServer().on('GET /config', sampleConfig());
    let token = 'first';
    render(
      <PushCampaignsProvider apiBaseUrl="/api/push" sender="tenant" senderHeader fetch={server.fetch} headers={() => ({ Authorization: `Bearer ${token}` })}>
        <p>child</p>
      </PushCampaignsProvider>,
    );
    await waitFor(() => expect(server.calls).toHaveLength(1));
    expect(server.calls[0]!.headers).toMatchObject({ Authorization: 'Bearer first', 'X-Push-Sender': 'tenant' });
    token = 'second';
  });

  it('explains what is missing', () => {
    const spy = vi.spyOn(console, 'error').mockImplementation(() => {});
    expect(() => render(<PushCampaignsProvider apiBaseUrl="" sender="platform" />)).toThrow(/apiBaseUrl is required/);
    expect(() => render(<NavLinkOutside />)).toThrow(/PushCampaignsProvider/);
    spy.mockRestore();
  });

  it('asks with the built-in dialog: labelled, safe choice first for dangerous actions, Esc cancels, focus comes back', async () => {
    const server = new FakeServer().on('GET /config', sampleConfig());
    const answers: boolean[] = [];
    function Asker() {
      const confirm = usePushConfirm();
      return (
        <button type="button" onClick={async () => answers.push(await confirm({ title: 'Delete this campaign?', message: '“Diwali” is deleted.', tone: 'danger', confirmLabel: 'Delete', cancelLabel: 'Cancel' }))}>
          Ask
        </button>
      );
    }
    render(
      <PushCampaignsProvider apiBaseUrl="/api/push" sender="platform" fetch={server.fetch}>
        <Asker />
      </PushCampaignsProvider>,
    );
    const ask = screen.getByRole('button', { name: 'Ask' });
    ask.focus();
    fireEvent.click(ask);
    const dialog = await screen.findByRole('dialog', { name: 'Delete this campaign?' });
    expect(dialog.getAttribute('aria-describedby')).toBeTruthy();
    expect(document.getElementById(dialog.getAttribute('aria-describedby')!)!.textContent).toBe('“Diwali” is deleted.');
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Cancel' }));
    fireEvent.keyDown(dialog, { key: 'Escape' });
    await waitFor(() => expect(answers).toEqual([false]));
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(ask);

    fireEvent.click(ask);
    await screen.findByRole('dialog');
    fireEvent.click(screen.getByRole('button', { name: 'Delete' }));
    await waitFor(() => expect(answers).toEqual([false, true]));
  });
});

function NavLinkOutside() {
  usePushSettings();
  return null;
}

describe('navigation', () => {
  it('gives the same relative paths as the Angular routes', () => {
    expect(pushRoutePath({ page: 'list' })).toBe('');
    expect(pushRoutePath({ page: 'new' })).toBe('new');
    expect(pushRoutePath({ page: 'edit', id: 'c 1' })).toBe('c%201');
    expect(pushRoutePath({ page: 'report', id: 'c-1' })).toBe('c-1/results');
  });

  it('draws real links when given addresses, and leaves new-tab clicks to the browser', () => {
    const navigations: unknown[] = [];
    const navigation = { onNavigate: (to: unknown) => navigations.push(to), hrefFor: () => '/campaigns/c-1/results' };
    render(
      <NavLink to={{ page: 'report', id: 'c-1' }} navigation={navigation}>
        Report
      </NavLink>,
    );
    const link = screen.getByRole('link', { name: 'Report' });
    expect(link.getAttribute('href')).toBe('/campaigns/c-1/results');
    fireEvent.click(link, { ctrlKey: true });
    expect(navigations).toEqual([]);
    fireEvent.click(link);
    expect(navigations).toEqual([{ page: 'report', id: 'c-1' }]);
  });
});

describe('hooks', () => {
  it('useResource keeps the value while reloading, starts empty for a new key, and aborts the old request', async () => {
    const signals: AbortSignal[] = [];
    let release: (value: string) => void = () => {};
    const { result, rerender } = renderHook(({ key }) =>
      useResource(key, (signal) => {
        signals.push(signal);
        return new Promise<string>((resolve) => {
          release = resolve;
        });
      }), { initialProps: { key: 'a' as string | null } });
    expect(result.current.status).toBe('loading');
    await act(async () => release('A'));
    expect(result.current.data).toBe('A');

    act(() => result.current.reload());
    expect(result.current.data).toBe('A');
    expect(result.current.isLoading).toBe(true);

    rerender({ key: 'b' });
    expect(result.current.data).toBeUndefined();
    expect(signals[1]!.aborted).toBe(true);
    await act(async () => release('B'));
    expect(result.current.data).toBe('B');

    rerender({ key: null });
    expect(result.current.status).toBe('idle');
  });

  it('useAudienceCount waits for the last change before counting', async () => {
    vi.useFakeTimers();
    try {
      const server = new FakeServer().on('GET /config', sampleConfig()).on('POST /audience/count', { people: 7, devices: 9, skippedOptedOut: 0, skippedCap: 0 });
      const { result, rerender } = renderHook(({ devices }) => useAudienceCount({ devices, conditions: [] }, { debounceMs: 400 }), {
        wrapper: wrapperFor(server),
        initialProps: { devices: ['android'] as ('android' | 'ios')[] },
      });
      expect(result.current.counting).toBe(true);
      await act(async () => vi.advanceTimersByTime(200));
      rerender({ devices: ['android', 'ios'] });
      await act(async () => vi.advanceTimersByTime(200));
      expect(server.callsTo('POST /audience/count')).toHaveLength(0);
      await act(async () => vi.advanceTimersByTime(250));
      await act(async () => {});
      expect(server.callsTo('POST /audience/count').map((call) => call.body)).toEqual([{ devices: ['android', 'ios'], conditions: [] }]);
      expect(result.current).toEqual({ count: { people: 7, devices: 9, skippedOptedOut: 0, skippedCap: 0 }, counting: false, failed: false });
    } finally {
      vi.useRealTimers();
    }
  });

  it('useCampaignReport refreshes while sending and stops when done', async () => {
    const server = new FakeServer()
      .on('GET /config', sampleConfig())
      .on('GET /campaigns/c-1/results', sampleReport({ status: 'sending', progress: { done: 1, total: 2 } }), sampleReport({ status: 'sent', progress: null }));
    const { result } = renderHook(() => useCampaignReport('c-1', { refreshMs: 200 }), { wrapper: wrapperFor(server) });
    await waitFor(() => expect(result.current.live).toBe(true));
    await waitFor(() => expect(result.current.data?.status).toBe('sent'));
    expect(result.current.live).toBe(false);
    const calls = server.callsTo('GET /campaigns/c-1/results').length;
    await act(() => new Promise((resolve) => setTimeout(resolve, 400)));
    expect(server.callsTo('GET /campaigns/c-1/results').length).toBe(calls);
  });

  it('useWebPush says when the browser cannot do Web Push', () => {
    const server = new FakeServer().on('GET /config', sampleConfig());
    const { result } = renderHook(() => useWebPush({ vapidPublicKey: 'AQID' }), { wrapper: wrapperFor(server) });
    expect(result.current.supported).toBe(false);
    expect(result.current.permission).toBe('unsupported');
    expect(result.current.subscribed).toBe(false);
  });

  it('useWebPush subscribes this browser and registers it', async () => {
    const subscription = {
      endpoint: 'https://push.example/1',
      toJSON: () => ({ endpoint: 'https://push.example/1', keys: { p256dh: 'p', auth: 'a' } }),
      unsubscribe: async () => true,
    };
    let current: unknown = null;
    const registration = {
      pushManager: { getSubscription: async () => current, subscribe: async () => (current = subscription) },
    };
    Object.defineProperty(navigator, 'serviceWorker', {
      value: { register: async () => registration, ready: Promise.resolve(registration), getRegistration: async () => registration },
      configurable: true,
    });
    Object.defineProperty(window, 'PushManager', { value: function PushManager() {}, configurable: true });
    Object.defineProperty(window, 'Notification', { value: { permission: 'granted', requestPermission: async () => 'granted' }, configurable: true });
    try {
      const server = new FakeServer().on('GET /config', sampleConfig()).on('PUT /devices', undefined).on('DELETE /devices', undefined);
      const { result } = renderHook(() => useWebPush({ vapidPublicKey: 'AQID', language: 'ta-IN', timeZone: 'Asia/Kolkata' }), {
        wrapper: wrapperFor(server),
      });
      await waitFor(() => expect(result.current.subscribed).toBe(false));
      await act(async () => {
        await result.current.subscribe();
      });
      expect(result.current.subscribed).toBe(true);
      expect(server.callsTo('PUT /devices')[0]!.body).toEqual({
        platform: 'browser',
        language: 'ta-IN',
        timeZone: 'Asia/Kolkata',
        subscription: { endpoint: 'https://push.example/1', p256dh: 'p', auth: 'a' },
      });
      await act(async () => {
        await result.current.unsubscribe();
      });
      expect(result.current.subscribed).toBe(false);
      expect(server.callsTo('DELETE /devices')).toHaveLength(1);
    } finally {
      delete (navigator as unknown as Record<string, unknown>)['serviceWorker'];
      delete (window as unknown as Record<string, unknown>)['PushManager'];
      delete (window as unknown as Record<string, unknown>)['Notification'];
    }
  });
});

