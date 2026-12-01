// Reads the payload Hexta.PushCampaigns.WebPush sends: {"notification":{...}} for a visible message (the same shape
// Angular's service worker understands), or {"data":{...}} for a data-only one.
self.addEventListener('push', (event) => {
  const payload = event.data ? event.data.json() : {};
  if (!payload.notification) {
    console.log('Data-only push', payload.data);
    return;
  }

  const { title, ...options } = payload.notification;
  event.waitUntil(self.registration.showNotification(title ?? '', options));
});

self.addEventListener('notificationclick', (event) => {
  event.notification.close();
  const link = event.notification.data && event.notification.data.link;
  if (link) {
    event.waitUntil(clients.openWindow(link));
  }
});
