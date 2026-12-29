import {
  checkImageFile,
  cropToTarget,
  isHttpsUrl,
  notificationImageRules,
  planImage,
  problemMessages,
  readImageSize,
  renderToTarget,
  roundCrop,
  type CropArea,
} from '@hexta/push-campaigns-core';
import { useId, useMemo, useRef, useState } from 'react';
import { usePushCampaigns } from '../provider';
import { Cropper } from './cropper';

export type PushImageTheme = 'light' | 'dark';

/**
 * A picture: an uploaded one has the store's key (what the campaign keeps) and its address (for the preview); one given
 * by its web address has no key.
 */
export interface PushPicture {
  key: string | null;
  url: string;
}

export interface ImagePickerProps {
  imageUrl?: string | null;
  imageUrlDark?: string | null;
  /** `GET /config` → `image`. */
  limits: { maxBytes: number; aspectRatio: string; /** False: no picture store, so only web addresses. */ upload?: boolean };
  disabled?: boolean;
  /** Describes the picture for screen readers (e.g. "Picture for தமிழ்"). */
  alt?: string | null;
  /** A picture was uploaded or given by its web address for a mode, or removed (null). */
  onChange: (theme: PushImageTheme, picture: PushPicture | null) => void;
}

const THEMES: PushImageTheme[] = ['light', 'dark'];

/**
 * Light and dark pictures for one language, with the same rules as the Angular picker:
 * - type and size are checked against the configuration first;
 * - a picture of exactly the target size (1024 × 512 for 2:1) is uploaded as it is;
 * - a larger picture of the right shape is scaled down on a canvas;
 * - anything else opens the cropper locked to the shape; the result is drawn 1024 wide;
 * - scaled and cropped pictures are JPEG, the quality stepped down until they fit the size limit;
 * - uploads go to `POST /images` with the theme; a refusal is shown in the server's words, warnings with the notice.
 * Or a picture that is already online is used by its https address (any storage or CDN); nothing is uploaded then, and it
 * is the only way when the server has no picture store (`limits.upload` false).
 * The dark picture is optional: phones in dark mode fall back to the light one.
 */
