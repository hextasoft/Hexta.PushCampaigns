import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { CampaignEditor } from './campaign-editor';
import type { PushRoute } from '../ui/nav';
import { sampleCampaign, sampleConfig } from '../test/fixtures';
import { Reply, renderWithPush, standardServer } from '../test/server';

function type(element: HTMLElement, value: string) {
  fireEvent.change(element, { target: { value } });
}

function setup(id?: string, server = standardServer()) {
  const navigations: { to: PushRoute; notice?: string }[] = [];
  const created: string[] = [];
  const dirty: boolean[] = [];
  const rendered = renderWithPush(
    <CampaignEditor
      id={id}
      onNavigate={(to, options) => navigations.push({ to, notice: options?.notice })}
      onCreated={(newId) => created.push(newId)}
      onDirtyChange={(value) => dirty.push(value)}
    />,
    server,
  );
  return { ...rendered, navigations, created, dirty };
}

describe('CampaignEditor', () => {
  it('creates a draft, then sends it now with the server’s large-audience confirmation', async () => {
    const server = standardServer()
      .on('POST /campaigns', { ...sampleCampaign(), id: 'new-1', status: 'draft' })
      .on(
        'POST /campaigns/new-1/schedule',
        new Reply(409, { title: 'Conflict', status: 409, confirmationNeeded: true, people: 1250, devices: 1610 }),
        { ...sampleCampaign(), id: 'new-1', status: 'sending' },
      );
    const { asked, navigations, created, dirty } = setup(undefined, server);

    await screen.findByText('About 1,200 people, 1,500 devices');
    expect(server.callsTo('POST /audience/count').at(-1)!.body).toEqual({ devices: ['android', 'ios', 'browser'], conditions: [] });
    expect(dirty.at(-1)).toBe(false);

    type(screen.getByLabelText('Campaign name'), 'Pongal offer');
    type(screen.getByLabelText('Title'), 'Happy Pongal!');
    type(screen.getByLabelText('Message', { selector: 'textarea' }), 'Gold at 30% off');
    expect(dirty.at(-1)).toBe(true);
    expect(document.getElementById('hpc-title-count')!.textContent).toBe('13 / 65');

    fireEvent.click(screen.getByRole('button', { name: 'Save draft' }));
    await screen.findByText('Draft saved.');
    expect(server.callsTo('POST /campaigns')[0]!.body).toEqual({
      name: 'Pongal offer',
      content: [
        { language: 'en', title: 'Happy Pongal!', body: 'Gold at 30% off', imageUrl: null, imageKey: null, imageUrlDark: null, imageKeyDark: null, link: null },
      ],
      audience: { devices: ['android', 'ios', 'browser'], conditions: [] },
      festival: null,
    });
    expect(created).toEqual(['new-1']);
    // The editor reports "no unsaved changes" from an effect after the save renders, so wait for it.
    await waitFor(() => expect(dirty.at(-1)).toBe(false));

    const askedBefore = asked.length;
    fireEvent.click(screen.getByRole('button', { name: 'Send' }));
    await waitFor(() => expect(navigations).toHaveLength(1));
    // 1,200 people is over the default "large audience" (1,000): no dialog of ours; the server's 409 asks once.
    expect(asked.length).toBe(askedBefore + 1);
    expect(asked.at(-1)!.title).toBe('Send to about 1,250 people?');
    expect(asked.at(-1)!.message).toContain('1,610 devices');
    expect(asked.at(-1)!.tone).toBe('danger');
    expect(server.callsTo('POST /campaigns/new-1/schedule').map((call) => call.body)).toEqual([
      { sendAtUtc: null },
      { sendAtUtc: null, confirm: true },
    ]);
    // Nothing changed since the save: no second POST or PUT.
    expect(server.callsTo('POST /campaigns')).toHaveLength(1);
    expect(navigations[0]).toEqual({ to: { page: 'list' }, notice: 'Campaign is on its way.' });
  });

  it('adds a right-to-left language, counts what people see, and previews the default picture', async () => {
    const config = sampleConfig();
    config.languages = [
      { code: 'en', name: 'English' },
      { code: 'ar', name: 'العربية', direction: 'Rtl' },
      { code: 'zh', name: '中文' },
      { code: 'ur', name: 'اردو' },
    ];
    const server = standardServer()
      .on('GET /config', config)
      .on('POST /images', { key: 'campaigns/en.jpg', url: 'https://cdn.example.com/en.png', width: 1024, height: 512 });
    setup(undefined, server);

    const pick = (await screen.findByLabelText('Add language')) as HTMLSelectElement;
    expect([...pick.options].map((option) => option.textContent)).toEqual(['Choose a language…', 'العربية', '中文', 'اردو']);
    expect(screen.queryByText('Remove English')).toBeNull();

    type(screen.getByLabelText('Title'), 'Eid offer');
    type(screen.getByLabelText('Message', { selector: 'textarea' }), 'Gold at 30% off');

    type(pick, 'ar');
    fireEvent.click(screen.getByRole('button', { name: 'Add' }));
    expect(within(screen.getByRole('tablist', { name: 'Languages' })).getByRole('tab', { selected: true }).textContent).toBe('العربية');
    const title = screen.getByLabelText('Title');
    expect(title.getAttribute('dir')).toBe('rtl');
    expect(title.getAttribute('lang')).toBe('ar');
    type(title, 'عيد مبارك 👨‍👩‍👧‍👦');
    expect(document.getElementById('hpc-title-count')!.textContent).toBe('11 / 65');

    const preview = within(screen.getByTestId('preview-android'));
    expect(preview.getByText(/عيد مبارك/).closest('[dir]')!.getAttribute('dir')).toBe('rtl');

    // Urdu has no configured direction: right to left from its tag.
    type(pick, 'ur');
    fireEvent.click(screen.getByRole('button', { name: 'Add' }));
    expect(screen.getByLabelText('Title').getAttribute('dir')).toBe('rtl');
    fireEvent.click(screen.getByRole('button', { name: 'Remove اردو' }));
    expect(screen.getAllByRole('tab').filter((tab) => tab.id.startsWith('hpc-lang-')).map((tab) => tab.textContent)).toEqual([
      'English (required)',
      'العربية',
    ]);

    // English gets a picture; Arabic, without its own, previews the English one and says so.
    fireEvent.click(screen.getByRole('tab', { name: 'English (required)' }));
    const file = new File([new Uint8Array(10)], 'exact.jpg', { type: 'image/jpeg' });
    await uploadExactPicture(file);
    await screen.findByText(/Light mode picture uploaded/);
    fireEvent.click(screen.getByRole('tab', { name: 'العربية' }));
    expect(within(screen.getByTestId('preview-android')).getByRole('img').getAttribute('src')).toBe('https://cdn.example.com/en.png');
    expect(screen.getByTestId('preview-image-note').textContent).toBe(
      'العربية has no picture of its own, so people get the English picture.',
    );
  });

  it('shows problems instead of saving', async () => {
    const { server } = setup();
    await screen.findByText('About 1,200 people, 1,500 devices');
    fireEvent.click(screen.getByRole('button', { name: 'Save draft' }));
    const alert = await screen.findByRole('alert');
    expect(alert.textContent).toContain('Give the campaign a name.');
    expect(alert.textContent).toContain('Write the message in English');
    expect(server.callsTo('POST /campaigns')).toHaveLength(0);
  });

  it('loads a campaign and schedules it for a picked time in the configured time zone', async () => {
    const campaign = { ...sampleCampaign(), scheduledAtUtc: '2099-01-14T03:30:00Z', createdBy: 'Meena', scheduledBy: 'Ravi', status: 'scheduled' as const };
    const server = standardServer()
      .on('GET /campaigns/c-1', campaign)
      .on('GET /dimensions/state/options', [{ value: '33', label: 'Tamil Nadu' }])
      .on('GET /dimensions/plan/options', [
        { value: 'free', label: 'Free' },
        { value: 'silver', label: 'Silver' },
      ])
      .on('POST /campaigns/c-1/schedule', { ...campaign, status: 'scheduled' });
    const { asked, navigations } = setup('c-1', server);

    expect(((await screen.findByLabelText('Campaign name')) as HTMLInputElement).value).toBe('Pongal 2027 – Gold offer');
    expect((screen.getByLabelText('Date') as HTMLInputElement).value).toBe('2099-01-14');
    expect((screen.getByLabelText('Time') as HTMLInputElement).value).toBe('09:00');
    expect(screen.getByTestId('made-by').textContent).toBe('Created by Meena. Scheduled by Ravi.');
    expect(screen.getByRole('heading', { level: 1 }).textContent).toBe('Edit campaign');

    type(screen.getByLabelText('Time'), '22:00');
    expect(screen.getByText(/That time is in quiet hours/)).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Schedule' }));
    await waitFor(() => expect(navigations).toHaveLength(1));
    expect(asked.at(-1)!.title).toBe('Schedule this campaign?');
    // Nothing but the time changed, so no PUT; the time goes to /schedule in UTC.
    expect(server.callsTo('PUT /campaigns/c-1')).toHaveLength(0);
    expect(server.callsTo('POST /campaigns/c-1/schedule')[0]!.body).toEqual({ sendAtUtc: '2099-01-14T16:30:00Z' });
    expect(navigations[0]!.notice).toBe('Campaign scheduled.');
  });

  it('is read-only once sent, with a link to the report', async () => {
    const server = standardServer().on('GET /campaigns/c-1', { ...sampleCampaign(), status: 'sent' });
    const { navigations, dirty } = setup('c-1', server);
    await screen.findByText(/can no longer be changed/);
    expect((document.querySelector('fieldset.hpc-editor__form') as HTMLFieldSetElement).disabled).toBe(true);
    expect(screen.queryByRole('button', { name: 'Send' })).toBeNull();
    expect(dirty.every((value) => value === false)).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Report' }));
    expect(navigations[0]!.to).toEqual({ page: 'report', id: 'c-1' });
  });

  it('warns before leaving with unsaved changes, and sends a test to the editor’s own devices', async () => {
    const server = standardServer()
      .on('POST /campaigns', { ...sampleCampaign(), id: 't-1', status: 'draft' })
      .on('POST /campaigns/t-1/test', { devices: 2, sent: 2, failed: 0 });
    const { dirty } = setup(undefined, server);
    await screen.findByText('About 1,200 people, 1,500 devices');
    type(screen.getByLabelText('Campaign name'), 'Half done');
    expect(dirty.at(-1)).toBe(true);
    const event = new Event('beforeunload', { cancelable: true });
    window.dispatchEvent(event);
    expect(event.defaultPrevented).toBe(true);

    type(screen.getByLabelText('Title'), 'Hello {FirstName}');
    type(screen.getByLabelText('Message', { selector: 'textarea' }), 'Your plan renews soon');
    expect(within(screen.getByTestId('preview-android')).getByText('Hello Priya')).toBeTruthy();
    expect(screen.getByTestId('tokens-hint').textContent).toContain('{FirstName}');
    fireEvent.click(screen.getByRole('button', { name: 'Send a test to me' }));
    await screen.findByText('Test sent to 2 of your 2 devices.');
    expect(server.callsTo('POST /campaigns/t-1/test')).toHaveLength(1);
  });
});

/** Picks an exact 1024 × 512 picture in the light slot (its size is read through the mocked helper). */
async function uploadExactPicture(file: File) {
  const core = await import('@hexta/push-campaigns-core');
  vi.mocked(core.readImageSize).mockResolvedValue({ width: 1024, height: 512 });
  fireEvent.change(screen.getByTestId('file-light'), { target: { files: [file] } });
}

vi.mock('@hexta/push-campaigns-core', async (importOriginal) => {
  const original = await importOriginal<typeof import('@hexta/push-campaigns-core')>();
  return { ...original, readImageSize: vi.fn(original.readImageSize) };
});
