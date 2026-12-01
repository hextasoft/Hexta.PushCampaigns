import {
  CampaignEditor,
  CampaignList,
  CampaignReport,
  PushCampaignsProvider,
  pushRoutePath,
  usePushConfirm,
  usePushSettings,
  useWebPush,
  type PushNavigateOptions,
  type PushRoute,
} from '@hexta/push-campaigns-react';
import { StrictMode, useCallback, useEffect, useRef, useState } from 'react';
import { createRoot } from 'react-dom/client';
import {
  Link,
  Navigate,
  Outlet,
  RouterProvider,
  createBrowserRouter,
  useBlocker,
  useLocation,
  useNavigate,
  useParams,
} from 'react-router';
import { MOCK_BASE, mockPushFetch } from './mock-backend';
import { demoServer } from './server-choice';
import './styles.css';

const server = demoServer();
const BASE = '/campaigns';

/** Where each page lives in this app (the library's paths under /campaigns). */
const hrefFor = (to: PushRoute) => `${BASE}/${pushRoutePath(to)}`;

/** The pages ask to go somewhere; React Router goes there, carrying the editor's notice for the list. */
function useGo() {
  const navigate = useNavigate();
  return useCallback(
    (to: PushRoute, options?: PushNavigateOptions) => navigate(hrefFor(to), { state: options?.notice ? { notice: options.notice } : null }),
    [navigate],
  );
}

function ListRoute() {
  const go = useGo();
  const location = useLocation();
  const navigate = useNavigate();
  const notice = (location.state as { notice?: string } | null)?.notice ?? null;
  // Show the notice once: forget it in the history entry, so a reload doesn't show it again.
  useEffect(() => {
    if (notice) navigate(location.pathname, { replace: true, state: null });
  }, [notice, navigate, location.pathname]);
  return <CampaignList onNavigate={go} hrefFor={hrefFor} notice={notice} />;
}

function EditorRoute() {
  const { id } = useParams();
  const go = useGo();
  const confirm = usePushConfirm();
  const labels = usePushSettings().labels;
  // A ref, not state: the editor reports "saved" just before it navigates away after sending.
  const dirty = useRef(false);
  const blocker = useBlocker(() => dirty.current);
  useEffect(() => {
    if (blocker.state !== 'blocked') return;
    void confirm({
      title: labels.unsavedTitle,
      message: labels.unsavedMessage,
      confirmLabel: labels.unsavedLeave,
      cancelLabel: labels.unsavedStay,
      tone: 'danger',
    }).then((leave) => (leave ? blocker.proceed() : blocker.reset()));
  }, [blocker, confirm, labels]);
  return (
    <CampaignEditor
      key={id ?? 'new'}
      id={id}
      onNavigate={go}
      hrefFor={hrefFor}
      onDirtyChange={(value) => (dirty.current = value)}
      // Show the new campaign's address without starting the editor again.
      onCreated={(newId) => window.history.replaceState(window.history.state, '', hrefFor({ page: 'edit', id: newId }))}
    />
  );
}

function ReportRoute() {
  const { id } = useParams();
  const go = useGo();
  return <CampaignReport id={id!} onNavigate={go} hrefFor={hrefFor} />;
}

/** "Turn on notifications" for this browser, so "Send a test to me" and campaigns reach it through Web Push. */
function BrowserNotifications({ apiBaseUrl }: { apiBaseUrl: string }) {
  const [vapidPublicKey, setKey] = useState<string | null>(null);
  useEffect(() => {
    const origin = new URL(apiBaseUrl, window.location.href).origin;
    fetch(`${origin}/sample/vapid-public-key`)
      .then((response) => (response.ok ? response.json() : null))
      .then((body: { publicKey?: string } | null) => setKey(body?.publicKey ?? null))
      .catch(() => setKey(null));
  }, [apiBaseUrl]);
  const push = useWebPush({
    vapidPublicKey: vapidPublicKey ?? '',
    serviceWorkerUrl: `/sw.js?api=${encodeURIComponent(apiBaseUrl)}`,
    scope: '/',
  });
  if (!vapidPublicKey) return null;
  return (
    <div className="demo-push" role="status" aria-live="polite">
      <span>
        Browser notifications:{' '}
        {!push.supported
          ? 'not supported here'
          : push.permission === 'denied'
            ? 'blocked for this site'
            : push.subscribed
              ? 'on for this browser'
              : 'off'}
      </span>
      {push.supported && push.permission !== 'denied' && (
        <button type="button" disabled={push.busy} onClick={() => void (push.subscribed ? push.unsubscribe() : push.subscribe())}>
          {push.subscribed ? 'Turn off' : 'Turn on notifications'}
        </button>
      )}
      {push.error ? <span>Could not change it: {String((push.error as Error).message ?? push.error)}</span> : null}
    </div>
  );
}

function Shell() {
  const [theme, setTheme] = useState<'light' | 'dark'>(() =>
    window.matchMedia?.('(prefers-color-scheme: dark)').matches ? 'dark' : 'light',
  );
  useEffect(() => {
    document.documentElement.dataset['theme'] = theme;
  }, [theme]);
  return (
    <PushCampaignsProvider
      apiBaseUrl={server.apiBaseUrl ?? MOCK_BASE}
      // The pretend server answers only when no real server was chosen (a fetch for the provider; the global one is
      // left alone).
      fetch={server.apiBaseUrl ? undefined : mockPushFetch}
      sender={server.sender}
      senderHeader={server.senderHeader}
      // The campaigns sample host's development-only sign-in: act as a seeded person.
      headers={server.devUser ? { 'X-Dev-User': server.devUser } : undefined}
      // Example only: a product turns its in-app paths into full addresses for the "Opens …" hint.
      linkResolver={(link) => `app.example.com${link.path}`}
      labels={{ appName: 'Example Books' }}
      locale="en-IN"
    >
      <header className="demo-bar">
        <Link to={BASE}>Example Books</Link>
        <span className="demo-tag">Push campaigns demo, React ({server.apiBaseUrl ?? 'pretend server in the browser'})</span>
        <span className="demo-spacer" />
        <button type="button" aria-pressed={theme === 'dark'} onClick={() => setTheme(theme === 'dark' ? 'light' : 'dark')}>
          Dark theme
        </button>
      </header>
      <main>
        {server.apiBaseUrl && <BrowserNotifications apiBaseUrl={server.apiBaseUrl} />}
        <Outlet />
      </main>
    </PushCampaignsProvider>
  );
}

const router = createBrowserRouter([
  {
    path: '/',
    element: <Shell />,
    children: [
      { index: true, element: <Navigate to={BASE} replace /> },
      { path: 'campaigns', element: <ListRoute /> },
      { path: 'campaigns/new', element: <EditorRoute /> },
      { path: 'campaigns/:id', element: <EditorRoute /> },
      { path: 'campaigns/:id/results', element: <ReportRoute /> },
    ],
  },
]);

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <RouterProvider router={router} />
  </StrictMode>,
);
