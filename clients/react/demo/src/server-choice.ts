import type { PushSenderKind } from '@hexta/push-campaigns-react';

/** Which server the demo talks to. */
export interface DemoServer {
  /** A real server's mount, e.g. `http://localhost:5180/api/push`. */
  apiBaseUrl: string;
  sender: PushSenderKind;
  senderHeader: boolean;
  /** The sample host's development sign-in (`X-Dev-User`), e.g. `p01`; null signs in as its default person. */
  devUser: string | null;
}

const STORAGE_KEY = 'hexta-push-react-demo-server';

/**
 * Reads the choice from the address once and keeps it for the tab, as the Angular demo does:
 *
 * - `?api=http://localhost:5180/api/push` — the campaigns sample host (platform editor), the default;
 * - `?api=http://localhost:5180/api/shop/push&sender=tenant` — the shop's editor;
 * - `&senderHeader=1` sends `X-Push-Sender`; `&devUser=p01` acts as a seeded person.
 */
export function demoServer(): DemoServer {
  const fallback: DemoServer = { apiBaseUrl: 'http://localhost:5180/api/push', sender: 'platform', senderHeader: false, devUser: null };
  const query = new URLSearchParams(window.location.search);
  const api = query.get('api');
  if (api) {
    const chosen: DemoServer = {
      apiBaseUrl: api.replace(/\/+$/, ''),
      sender: query.get('sender') === 'tenant' ? 'tenant' : 'platform',
      senderHeader: query.get('senderHeader') === '1',
      devUser: query.get('devUser'),
    };
    try {
      sessionStorage.setItem(STORAGE_KEY, JSON.stringify(chosen));
    } catch {
      // Storage may be blocked; the choice then lasts until the next full page load.
    }
    return chosen;
  }
  try {
    const stored = sessionStorage.getItem(STORAGE_KEY);
    if (stored) return { ...fallback, ...(JSON.parse(stored) as Partial<DemoServer>) };
  } catch {
    // Ignore unreadable storage.
  }
  return fallback;
}
