import type { AudienceCount, ConditionDraft, PushDeviceKind } from '@hexta/push-campaigns-core';
import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { useState } from 'react';
import { AudienceBuilder } from './audience-builder';
import { Cropper } from './cropper';
import { PushPreview } from './push-preview';
import { FakeServer, renderWithPush } from '../test/server';
import { sampleConfig } from '../test/fixtures';

describe('PushPreview', () => {
  const server = () => new FakeServer().on('GET /config', sampleConfig());

  it('shows the title, body and app name, Android first, and renders {FirstName} with a sample', () => {
    renderWithPush(<PushPreview title="Hi {FirstName}" body="Gold at 30% off" />, server(), { labels: { appName: 'Sharma Stores' } });
    const android = screen.getByTestId('preview-android');
    expect(android.textContent).toContain('Hi Priya');
    expect(android.textContent).toContain('Gold at 30% off');
    expect(android.textContent).toContain('Sharma Stores');
    expect(screen.getByTestId('preview-token').textContent).toBe('In the preview, {FirstName} shows as Priya.');
  });

  it('switches device and light/dark, showing the matching picture', () => {
    renderWithPush(<PushPreview title="T" body="B" imageUrl="https://cdn/light.png" imageUrlDark="https://cdn/dark.png" />, server());
    fireEvent.click(screen.getByRole('tab', { name: 'iPhone' }));
    expect(screen.getByTestId('preview-ios')).toBeTruthy();
    expect(within(screen.getByTestId('preview-ios')).getByRole('img').getAttribute('src')).toBe('https://cdn/light.png');
    fireEvent.click(screen.getByRole('button', { name: 'Dark' }));
    expect(screen.getByRole('button', { name: 'Dark' }).getAttribute('aria-pressed')).toBe('true');
    expect(within(screen.getByTestId('preview-ios')).getByRole('img').getAttribute('src')).toBe('https://cdn/dark.png');
    fireEvent.click(screen.getByRole('tab', { name: 'Browser' }));
    expect(within(screen.getByTestId('preview-browser')).getByRole('img').getAttribute('src')).toBe('https://cdn/dark.png');
  });

  it('falls back to the light picture in dark mode', () => {
    renderWithPush(<PushPreview title="T" body="B" imageUrl="https://cdn/light.png" theme="dark" />, server());
    expect(within(screen.getByTestId('preview-android')).getByRole('img').getAttribute('src')).toBe('https://cdn/light.png');
    expect(screen.getByText('Phones show the picture when the person expands the notification.')).toBeTruthy();
  });

  it('writes right-to-left text in its direction', () => {
    renderWithPush(<PushPreview title="عيد مبارك" body="خصم" dir="rtl" lang="ar" />, server());
    const text = screen.getByText('عيد مبارك').parentElement!;
    expect(text.getAttribute('dir')).toBe('rtl');
    expect(text.getAttribute('lang')).toBe('ar');
  });

  it('shows placeholders while empty and only the devices given', () => {
    renderWithPush(<PushPreview devices={['ios']} />, server());
    expect(screen.queryByRole('tab')).toBeNull();
    expect(screen.getByTestId('preview-ios').textContent).toContain('Your title');
    expect(screen.getByTestId('preview-ios').textContent).toContain('Your message');
  });
});