export function ImagePicker({ imageUrl = null, imageUrlDark = null, limits, disabled = false, alt = null, onChange }: ImagePickerProps) {
  const { settings, client } = usePushCampaigns();
  const labels = settings.labels;
  const id = useId();
  const rules = useMemo(() => notificationImageRules(limits), [limits]);
  const ratio = limits.aspectRatio || '2:1';
  const fileInputs = useRef<Record<PushImageTheme, HTMLInputElement | null>>({ light: null, dark: null });

  const [uploading, setUploading] = useState<PushImageTheme | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [crop, setCrop] = useState<{ theme: PushImageTheme; file: File; size: { width: number; height: number } } | null>(null);
  const [cropArea, setCropArea] = useState<CropArea | null>(null);
  const [cropError, setCropError] = useState<string | null>(null);
  const [typed, setTyped] = useState<Record<PushImageTheme, string>>({ light: '', dark: '' });
  const [invalid, setInvalid] = useState<PushImageTheme | null>(null);
  /** The address that did not load, per mode. */
  const [broken, setBroken] = useState<Record<PushImageTheme, string | null>>({ light: null, dark: null });
  const canUpload = limits.upload !== false;

  const slotName = (theme: PushImageTheme) => (theme === 'light' ? labels.imageLight : labels.imageDark);
  const urlFor = (theme: PushImageTheme) => (theme === 'light' ? imageUrl : imageUrlDark);
  const asFile = (blob: Blob, theme: PushImageTheme) => new File([blob], `push-${theme}.jpg`, { type: blob.type || 'image/jpeg' });

  /** Uses the typed web address (on Enter, the button, or leaving the field, so a typed address is never lost). */
  const applyAddress = (theme: PushImageTheme) => {
    const address = typed[theme].trim();
    if (!address) {
      if (invalid === theme) {
        setInvalid(null);
        setError(null);
      }
      return;
    }
    setNotice(null);
    if (!isHttpsUrl(address)) {
      setInvalid(theme);
      setError(labels.imageAddressInvalid);
      return;
    }
    setInvalid(null);
    setError(null);
    setTyped((all) => ({ ...all, [theme]: '' }));
    onChange(theme, { key: null, url: address });
    setNotice(settings.text('imageAddressUsed', { slot: slotName(theme) }));
  };

  const upload = async (theme: PushImageTheme, file: File): Promise<boolean> => {
    setUploading(theme);
    try {
      const result = await client.uploadImage(file, theme);
      onChange(theme, { key: result.key ?? null, url: result.url });
      const uploaded = settings.text('imageUploaded', {
        slot: slotName(theme),
        width: result.width ?? rules.targetWidth,
        height: result.height ?? rules.targetHeight,
      });
      setNotice([uploaded, ...(result.warnings ?? [])].join(' '));
      return true;
    } catch (failure) {
      const messages = problemMessages(failure);
      setError(messages.length ? settings.text('imageRefused', { reason: messages.join(' ') }) : labels.imageUploadFailed);
      return false;
    } finally {
      setUploading(null);
    }
  };

  const cancelCrop = () => {
    setCrop(null);
    setCropArea(null);
    setCropError(null);
  };

  /** Checks a picked file and uploads it, scales it, or opens the cropper. */
  const choose = async (theme: PushImageTheme, file: File) => {
    setInvalid(null);
    setError(null);
    setNotice(null);
    const problem = checkImageFile(file, limits);
    if (problem) {
      setError(
        problem.kind === 'notImage'
          ? labels.imageNotImage
          : settings.text('imageTooBig', { size: settings.bytes(problem.bytes), max: settings.bytes(problem.maxBytes) }),
      );
      return;
    }
    let size: { width: number; height: number };
    try {
      size = await readImageSize(file);
    } catch {
      setError(labels.imageUnreadable);
      return;
    }
    const plan = planImage(size, rules);
    if (plan === 'asIs') {
      await upload(theme, file);
      return;
    }
    if (plan === 'scale') {
      try {
        const scaled = await renderToTarget(file, rules);
        if (scaled) {
          await upload(theme, asFile(scaled, theme));
          return;
        }
      } catch {
        // Fall through to the cropper, as the original does.
      }
    }
    setCropError(null);
    setCropArea(null);
    setCrop({ theme, file, size });
  };

  const uploadCropped = async () => {
    if (!crop || !cropArea) {
      setCropError(labels.cropWait);
      return;
    }
    let output: Blob | null;
    try {
      output = await cropToTarget(crop.file, roundCrop(cropArea), rules);
    } catch {
      setError(labels.cropFailed);
      cancelCrop();
      return;
    }
    if (!output) {
      setCropError(settings.text('imageStillTooBig', { max: settings.bytes(rules.maxFileSizeBytes) }));
      return;
    }
    if (await upload(crop.theme, asFile(output, crop.theme))) cancelCrop();
  };

  const clear = (theme: PushImageTheme) => {
    if (crop?.theme === theme) cancelCrop();
    setInvalid(null);
    setError(null);
    setNotice(null);
    onChange(theme, null);
  };

  const cropTitle = crop
    ? settings.text('cropTitle', { slot: slotName(crop.theme), width: rules.targetWidth, height: rules.targetHeight, ratio })
    : '';

  return (
    <div className="hpc hpc-picker" role="group" aria-labelledby={`${id}-label`}>
      <span className="hpc-label" id={`${id}-label`}>
        {labels.imageLabel}
      </span>
      <span className="hpc-hint" id={`${id}-hint`}>
        {settings.text('imageHint', {
          size: settings.bytes(limits.maxBytes),
          ratio,
          exampleWidth: rules.targetWidth,
          exampleHeight: rules.targetHeight,
        })}
      </span>
      {canUpload && (
        <span className="hpc-hint">
          {settings.text('imageAutoNote', { width: rules.targetWidth, height: rules.targetHeight, ratio })}
        </span>
      )}
      <span className="hpc-hint" id={`${id}-address-hint`}>
        {labels.imageAddressHint}
      </span>

      <div className="hpc-picker__grid">
        {THEMES.map((theme) => {
          const url = urlFor(theme);
          return (
            <div key={theme} className="hpc-picker__slot" data-testid={`slot-${theme}`}>
              <span className="hpc-picker__slot-label">{slotName(theme)}</span>
              {theme === 'dark' && <span className="hpc-hint">{labels.imageDarkHint}</span>}
              {url && crop?.theme !== theme && (
                <img
                  className={`hpc-picker__thumb${theme === 'dark' ? ' hpc-picker__thumb--dark' : ''}`}
                  src={url}
                  alt={`${alt || labels.imageAlt} (${slotName(theme)})`}
                  data-testid={`thumb-${theme}`}
                  onError={() => setBroken((all) => ({ ...all, [theme]: url }))}
                  onLoad={() => setBroken((all) => ({ ...all, [theme]: null }))}
                />
              )}
              {url && broken[theme] === url && (
                <span className="hpc-error" role="status">
                  {labels.imageNotLoaded}
                </span>
              )}
              <div className="hpc-picker__row">
                {canUpload && (
                  <>
                    <input
                      ref={(element) => {
                        fileInputs.current[theme] = element;
                      }}
                      className="hpc-sr-only"
                      type="file"
                      name={`${id}-${theme}`}
                      accept={rules.allowedMimeTypes.join(',')}
                      tabIndex={-1}
                      aria-hidden="true"
                      data-testid={`file-${theme}`}
                      onChange={(event) => {
                        const file = event.target.files?.[0];
                        event.target.value = '';
                        if (file) void choose(theme, file);
                      }}
                    />
                    <button
                      type="button"
                      className="hpc-btn hpc-btn--sm"
                      disabled={disabled || uploading !== null || crop?.theme === theme}
                      aria-label={settings.text('imageChooseSlot', { slot: slotName(theme) })}
                      aria-describedby={`${id}-hint`}
                      aria-busy={uploading === theme || undefined}
                      onClick={() => fileInputs.current[theme]?.click()}
                    >
                      {uploading === theme ? labels.imageUploading : url ? labels.imageReplace : labels.imageChoose}
                    </button>
                  </>
                )}
                {url && uploading !== theme && (
                  <button type="button" className="hpc-btn hpc-btn--sm hpc-btn--ghost" disabled={disabled} onClick={() => clear(theme)}>
                    {settings.text('imageRemoveSlot', { slot: slotName(theme) })}
                  </button>
                )}
              </div>
              <div className="hpc-picker__address">
                <input
                  className="hpc-input"
                  type="url"
                  inputMode="url"
                  autoComplete="off"
                  aria-label={settings.text('imageAddressSlot', { slot: slotName(theme) })}
                  aria-describedby={`${id}-address-hint`}
                  aria-invalid={invalid === theme || undefined}
                  placeholder={labels.imageAddressPlaceholder}
                  disabled={disabled || uploading !== null || crop?.theme === theme}
                  value={typed[theme]}
                  onChange={(event) => {
                    const value = event.target.value;
                    setTyped((all) => ({ ...all, [theme]: value }));
                  }}
                  onBlur={() => applyAddress(theme)}
                  onKeyDown={(event) => {
                    if (event.key !== 'Enter') return;
                    event.preventDefault();
                    applyAddress(theme);
                  }}
                />
                <button
                  type="button"
                  className="hpc-btn hpc-btn--sm"
                  disabled={disabled || uploading !== null || crop?.theme === theme || !typed[theme].trim()}
                  onClick={() => applyAddress(theme)}
                >
                  {labels.imageAddressUse}
                </button>
              </div>
            </div>
          );
        })}
      </div>

      {crop && (
        <div className="hpc-picker__cropper" data-testid="cropper" role="region" aria-label={cropTitle}>
          <div className="hpc-picker__cropper-head">
            <span>
              {cropTitle}
              <span className="hpc-hint"> · {settings.text('cropSource', crop.size)}</span>
            </span>
            <button type="button" className="hpc-btn hpc-btn--sm" disabled={uploading !== null} onClick={cancelCrop}>
              {labels.cancel}
            </button>
          </div>
          <Cropper
            file={crop.file}
            size={crop.size}
            aspectRatio={rules.aspectRatio}
            onChange={setCropArea}
            description={`${id}-crop-help`}
          />
          <p className="hpc-hint" id={`${id}-crop-help`}>
            {settings.text('cropHelp', { width: rules.targetWidth, height: rules.targetHeight })}
          </p>
          {cropError ? (
            <p className="hpc-error" role="alert">
              {cropError}
            </p>
          ) : (
            <p className="hpc-hint" role="status">
              {settings.text('cropReady', { width: rules.targetWidth, height: rules.targetHeight })}
            </p>
          )}
          <div className="hpc-picker__row">
            <button
              type="button"
              className="hpc-btn hpc-btn--primary hpc-btn--sm"
              disabled={!cropArea || uploading !== null}
              onClick={() => void uploadCropped()}
            >
              {uploading ? labels.imageUploading : labels.cropUpload}
            </button>
          </div>
        </div>
      )}

      {error && (
        <p className="hpc-error" role="alert">
          {error}
        </p>
      )}
      {notice && (
        <p className="hpc-hint" role="status">
          {notice}
        </p>
      )}
    </div>
  );
}
