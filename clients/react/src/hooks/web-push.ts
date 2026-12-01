import {
  currentWebPushSubscription,
  subscribeToWebPush,
  unsubscribeFromWebPush,
  webPushSupported,
  type WebPushOptions,
  type WebPushResult,
} from '@hexta/push-campaigns-core';
import { useCallback, useEffect, useRef, useState } from 'react';
import { usePushCampaigns } from '../provider';

export interface WebPushState {
  /** Whether this browser can do Web Push at all. */
  supported: boolean;
  /** The browser's notification permission (`default` until asked). */
  permission: NotificationPermission | 'unsupported';
  /** Whether this browser has a subscription (null while checking). */
  subscribed: boolean | null;
  busy: boolean;
  /** The last failure, or null. */
  error: unknown;
  /** Asks for permission and subscribes this browser (call it from a click). */
  subscribe: () => Promise<WebPushResult | null>;
  /** Removes this browser from the server and unsubscribes it. */
  unsubscribe: () => Promise<void>;
}

/**
 * Turns browser notifications on and off for the person signed in, through the provider's client
 * (`PUT /devices` / `DELETE /devices`). The product's service worker shows the pushes.
 *
 * ```tsx
 * const push = useWebPush({ vapidPublicKey, serviceWorkerUrl: '/sw.js' });
 * <button onClick={push.subscribe} disabled={!push.supported || push.busy}>Turn on notifications</button>
 * ```
 */
export function useWebPush(options: Omit<WebPushOptions, 'client'>): WebPushState {
  const { client } = usePushCampaigns();
  const supported = webPushSupported();
  const [permission, setPermission] = useState<WebPushState['permission']>(
    supported ? Notification.permission : 'unsupported',
  );
  const [subscribed, setSubscribed] = useState<boolean | null>(supported ? null : false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const optionsRef = useRef(options);
  optionsRef.current = options;

  useEffect(() => {
    if (!supported) return;
    let stopped = false;
    currentWebPushSubscription(optionsRef.current).then(
      (subscription) => !stopped && setSubscribed(!!subscription),
      () => !stopped && setSubscribed(false),
    );
    return () => {
      stopped = true;
    };
  }, [supported]);

  const subscribe = useCallback(async () => {
    setBusy(true);
    setError(null);
    try {
      const result = await subscribeToWebPush({ ...optionsRef.current, client });
      if (result.status === 'subscribed') setSubscribed(true);
      if (supported) setPermission(Notification.permission);
      return result;
    } catch (failure) {
      setError(failure);
      return null;
    } finally {
      setBusy(false);
    }
  }, [client, supported]);

  const unsubscribe = useCallback(async () => {
    setBusy(true);
    setError(null);
    try {
      await unsubscribeFromWebPush({ ...optionsRef.current, client });
      setSubscribed(false);
    } catch (failure) {
      setError(failure);
    } finally {
      setBusy(false);
    }
  }, [client]);

  return { supported, permission, subscribed, busy, error, subscribe, unsubscribe };
}
