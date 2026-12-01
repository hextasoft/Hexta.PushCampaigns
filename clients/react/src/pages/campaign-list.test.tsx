import type { CampaignListItem } from '@hexta/push-campaigns-core';
import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { CampaignList } from './campaign-list';
import { pushRoutePath, type PushRoute } from '../ui/nav';
import { FakeServer, Reply, renderWithPush } from '../test/server';
import { sampleConfig } from '../test/fixtures';

const rows: CampaignListItem[] = [
  { id: '1', name: 'Diwali offer', status: 'sent', scheduledAtUtc: null, sentAtUtc: '2026-11-08T04:30:00Z', audienceCount: 1000, sent: 940, opened: 169 },
  { id: '2', name: 'New themes', status: 'scheduled', scheduledAtUtc: '2026-12-05T04:30:00Z', sentAtUtc: null, audienceCount: 500, sent: 0, opened: 0 },
  { id: '3', name: 'Come back', status: 'draft', scheduledAtUtc: null, sentAtUtc: null, audienceCount: null, sent: 0, opened: 0 },
];

const page = (items = rows, total = items.length) => ({ items, total, page: 1, pageSize: 20 });

function setup(server: FakeServer, options: { hrefs?: boolean; notice?: string } = {}) {
  const navigations: PushRoute[] = [];
  const rendered = renderWithPush(
    <CampaignList
      onNavigate={(to) => navigations.push(to)}
      hrefFor={options.hrefs ? (to) => `/campaigns/${pushRoutePath(to)}` : undefined}
      notice={options.notice}
    />,
    server,
    { locale: 'en-IN' },
  );
  return { ...rendered, navigations };
}

function row(name: string): HTMLElement {
  return screen.getByText(name).closest('tr')!;
}

function rowButton(label: string, name: string): HTMLElement | null {
  return within(row(name)).queryByRole('button', { name: label });
}

const server = () => new FakeServer().on('GET /config', sampleConfig()).on('GET /campaigns', page());

