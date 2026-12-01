import { PushCampaignsClient } from './client';
import { DeviceRegistration, DeviceRemoval } from './models';
import {
  subscribeToWebPush,
  unsubscribeFromWebPush,
  vapidKeyToBytes,
  webPushSupported,
} from './web-push';

/** A browser with service workers and push, enough for the helper. */
function fakeBrowser(permission: NotificationPermission) {
  const subscription = {
    endpoint: 'https://push.example/abc',
    toJSON: () => ({ endpoint: 'https://push.example/abc', keys: { p256dh: 'p-key', auth: 'a-key' } }),
    unsubscribe: vi.fn(async () => true),
  } as unknown as PushSubscription;
  let current: PushSubscription | null = null;
  const pushManager = {
    getSubscription: vi.fn(async () => current),
    subscribe: vi.fn(async (_options: PushSubscriptionOptionsInit) => {
      current = subscription;
      return subscription;
    }),
  };
  const registration = { pushManager } as unknown as ServiceWorkerRegistration;
  const serviceWorker = {
    register: vi.fn(async () => registration),
    ready: Promise.resolve(registration),
    getRegistration: vi.fn(async () => registration),
  };
  Object.defineProperty(navigator, 'serviceWorker', { value: serviceWorker, configurable: true });
  Object.defineProperty(window, 'PushManager', { value: function PushManager() {}, configurable: true });
  const requestPermission = vi.fn(async () => permission);
  Object.defineProperty(window, 'Notification', {
    value: { permission: 'default', requestPermission },
    configurable: true,
  });
  return { serviceWorker, pushManager, subscription, requestPermission };
}

function fakeClient() {
  const registered: DeviceRegistration[] = [];
  const removed: DeviceRemoval[] = [];
  const client = new PushCampaignsClient({ apiBaseUrl: '/api/push', fetch: (async () => new Response(null, { status: 204 })) as typeof fetch });
  client.registerDevice = async (body) => {
    registered.push(body);
  };
  client.unregisterDevice = async (body) => {
    removed.push(body);
  };
  return { client, registered, removed };
}

describe('Web Push subscribe helper', () => {
  afterEach(() => {
    delete (navigator as unknown as Record<string, unknown>)['serviceWorker'];
    delete (window as unknown as Record<string, unknown>)['PushManager'];
    delete (window as unknown as Record<string, unknown>)['Notification'];
  });

  it('turns the VAPID public key into bytes', () => {
    expect(Array.from(vapidKeyToBytes('AQID_-8'))).toEqual([1, 2, 3, 255, 239]);
  });

  it('says when the browser cannot do Web Push', async () => {
    expect(webPushSupported()).toBe(false);
    const { client } = fakeClient();
    expect(await subscribeToWebPush({ client, vapidPublicKey: 'AQID' })).toEqual({ status: 'unsupported' });
  });

  it('asks, registers the service worker, subscribes with the key and sends PUT /devices with language and time zone', async () => {
    const browser = fakeBrowser('granted');
    const { client, registered } = fakeClient();
    const result = await subscribeToWebPush({
      client,
      vapidPublicKey: 'AQID',
      serviceWorkerUrl: '/push-sw.js',
      language: 'ta-IN',
      timeZone: 'Asia/Kolkata',
    });
    expect(result.status).toBe('subscribed');
    expect(browser.requestPermission).toHaveBeenCalled();
    expect(browser.serviceWorker.register).toHaveBeenCalledWith('/push-sw.js', undefined);
    const subscribeOptions = browser.pushManager.subscribe.mock.calls[0]![0];
    expect(subscribeOptions.userVisibleOnly).toBe(true);
    expect(Array.from(subscribeOptions.applicationServerKey as Uint8Array)).toEqual([1, 2, 3]);
    expect(registered).toEqual([
      {
        platform: 'browser',
        language: 'ta-IN',
        timeZone: 'Asia/Kolkata',
        subscription: { endpoint: 'https://push.example/abc', p256dh: 'p-key', auth: 'a-key' },
      },
    ]);
  });

  it('leaves out a language or time zone the browser cannot tell, so the server keeps what it has', async () => {
    fakeBrowser('granted');
    const { client, registered } = fakeClient();
    const language = Object.getOwnPropertyDescriptor(Navigator.prototype, 'language');
    Object.defineProperty(navigator, 'language', { value: '', configurable: true });
    const zone = vi.spyOn(Intl.DateTimeFormat.prototype, 'resolvedOptions').mockReturnValue({ timeZone: '' } as Intl.ResolvedDateTimeFormatOptions);
    try {
      await subscribeToWebPush({ client, vapidPublicKey: 'AQID' });
      expect(registered[0]).not.toHaveProperty('language');
      expect(registered[0]).not.toHaveProperty('timeZone');

      // null on purpose clears them.
      await subscribeToWebPush({ client, vapidPublicKey: 'AQID', language: null, timeZone: null });
      expect(registered[1]).toMatchObject({ language: null, timeZone: null });
    } finally {
      zone.mockRestore();
      delete (navigator as unknown as Record<string, unknown>)['language'];
      if (language) Object.defineProperty(Navigator.prototype, 'language', language);
    }
  });

  it('stops when the person blocks notifications', async () => {
    const browser = fakeBrowser('denied');
    const { client, registered } = fakeClient();
    expect(await subscribeToWebPush({ client, vapidPublicKey: 'AQID' })).toEqual({ status: 'denied', permission: 'denied' });
    expect(browser.serviceWorker.register).not.toHaveBeenCalled();
    expect(registered).toEqual([]);
  });

  it('removes the device from the server and unsubscribes', async () => {
    const browser = fakeBrowser('granted');
    const { client, removed } = fakeClient();
    expect(await unsubscribeFromWebPush({ client })).toBe(false);
    await subscribeToWebPush({ client, vapidPublicKey: 'AQID' });
    expect(await unsubscribeFromWebPush({ client })).toBe(true);
    expect(removed).toEqual([{ subscription: { endpoint: 'https://push.example/abc', p256dh: 'p-key', auth: 'a-key' } }]);
    expect(browser.subscription.unsubscribe).toHaveBeenCalled();
  });
});
