import * as core from '@hexta/push-campaigns-core';
import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { useState } from 'react';
import { ImagePicker, type PushImageTheme, type PushPicture } from './image-picker';
import { FakeServer, Reply, renderWithPush } from '../test/server';
import { sampleConfig } from '../test/fixtures';

vi.mock('@hexta/push-campaigns-core', async (importOriginal) => {
  const original = await importOriginal<typeof import('@hexta/push-campaigns-core')>();
  return { ...original, readImageSize: vi.fn(), renderToTarget: vi.fn(), cropToTarget: vi.fn() };
});

const file = (type: string, bytes = 1000) => new File([new Uint8Array(bytes)], `offer.${type.split('/')[1]}`, { type });
const jpeg = (bytes: number) => new Blob([new Uint8Array(bytes)], { type: 'image/jpeg' });

/** The picker with its pictures kept in state, as the editor does; every change is recorded. */
function Host({ changes, initial }: { changes: [PushImageTheme, PushPicture | null][]; initial?: { light?: string; dark?: string; alt?: string } }) {
  const [light, setLight] = useState<string | null>(initial?.light ?? null);
  const [dark, setDark] = useState<string | null>(initial?.dark ?? null);
  return (
    <ImagePicker
      imageUrl={light}
      imageUrlDark={dark}
      alt={initial?.alt}
      limits={{ maxBytes: 1048576, aspectRatio: '2:1' }}
      onChange={(theme, picture) => {
        changes.push([theme, picture]);
        (theme === 'light' ? setLight : setDark)(picture?.url ?? null);
      }}
    />
  );
}

function setup(server = new FakeServer().on('GET /config', sampleConfig()), initial?: { light?: string; dark?: string; alt?: string }) {
  const changes: [PushImageTheme, PushPicture | null][] = [];
  const rendered = renderWithPush(<Host changes={changes} initial={initial} />, server);
  return { ...rendered, changes };
}

/** Clicks "Upload cropped picture" once the cropper has reported its frame. */
async function uploadWhenReady() {
  const upload = screen.getByRole('button', { name: 'Upload cropped picture' }) as HTMLButtonElement;
  await waitFor(() => expect(upload.disabled).toBe(false));
  fireEvent.click(upload);
}

function pick(theme: PushImageTheme, chosen: File) {
  fireEvent.change(screen.getByTestId(`file-${theme}`), { target: { files: [chosen] } });
}

