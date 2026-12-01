import { CampaignList, PushApiError, PushCampaignsClient, PushCampaignsProvider, confirmationNeeded } from '@hexta/push-campaigns-react';
import { render, screen } from '@testing-library/react';
import { MOCK_BASE, mockDelay, mockPushFetch } from './mock-backend';

/** The demo's pretend server, through the same client the pages use. The server keeps its state across these tests. */
describe('demo pretend server', () => {
  const client = new PushCampaignsClient({ apiBaseUrl: MOCK_BASE, fetch: mockPushFetch });
  const newCampaign = {
    name: 'Pongal offer',
    content: [{ language: 'en', title: 'Happy Pongal!', body: 'Gold at 30% off', imageUrl: null, link: null }],
    audience: { devices: ['android' as const, 'ios' as const, 'browser' as const], conditions: [] },
    festival: 'pongal',
  };

  beforeAll(() => {
    mockDelay.milliseconds = 0;
  });

  it('answers the editor setup: configuration, options, festivals and the audience count', async () => {
    const config = await client.getConfig();
    expect(config.defaultLanguage).toBe('en');
    expect(config.confirmAudienceAbove).toBe(1000);
    expect((await client.getDimensionOptions('state')).map((option) => option.label)).toContain('Tamil Nadu');
    expect((await client.getFestivals(2027)).map((festival) => festival.key)).toContain('pongal');
    const count = await client.countAudience({ devices: ['android'], conditions: [] });
    expect(count.people).toBeGreaterThan(0);
  });

  it('lists, saves, copies, cancels and deletes campaigns', async () => {
    const first = await client.listCampaigns();
    expect(first.items.map((item) => item.name)).toContain('Diwali 2026 – Gold offer');
    expect((await client.listCampaigns({ status: 'draft' })).items.every((item) => item.status === 'draft')).toBe(true);

    const created = await client.createCampaign(newCampaign);
    expect(created.status).toBe('draft');
    const renamed = await client.updateCampaign(created.id, { ...newCampaign, name: 'Pongal offer 2027' });
    expect((await client.getCampaign(created.id)).name).toBe(renamed.name);

    const copy = await client.duplicateCampaign(created.id);
    expect(copy.name).toBe('Pongal offer 2027 (copy)');
    await client.cancelCampaign(copy.id);
    await client.deleteCampaign(copy.id);
    await expect(client.getCampaign(copy.id)).rejects.toMatchObject({ status: 404 });

    const refusal = await client.deleteCampaign('1').catch((error: unknown) => error);
    expect(refusal).toBeInstanceOf(PushApiError);
    expect((refusal as PushApiError).status).toBe(409);
    await expect(client.createCampaign({ ...newCampaign, name: '' })).rejects.toMatchObject({ status: 400 });
  });

  it('asks to confirm a large audience with a 409, then sends, and reports progress until done', async () => {
    const created = await client.createCampaign(newCampaign);
    expect(await client.testSend(created.id)).toMatchObject({ sent: 2, failed: 0 });

    const asked = await client.scheduleCampaign(created.id, { sendAtUtc: null }).catch((error: unknown) => error);
    const numbers = confirmationNeeded(asked);
    expect(numbers?.people).toBeGreaterThan(1000);

    const sending = await client.scheduleCampaign(created.id, { sendAtUtc: null, confirm: true });
    expect(sending.status).toBe('sending');
    const firstReport = await client.getResults(created.id);
    expect(firstReport.state).toBe('sending');
    expect(firstReport.progress?.done).toBeLessThan(firstReport.progress!.total);
    let report = firstReport;
    for (let round = 0; round < 5 && report.progress; round++) report = await client.getResults(created.id);
    expect(report.state).toBe('done');
    expect((await client.getCampaign(created.id)).status).toBe('sent');

    const people = await client.getRecipients(created.id, { status: 'failed' });
    expect(people.items.every((row) => row.status === 'failed')).toBe(true);
    const csv = await (await client.downloadResultsCsv(created.id)).text();
    expect(csv.split('\n')[0]).toBe('Name,Reference,Status,Reason,Device,Language');
  });

  it('keeps uploaded pictures and fills their addresses from the key', async () => {
    const upload = await client.uploadImage(new File([new Uint8Array(10)], 'offer.jpg', { type: 'image/jpeg' }), 'dark');
    expect(upload).toMatchObject({ width: 1024, height: 512, theme: 'dark' });
    expect(upload.url).toMatch(/^data:image\/jpeg/);
    const created = await client.createCampaign({
      ...newCampaign,
      content: [{ ...newCampaign.content[0]!, imageKeyDark: upload.key }],
    });
    expect(created.content[0]!.imageUrlDark).toBe(upload.url);
  });

  it('stops when the call is aborted', async () => {
    mockDelay.milliseconds = 50;
    const controller = new AbortController();
    const pending = client.getConfig({ signal: controller.signal });
    controller.abort();
    await expect(pending).rejects.toMatchObject({ name: 'AbortError' });
    mockDelay.milliseconds = 0;
  });

  it('serves the pages through the provider', async () => {
    render(
      <PushCampaignsProvider apiBaseUrl={MOCK_BASE} sender="platform" fetch={mockPushFetch}>
        <CampaignList onNavigate={() => {}} />
      </PushCampaignsProvider>,
    );
    expect(await screen.findByText('Diwali 2026 – Gold offer')).toBeTruthy();
  });
});
