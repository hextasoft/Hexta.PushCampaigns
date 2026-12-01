import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { CampaignReport } from './campaign-report';
import { pushRoutePath, type PushRoute } from '../ui/nav';
import { FakeServer, Reply, renderWithPush } from '../test/server';
import { sampleCampaign, sampleConfig, sampleReport } from '../test/fixtures';

const people = {
  items: [
    { name: 'Priya S', reference: 'shop-1042', status: 'failed', reason: 'tokenNotRegistered', device: 'android', language: 'en', atUtc: '2027-01-14T03:31:00Z' },
    { name: null, reference: 'shop-2077', status: 'skipped', reason: 'weeklyCap', device: 'ios', language: 'ta', atUtc: null },
  ],
  total: 2,
  page: 1,
  pageSize: 50,
};

function server(...reports: unknown[]) {
  return new FakeServer()
    .on('GET /config', sampleConfig())
    .on('GET /campaigns/c-1', { ...sampleCampaign(), status: 'sent', sentAtUtc: '2027-01-14T03:30:00Z', createdBy: 'Meena' })
    .on('GET /campaigns/c-1/results', ...(reports.length ? reports : [sampleReport()]))
    .on('GET /campaigns/c-1/results?details=true&page=1', people)
    .on('GET /campaigns/c-1/results?details=true&page=1&status=failed', { ...people, items: people.items.slice(0, 1), total: 1 });
}

function setup(fake: FakeServer, refreshMs?: number) {
  const navigations: PushRoute[] = [];
  const rendered = renderWithPush(
    <CampaignReport id="c-1" refreshMs={refreshMs} onNavigate={(to) => navigations.push(to)} hrefFor={(to) => `/campaigns/${pushRoutePath(to)}`} />,
    fake,
    { locale: 'en-IN' },
  );
  return { ...rendered, navigations };
}