describe('ImagePicker', () => {
  beforeEach(() => {
    vi.mocked(core.readImageSize).mockResolvedValue({ width: 1024, height: 512 });
    vi.mocked(core.renderToTarget).mockResolvedValue(jpeg(500));
    vi.mocked(core.cropToTarget).mockResolvedValue(jpeg(800));
  });
  afterEach(() => vi.clearAllMocks());

  it('has light and dark slots, the dark one optional, and explains the sizes', () => {
    setup();
    expect(screen.getByTestId('slot-light').textContent).toContain('Light mode');
    expect(screen.getByTestId('slot-dark').textContent).toContain('Dark mode (optional)');
    expect(screen.getByText(/A 1024 × 512 picture is used as it is/)).toBeTruthy();
    expect(screen.getByTestId('file-light').getAttribute('accept')).toBe('image/jpeg,image/png,image/webp');
    expect(screen.getByRole('button', { name: 'Choose Light mode picture' })).toBeTruthy();
  });

  it('uploads an exact 1024 × 512 picture as it is', async () => {
    const server = new FakeServer()
      .on('GET /config', sampleConfig())
      .on('POST /images', { key: 'campaigns/2026/12/l.png', url: 'https://cdn.example.com/light.png', warnings: ['The picture is not 2:1.'] });
    const { changes } = setup(server);
    const original = file('image/png');
    pick('light', original);
    await screen.findByText(/The picture is not 2:1\./);
    const form = server.callsTo('POST /images')[0]!.body as FormData;
    expect((form.get('file') as File).name).toBe(original.name);
    expect(form.get('theme')).toBe('light');
    expect(changes).toEqual([['light', { key: 'campaigns/2026/12/l.png', url: 'https://cdn.example.com/light.png' }]]);
    expect(core.renderToTarget).not.toHaveBeenCalled();
    expect(screen.getByTestId('thumb-light').getAttribute('src')).toBe('https://cdn.example.com/light.png');
  });

  it('scales a larger 2:1 picture on a canvas, into the dark slot', async () => {
    vi.mocked(core.readImageSize).mockResolvedValue({ width: 2048, height: 1024 });
    const server = new FakeServer().on('GET /config', sampleConfig()).on('POST /images', { key: 'd.jpg', url: 'https://cdn.example.com/dark.jpg' });
    const { changes } = setup(server);
    pick('dark', file('image/jpeg'));
    await waitFor(() => expect(changes).toHaveLength(1));
    expect(((server.callsTo('POST /images')[0]!.body as FormData).get('file') as File).name).toBe('push-dark.jpg');
    expect(core.renderToTarget).toHaveBeenCalledTimes(1);
    expect(changes).toEqual([['dark', { key: 'd.jpg', url: 'https://cdn.example.com/dark.jpg' }]]);
  });

  it('opens the cropper for other shapes, and uploads the 1024 × 512 crop of the frame', async () => {
    vi.mocked(core.readImageSize).mockResolvedValue({ width: 1000, height: 1000 });
    const server = new FakeServer().on('GET /config', sampleConfig()).on('POST /images', { key: 'c.jpg', url: 'https://cdn.example.com/crop.jpg' });
    const { changes } = setup(server);
    pick('light', file('image/webp'));
    const cropper = await screen.findByTestId('cropper');
    expect(cropper.textContent).toContain('Crop the Light mode picture to 1024 × 512 (2:1)');
    expect(cropper.textContent).toContain('Original 1000 × 1000');
    expect(server.callsTo('POST /images')).toHaveLength(0);
    expect(screen.getByRole('button', { name: 'Choose Light mode picture' }).hasAttribute('disabled')).toBe(true);

    // Wait until the cropper has reported its starting frame (centred: y 250), or a key press can be lost on a slow
    // machine. Then move the frame down with the keyboard: 10 pixels per press (1 % of 1000).
    const upload = screen.getByRole('button', { name: 'Upload cropped picture' }) as HTMLButtonElement;
    await waitFor(() => expect(upload.disabled).toBe(false));
    const frame = screen.getByRole('group', { name: 'Crop area. Use the arrow keys to move it.' });
    fireEvent.keyDown(frame, { key: 'ArrowDown' });
    await uploadWhenReady();
    await waitFor(() => expect(changes).toHaveLength(1));
    const [, area] = vi.mocked(core.cropToTarget).mock.calls[0]!;
    expect(area).toEqual({ x: 0, y: 260, width: 1000, height: 500 });
    expect(changes).toEqual([['light', { key: 'c.jpg', url: 'https://cdn.example.com/crop.jpg' }]]);
    expect(screen.queryByTestId('cropper')).toBeNull();
  });

  it('says when even the lowest quality is too big, and cancels the crop', async () => {
    vi.mocked(core.readImageSize).mockResolvedValue({ width: 300, height: 400 });
    vi.mocked(core.cropToTarget).mockResolvedValue(null);
    setup();
    pick('light', file('image/png'));
    await screen.findByTestId('cropper');
    await uploadWhenReady();
    expect((await screen.findByRole('alert')).textContent).toBe('Even at lower quality this picture is over 1 MB. Try a simpler picture.');
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByTestId('cropper')).toBeNull();
  });

  it('refuses other types and big files before uploading', async () => {
    const server = new FakeServer().on('GET /config', sampleConfig());
    setup(server);
    pick('light', file('image/gif'));
    expect((await screen.findByRole('alert')).textContent).toBe('Choose a JPG, PNG or WebP picture.');
    pick('light', file('image/png', 2 * 1048576));
    await waitFor(() => expect(screen.getByRole('alert').textContent).toContain('The limit is 1 MB'));
    expect(server.callsTo('POST /images')).toHaveLength(0);
  });

  it('says when a picture cannot be read', async () => {
    vi.mocked(core.readImageSize).mockRejectedValue(new Error('unreadable'));
    setup();
    pick('light', file('image/png'));
    expect((await screen.findByRole('alert')).textContent).toBe('That picture could not be read. Try another file.');
  });

  it('shows the server’s refusal clearly', async () => {
    const server = new FakeServer()
      .on('GET /config', sampleConfig())
      .on('POST /images', new Reply(400, { title: 'One or more validation errors occurred.', status: 400, errors: { file: ['The picture is larger than 1 MB.'] } }));
    const { changes } = setup(server);
    pick('light', file('image/png'));
    expect((await screen.findByRole('alert')).textContent).toBe('The server did not accept this picture: The picture is larger than 1 MB.');
    expect(changes).toEqual([]);
  });

  it('shows each picture with alt text and removes it', () => {
    const { changes } = setup(undefined, { light: 'https://cdn.example.com/l.png', dark: 'https://cdn.example.com/d.png', alt: 'Picture for தமிழ்' });
    expect(screen.getByTestId('thumb-dark').getAttribute('alt')).toBe('Picture for தமிழ் (Dark mode (optional))');
    fireEvent.click(screen.getByRole('button', { name: 'Remove Dark mode (optional) picture' }));
    expect(changes).toEqual([['dark', null]]);
    expect(screen.queryByTestId('thumb-dark')).toBeNull();
    expect(screen.getByTestId('thumb-light')).toBeTruthy();
  });

  it('uses a picture by its web address, without a key or an upload', () => {
    const server = new FakeServer().on('GET /config', sampleConfig());
    const { changes } = setup(server);
    const field = screen.getByRole('textbox', { name: 'Light mode picture web address' }) as HTMLInputElement;
    fireEvent.change(field, { target: { value: ' https://minio.example.com/push/a.png?X-Amz-Signature=ab%2Fc ' } });
    fireEvent.click(within(screen.getByTestId('slot-light')).getByRole('button', { name: 'Use address' }));
    expect(changes).toEqual([['light', { key: null, url: 'https://minio.example.com/push/a.png?X-Amz-Signature=ab%2Fc' }]]);
    expect(field.value).toBe('');
    expect(server.callsTo('POST /images')).toHaveLength(0);

    fireEvent.error(screen.getByTestId('thumb-light'));
    expect(screen.getByText(/This picture could not be loaded/)).toBeTruthy();
  });

  it('takes a typed address when the field is left or Enter is pressed, and refuses one that is not https', () => {
    const { changes } = setup();
    const field = screen.getByRole('textbox', { name: 'Dark mode (optional) picture web address' }) as HTMLInputElement;
    fireEvent.change(field, { target: { value: 'http://cdn.example.com/d.png' } });
    fireEvent.keyDown(field, { key: 'Enter' });
    expect(changes).toEqual([]);
    expect(field.getAttribute('aria-invalid')).toBe('true');
    expect(screen.getByRole('alert').textContent).toContain('starting with https://');

    fireEvent.change(field, { target: { value: 'https://cdn.example.com/d.png' } });
    fireEvent.blur(field);
    expect(changes).toEqual([['dark', { key: null, url: 'https://cdn.example.com/d.png' }]]);
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('offers only the web address when the server has no picture store', () => {
    renderWithPush(
      <ImagePicker limits={{ maxBytes: 1048576, aspectRatio: '2:1', upload: false }} onChange={() => {}} />,
      new FakeServer().on('GET /config', sampleConfig()),
    );
    expect(screen.queryByRole('button', { name: 'Choose Light mode picture' })).toBeNull();
    expect(screen.queryByTestId('file-light')).toBeNull();
    expect(screen.getByRole('textbox', { name: 'Light mode picture web address' })).toBeTruthy();
  });
});
