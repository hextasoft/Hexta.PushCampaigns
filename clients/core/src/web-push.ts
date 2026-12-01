import { PushCampaignsClient } from './client';
import { WebPushSubscriptionKeys } from './models';

/**
 * Turning browser notifications on and off with Web Push (no Firebase): register the product's service worker,
 * subscribe with the server's VAPID public key, and send the subscription to `PUT /devices` with the browser's
 * language and time zone. The service worker itself (showing the notification, reporting delivered and opened) is the
 * product's; see the campaigns sample host's `wwwroot/sw.js`.
 */

/** Whether this browser can do Web Push (service workers, PushManager and notifications). */
export function webPushSupported(): boolean {
  return (
    typeof navigator !== 'undefined' &&
    'serviceWorker' in navigator &&
    typeof window !== 'undefined' &&
    'PushManager' in window &&
    'Notification' in window
  );
}

/** A VAPID public key (base64url, as the server gives it) → the bytes `PushManager.subscribe` wants. */
export function vapidKeyToBytes(base64Url: string): Uint8Array<ArrayBuffer> {
  const padded = (base64Url + '='.repeat((4 - (base64Url.length % 4)) % 4)).replace(/-/g, '+').replace(/_/g, '/');
  const binary = atob(padded);
  const bytes = new Uint8Array(new ArrayBuffer(binary.length));
  for (let index = 0; index < binary.length; index++) bytes[index] = binary.charCodeAt(index);
  return bytes;
}

/** The endpoint and keys of a subscription, in the shape `PUT /devices` takes. */
export function subscriptionKeys(subscription: PushSubscription): WebPushSubscriptionKeys {
  const json = subscription.toJSON();
  return { endpoint: json.endpoint ?? subscription.endpoint, p256dh: json.keys?.['p256dh'] ?? '', auth: json.keys?.['auth'] ?? '' };
}

/** The browser's time zone (IANA), or null. */
export function browserTimeZone(): string | null {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || null;
  } catch {
    return null;
  }
}

export interface WebPushOptions {
  /** The client for the endpoints (its headers carry the person's sign-in). */
  client: PushCampaignsClient;
  /** The server's VAPID public key (base64url): `PushCampaigns:WebPush:PublicKey`. Not secret. */
  vapidPublicKey: string;
  /** The product's service worker. Default `/sw.js`. Ignored when `registration` is given. */
  serviceWorkerUrl?: string;
  /** Service worker scope. Default: the browser's default for the script's folder. */
  scope?: string;
  /** An existing registration to use instead of registering `serviceWorkerUrl`. */
  registration?: ServiceWorkerRegistration;
  /** BCP 47 tag sent with the device. Default: the browser's language (left out when unknown: the server keeps what it has). `null` clears it. */
  language?: string | null;
  /** IANA time zone sent with the device. Default: the browser's (left out when unknown). `null` clears it. */
  timeZone?: string | null;
}

export type WebPushResult =
  | { status: 'subscribed'; subscription: PushSubscription }
  | { status: 'unsupported' }
  | { status: 'denied'; permission: NotificationPermission };

async function registrationFor(options: Pick<WebPushOptions, 'registration' | 'serviceWorkerUrl' | 'scope'>): Promise<ServiceWorkerRegistration> {
  if (options.registration) return options.registration;
  const url = options.serviceWorkerUrl ?? '/sw.js';
  await navigator.serviceWorker.register(url, options.scope ? { scope: options.scope } : undefined);
  return navigator.serviceWorker.ready;
}

/**
 * Asks for permission (call it from a click: browsers refuse prompts that no one asked for), subscribes (or reuses
 * the existing subscription) and registers it with `PUT /devices`.
 */
export async function subscribeToWebPush(options: WebPushOptions): Promise<WebPushResult> {
  if (!webPushSupported()) return { status: 'unsupported' };
  const permission = Notification.permission === 'granted' ? 'granted' : await Notification.requestPermission();
  if (permission !== 'granted') return { status: 'denied', permission };
  const registration = await registrationFor(options);
  let subscription = await registration.pushManager.getSubscription();
  if (!subscription) {
    subscription = await registration.pushManager.subscribe({
      userVisibleOnly: true,
      applicationServerKey: vapidKeyToBytes(options.vapidPublicKey),
    });
  }
  // A value the browser can't tell is left out, so the server keeps what it has; null clears only when the product
  // passes it on purpose.
  const language = options.language === undefined ? navigator.language || undefined : options.language;
  const timeZone = options.timeZone === undefined ? browserTimeZone() ?? undefined : options.timeZone;
  await options.client.registerDevice({
    platform: 'browser',
    ...(language === undefined ? {} : { language }),
    ...(timeZone === undefined ? {} : { timeZone }),
    subscription: subscriptionKeys(subscription),
  });
  return { status: 'subscribed', subscription };
}

/** The browser's current subscription for the service worker, or null. */
export async function currentWebPushSubscription(
  options: Pick<WebPushOptions, 'registration' | 'serviceWorkerUrl' | 'scope'> = {},
): Promise<PushSubscription | null> {
  if (!webPushSupported()) return null;
  const registration =
    options.registration ?? (await navigator.serviceWorker.getRegistration(options.scope ?? options.serviceWorkerUrl ?? '/'));
  return registration ? registration.pushManager.getSubscription() : null;
}

/**
 * Removes the device from the server (`DELETE /devices`) and unsubscribes the browser. False when it was not
 * subscribed.
 */
export async function unsubscribeFromWebPush(
  options: Pick<WebPushOptions, 'client' | 'registration' | 'serviceWorkerUrl' | 'scope'>,
): Promise<boolean> {
  const subscription = await currentWebPushSubscription(options);
  if (!subscription) return false;
  try {
    await options.client.unregisterDevice({ subscription: subscriptionKeys(subscription) });
  } finally {
    await subscription.unsubscribe();
  }
  return true;
}