describe('CampaignReport', () => {
  it('shows the funnel, skipped and failed reasons, breakdowns and people', async () => {
    const fake = server();
    const { navigations } = setup(fake);
    await screen.findByText('Delivery report: “Pongal 2027 – Gold offer”');
    await screen.findByText('Priya S');

    const funnelItems = [...document.querySelectorAll('.hpc-funnel li')].map((item) =>
      [...item.querySelectorAll('.hpc-funnel__name, .hpc-funnel__count, .hpc-funnel__head .hpc-hint')].map((part) => part.textContent).join(' '),
    );
    expect(funnelItems).toEqual(['Targeted 1,200', 'Sent 1,000 100% of sent', 'Delivered 900 90% of sent', 'Opened 180 18% of sent']);
    expect(screen.getByTestId('delivered-note').textContent).toContain('iPhone delivery is best-effort');
    expect(screen.getByTestId('made-by').textContent).toBe('Created by Meena.');

    const skipped = screen.getByTestId('skipped').textContent!;
    for (const reason of ['Turned offers off', 'No device to send to', 'No device in the chosen languages', 'Weekly limit reached']) {
      expect(skipped).toContain(reason);
    }
    const failed = screen.getByTestId('failed').textContent!;
    expect(failed).toContain('App removed or sign-in expired');
    expect(failed).toContain('somethingNew');
    expect(screen.getByText('91.4%')).toBeTruthy();
    expect(screen.getByText('17.1%')).toBeTruthy();
    expect(screen.getByTestId('targeted-of').textContent).toBe('Reached 1,000 of 1,200 people.');
    expect(screen.getAllByText('தமிழ்').length).toBeGreaterThan(0);
    expect(screen.getAllByText('iPhone').length).toBeGreaterThan(0);
    expect(screen.getByText('Did the action', { exact: false })).toBeTruthy();

    const peopleTable = within(screen.getByTestId('people'));
    expect(peopleTable.getByText('Priya S')).toBeTruthy();
    expect(peopleTable.getByText('shop-2077')).toBeTruthy();
    expect(peopleTable.getByText('Weekly limit reached')).toBeTruthy();
    expect(peopleTable.getByText('App removed or sign-in expired')).toBeTruthy();
    expect(fake.calls.some((call) => call.path === '/campaigns/c-1/results?details=true&page=1')).toBe(true);

    const back = screen.getByRole('link', { name: '‹ Back' });
    expect(back.getAttribute('href')).toBe('/campaigns/');
    fireEvent.click(back);
    expect(navigations).toEqual([{ page: 'list' }]);
  });

  it('says until when a waiting campaign is held for quiet hours, and when only totals are kept', async () => {
    setup(
      server(sampleReport({ status: 'scheduled', state: 'waiting', nextAtUtc: '2027-01-14T03:30:00Z', progress: { done: 10, total: 15 }, archived: true })),
      60_000,
    );
    // 03:30 UTC is 9:00 am in Asia/Kolkata, the configured time zone.
    const held = await screen.findByTestId('held-until');
    expect(held.textContent).toContain('sending continues at');
    expect(held.textContent).toMatch(/9:00/);
    expect(screen.getByTestId('archived')).toBeTruthy();
  });

  it('switches over time between days and hours (hours in the configured time zone)', async () => {
    setup(server());
    expect((await screen.findByTestId('over-time')).textContent).toContain('14 Jan 2027');
    fireEvent.click(screen.getByRole('tab', { name: 'Hour' }));
    const rows = screen.getByTestId('over-time').textContent!;
    expect(rows).toContain('08:30');
    expect(rows).toContain('09:30');
  });

  it('filters people by status and downloads the CSV', async () => {
    const fake = server().on('GET /campaigns/c-1/results.csv', new Reply(200, 'Name,Status\n', 'text/csv'));
    setup(fake);
    await screen.findByText('shop-2077');
    fireEvent.click(screen.getByRole('tab', { name: 'Failed' }));
    await waitFor(() => expect(screen.queryByText('shop-2077')).toBeNull());
    expect(fake.calls.at(-1)!.path).toBe('/campaigns/c-1/results?details=true&page=1&status=failed');

    const createObjectURL = vi.fn(() => 'blob:csv');
    const original = URL.createObjectURL;
    URL.createObjectURL = createObjectURL;
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    try {
      fireEvent.click(screen.getByRole('button', { name: 'Download CSV' }));
      await waitFor(() => expect(createObjectURL).toHaveBeenCalled());
      expect(click).toHaveBeenCalled();
      expect(fake.callsTo('GET /campaigns/c-1/results.csv')).toHaveLength(1);
    } finally {
      URL.createObjectURL = original;
      click.mockRestore();
    }
  });

  it('shows "Sending n of N" and refreshes until done', async () => {
    const fake = server(
      sampleReport({ status: 'sending', progress: { done: 400, total: 1000 } }),
      sampleReport({ status: 'sent', progress: null }),
    );
    setup(fake, 30);
    const progress = await screen.findByTestId('sending-progress');
    expect(progress.textContent).toContain('Sending 400 of 1,000');
    expect(within(progress).getByRole('progressbar').getAttribute('aria-valuenow')).toBe('400');

    await waitFor(() => expect(screen.queryByTestId('sending-progress')).toBeNull());
    const reportCalls = fake.callsTo('GET /campaigns/c-1/results').filter((call) => !call.path.includes('details')).length;
    await act(() => new Promise((resolve) => setTimeout(resolve, 120)));
    expect(fake.callsTo('GET /campaigns/c-1/results').filter((call) => !call.path.includes('details')).length).toBe(reportCalls);
  });

  it('offers a retry when the report cannot be loaded', async () => {
    const fake = server(new Reply(500, { title: 'Oops' }), sampleReport());
    setup(fake);
    await screen.findByText(/Could not load this/);
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await screen.findByText('From audience to opens');
  });
});
