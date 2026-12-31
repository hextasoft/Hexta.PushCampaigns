// Service worker of the React demo for campaign pushes sent by Hexta.PushCampaigns.WebPush (as the sample host's). The payload is
// {"notification":{"title","body","image","tag","data":{campaignId, openToken, url, link, imageDark, ...}}}.
// It shows the notification, reports "delivered" with the push's open token, and reports "opened" on a tap.
// The demo passes the API's address in the script URL: /sw.js?api=http://localhost:5180/api/push
const receiptsBase = new URL(self.location.href).searchParams.get('api') || '/api/push';

function report(kind, data) {
  if (!data || !data.openToken) {
    return Promise.resolve(); // test sends carry no open token and are never counted
  }
  return fetch(receiptsBase + '/' + kind, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ campaignId: data.campaignId, openToken: data.openToken }),
  }).catch(() => undefined);
}

self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', (event) => event.waitUntil(self.clients.claim()));

self.addEventListener('push', (event) => {
  const payload = event.data ? event.data.json() : {};
  const notification = payload.notification;
  if (!notification) {
    return;
  }

  const { title, ...options } = notification;
  event.waitUntil(Promise.all([
    self.registration.showNotification(title || '', options),
    report('delivered', options.data),
  ]));
});

self.addEventListener('notificationclick', (event) => {
  event.notification.close();
  const data = event.notification.data || {};
  // Copying this file? Replace "page" and "target" below with the one line a real app needs:
  //   const target = data.url || '/';
  // data.url is the page itself: an https address as it is, or LinkBaseUrl plus the link key's path, or the path alone
  // ("/plan") when no LinkBaseUrl is set. data.link is the link key for phones and is not what a browser should open.
  // This demo has none of the key pages, so a path shows which link was tapped instead.
  const page = data.url || '';
  const target = page.startsWith('https://') ? page : '/campaigns?link=' + encodeURIComponent(page || 'none');
  event.waitUntil(Promise.all([report('opened', data), self.clients.openWindow(target)]));
});