describe('AudienceBuilder', () => {
  function Host({ initial = [], counts }: { initial?: ConditionDraft[]; counts: (AudienceCount | null)[] }) {
    const [devices, setDevices] = useState<PushDeviceKind[]>(['android', 'ios', 'browser']);
    const [conditions, setConditions] = useState<ConditionDraft[]>(initial);
    return (
      <>
        <AudienceBuilder
          config={sampleConfig()}
          devices={devices}
          onDevicesChange={setDevices}
          conditions={conditions}
          onConditionsChange={setConditions}
          onCounted={(count) => counts.push(count)}
        />
        <output data-testid="keys">{conditions.map((condition) => `${condition.key}:${condition.op}:${condition.values.join('+')}`).join(',')}</output>
      </>
    );
  }

  it('builds conditions from the configured dimensions and counts the audience', async () => {
    const server = new FakeServer()
      .on('GET /config', sampleConfig())
      .on('POST /audience/count', { people: 12480, devices: 16224, skippedOptedOut: 499, skippedCap: 250 })
      .on('GET /dimensions/state/options', [
        { value: '29', label: 'Karnataka' },
        { value: '33', label: 'Tamil Nadu' },
      ]);
    const counts: (AudienceCount | null)[] = [];
    renderWithPush(<Host counts={counts} />, server, { locale: 'en-IN' });

    await screen.findByText('About 12,480 people, 16,224 devices');
    expect(screen.getByText('(499 opted out, 250 at the weekly limit)')).toBeTruthy();
    expect(server.callsTo('POST /audience/count')[0]!.body).toEqual({ devices: ['android', 'ios', 'browser'], conditions: [] });
    await waitFor(() => expect(counts.at(-1)?.people).toBe(12480));

    // The "add" list has every dimension except device.
    const add = screen.getByLabelText('Add a condition') as HTMLSelectElement;
    expect([...add.options].map((option) => option.value)).toEqual(['', 'state', 'plan', 'role', 'lastActive', 'language']);

    fireEvent.change(add, { target: { value: 'state' } });
    const tamilNadu = await screen.findByLabelText('Tamil Nadu');
    // An unfinished condition is not counted.
    await waitFor(() => expect(server.callsTo('POST /audience/count').every((call) => (call.body as { conditions: unknown[] }).conditions.length === 0)).toBe(true));
    fireEvent.click(tamilNadu);
    expect(screen.getByText('1 selected')).toBeTruthy();

    fireEvent.change(screen.getByLabelText('Add a condition'), { target: { value: 'lastActive' } });
    expect((screen.getByLabelText('Number of days for Last active') as HTMLInputElement).value).toBe('30');

    fireEvent.click(screen.getByLabelText('Browser'));
    await waitFor(() =>
      expect(server.callsTo('POST /audience/count').at(-1)!.body).toEqual({
        devices: ['android', 'ios'],
        conditions: [
          { key: 'state', op: 'in', values: ['33'] },
          { key: 'lastActive', op: 'withinDays', days: 30 },
        ],
      }),
    );
    expect(screen.getByTestId('keys').textContent).toBe('state:in:33,lastActive:withinDays:');

    // Removing a condition by its labelled button.
    fireEvent.click(screen.getByRole('button', { name: 'Remove condition States' }));
    expect(screen.getByTestId('keys').textContent).toBe('lastActive:withinDays:');
  });

  it('uses the configured languages for a language condition and choices for eq', async () => {
    const server = new FakeServer()
      .on('GET /config', sampleConfig())
      .on('POST /audience/count', { people: 1, devices: 1, skippedOptedOut: 0, skippedCap: 0 })
      .on('GET /dimensions/role/options', [
        { value: 'owners', label: 'Owners only' },
        { value: 'everyone', label: 'Everyone' },
      ]);
    renderWithPush(
      <Host
        counts={[]}
        initial={[
          { id: 101, key: 'language', op: 'in', values: [], days: null },
          { id: 102, key: 'role', op: 'eq', values: [], days: null },
        ]}
      />,
      server,
    );
    expect(screen.getByText('हिन्दी')).toBeTruthy();
    expect(server.calls.some((call) => call.path.startsWith('/dimensions/language'))).toBe(false);
    const owners = (await screen.findByLabelText('Owners only')) as HTMLInputElement;
    expect(owners.type).toBe('radio');
    fireEvent.click(owners);
    expect(screen.getByTestId('keys').textContent).toBe('language:in:,role:eq:owners');
  });

  it('says nobody without devices, without asking the server', async () => {
    const server = new FakeServer().on('GET /config', sampleConfig()).on('POST /audience/count', { people: 5, devices: 5, skippedOptedOut: 0, skippedCap: 0 });
    renderWithPush(<Host counts={[]} />, server);
    await screen.findByText('About 5 people, 5 devices');
    const before = server.callsTo('POST /audience/count').length;
    for (const name of ['Android', 'iPhone', 'Browser']) fireEvent.click(screen.getByLabelText(name));
    await screen.findByText('Nobody matches these conditions yet.');
    expect(screen.getByText('Pick at least one kind of device.')).toBeTruthy();
    expect(server.callsTo('POST /audience/count').length).toBe(before);
  });
});

describe('Cropper', () => {
  it('moves with the arrow keys (further with Shift), resizes with + and − and the slider, and stays inside', () => {
    const areas: { x: number; y: number; width: number; height: number }[] = [];
    renderWithPush(
      <Cropper file={new Blob(['x'])} size={{ width: 3000, height: 2000 }} aspectRatio={2} onChange={(area) => areas.push(area)} />,
      new FakeServer().on('GET /config', sampleConfig()),
    );
    const frame = screen.getByRole('group', { name: 'Crop area. Use the arrow keys to move it.' });
    expect(areas.at(-1)).toEqual({ x: 0, y: 250, width: 3000, height: 1500 });
    expect(frame.style.width).toBe('100%');

    fireEvent.keyDown(frame, { key: '-' });
    expect(Math.round(areas.at(-1)!.width)).toBe(2727);

    const slider = screen.getByLabelText('Frame size') as HTMLInputElement;
    expect(slider.min).toBe('600');
    expect(slider.max).toBe('3000');
    act(() => {
      fireEvent.change(slider, { target: { value: '1500' } });
    });
    const half = areas.at(-1)!;
    expect(half).toEqual({ x: 750, y: 625, width: 1500, height: 750 }); // around the centre

    fireEvent.keyDown(frame, { key: 'ArrowRight', shiftKey: true });
    expect(areas.at(-1)!.x).toBe(1050); // 10 % of the width
    fireEvent.keyDown(frame, { key: 'ArrowRight', shiftKey: true });
    fireEvent.keyDown(frame, { key: 'ArrowRight', shiftKey: true });
    expect(areas.at(-1)!.x).toBe(1500); // stopped at the edge
    fireEvent.keyDown(frame, { key: 'ArrowUp' });
    expect(areas.at(-1)!.y).toBe(595); // 1 %
    fireEvent.keyDown(frame, { key: '+' });
    expect(areas.at(-1)!.width).toBeCloseTo(1650);
    expect(parseFloat(frame.style.left)).toBeCloseTo((areas.at(-1)!.x / 3000) * 100);
  });
});