describe('CampaignList', () => {
  it('lists campaigns with status, sent and opened, and actions by status', async () => {
    const fake = server();
    setup(fake, { hrefs: true });
    await screen.findByText('Diwali offer');
    expect(fake.callsTo('GET /campaigns')[0]!.path).toBe('/campaigns?page=1&pageSize=20');
    expect(screen.getByText('169 (18%)')).toBeTruthy();
    expect(rowButton('Delete', 'Come back')).toBeTruthy();
    expect(rowButton('Delete', 'Diwali offer')).toBeNull();
    expect(rowButton('Cancel', 'New themes')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Diwali offer' }).getAttribute('href')).toBe('/campaigns/1/results');
    expect(screen.getByRole('link', { name: 'Come back' }).getAttribute('href')).toBe('/campaigns/3');
    expect(screen.getByRole('link', { name: '+ New campaign' }).getAttribute('href')).toBe('/campaigns/new');
    expect(within(row('New themes')).getByText('Scheduled').className).toContain('hpc-badge--scheduled');
  });

  it('filters by status tab and goes back to page 1', async () => {
    const fake = server().on('GET /campaigns', page(rows, 45));
    setup(fake);
    await screen.findByText('Diwali offer');
    fireEvent.click(screen.getByRole('button', { name: /Next page/ }));
    await waitFor(() => expect(fake.callsTo('GET /campaigns').at(-1)!.path).toContain('page=2'));
    expect(screen.getByText('Page 2 of 3')).toBeTruthy();

    fireEvent.click(screen.getByRole('tab', { name: 'Sent' }));
    await waitFor(() => expect(fake.callsTo('GET /campaigns').at(-1)!.path).toBe('/campaigns?page=1&pageSize=20&status=sent'));
    expect(screen.getByRole('tab', { name: 'Sent' }).getAttribute('aria-selected')).toBe('true');
  });

  it('moves between status tabs with the arrow keys', async () => {
    setup(server());
    await screen.findByText('Diwali offer');
    const all = screen.getByRole('tab', { name: 'All' });
    expect(all.tabIndex).toBe(0);
    expect(screen.getByRole('tab', { name: 'Draft' }).tabIndex).toBe(-1);
    fireEvent.keyDown(all, { key: 'ArrowRight' });
    expect(document.activeElement).toBe(screen.getByRole('tab', { name: 'Draft' }));
    fireEvent.keyDown(document.activeElement!, { key: 'End' });
    expect(screen.getByRole('tab', { name: 'Cancelled' }).getAttribute('aria-selected')).toBe('true');
  });

  it('deletes after confirming, then reloads', async () => {
    const fake = server().on('DELETE /campaigns/3', undefined).on('GET /campaigns', page(), page(rows.slice(0, 2)));
    const { asked } = setup(fake);
    await screen.findByText('Come back');
    fireEvent.click(rowButton('Delete', 'Come back')!);
    await screen.findByText('Campaign deleted.');
    expect(asked[0]).toMatchObject({ title: 'Delete this campaign?', tone: 'danger' });
    expect(asked[0]!.message).toContain('Come back');
    await waitFor(() => expect(screen.queryByText('Come back')).toBeNull());
  });

  it('cancels a scheduled campaign after confirming', async () => {
    const fake = server().on('POST /campaigns/2/cancel', undefined);
    const { asked } = setup(fake);
    await screen.findByText('New themes');
    fireEvent.click(rowButton('Cancel', 'New themes')!);
    await screen.findByText('Campaign cancelled.');
    expect(asked[0]?.title).toBe('Cancel this campaign?');
    expect(fake.callsTo('POST /campaigns/2/cancel')).toHaveLength(1);
  });

  it('keeps the campaign when the person says no', async () => {
    const fake = server();
    const { answers } = setup(fake);
    answers.next = false;
    await screen.findByText('Come back');
    fireEvent.click(rowButton('Delete', 'Come back')!);
    await new Promise((resolve) => setTimeout(resolve, 10));
    expect(fake.callsTo('DELETE /campaigns/3')).toHaveLength(0);
  });

  it('offers "Use again" for past campaigns (a new draft with the text and pictures) and opens it', async () => {
    const fake = server().on('POST /campaigns/1/duplicate', { id: '9', name: 'Diwali offer', status: 'draft' });
    const { asked, navigations } = setup(fake);
    await screen.findByText('Diwali offer');
    expect(rowButton('Duplicate', 'Diwali offer')).toBeNull();
    expect(rowButton('Duplicate', 'Come back')).toBeTruthy();
    fireEvent.click(rowButton('Use again', 'Diwali offer')!);
    await waitFor(() => expect(navigations).toEqual([{ page: 'edit', id: '9' }]));
    expect(asked[0]).toMatchObject({ title: 'Use this campaign again?', confirmLabel: 'Make a new draft' });
  });

  it('shows the server’s problem message when an action fails', async () => {
    const fake = server().on('DELETE /campaigns/3', new Reply(409, { title: 'Only drafts and cancelled campaigns can be deleted.', status: 409 }));
    setup(fake);
    await screen.findByText('Come back');
    fireEvent.click(rowButton('Delete', 'Come back')!);
    await screen.findByText('Only drafts and cancelled campaigns can be deleted.');
  });

  it('shows the notice it was opened with, an empty state and a retry after a failure', async () => {
    const fake = new FakeServer().on('GET /config', sampleConfig()).on('GET /campaigns', new Reply(500, { title: 'Oops' }), page([]));
    const { navigations } = setup(fake, { notice: 'Campaign scheduled.' });
    expect(screen.getByText('Campaign scheduled.')).toBeTruthy();
    await screen.findByText(/Could not load this/);
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await screen.findByText('No campaigns here yet.');
    fireEvent.click(screen.getByRole('button', { name: 'Create your first campaign' }));
    expect(navigations).toEqual([{ page: 'new' }]);
  });
});
