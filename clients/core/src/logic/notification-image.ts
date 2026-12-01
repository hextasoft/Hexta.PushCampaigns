/**
 * Picture rules for push notifications (Android "big picture": 2:1, 1024 × 512), ported from ZippDrive's
 * `notification-image.constants.ts`. The numbers come from `GET /config` → `image` (max bytes, aspect ratio), so the
 * browser and the server use the same limits; only the 1024-pixel output width is fixed here.
 */
import { ALLOWED_IMAGE_TYPES, parseAspectRatio } from './image-check';

export interface NotificationImageRules {
  targetWidth: number;
  targetHeight: number;
  /** targetWidth / targetHeight. */
  aspectRatio: number;
  maxFileSizeBytes: number;
  allowedMimeTypes: readonly string[];
}

/** Output width of every uploaded picture. */
export const NOTIFICATION_IMAGE_TARGET_WIDTH = 1024;

/** Two pictures are "the same shape" within 2 %. */
export const NOTIFICATION_IMAGE_ASPECT_TOLERANCE = 0.02;

/** JPEG qualities tried in turn until the picture fits the size limit. */
export const NOTIFICATION_IMAGE_QUALITIES = [0.92, 0.85, 0.78, 0.7, 0.6, 0.5] as const;

/** Rules from the configuration (`{ maxBytes, aspectRatio }`); 2:1 when the ratio is missing or invalid. */
export function notificationImageRules(image: { maxBytes: number; aspectRatio: string }): NotificationImageRules {
  const aspectRatio = parseAspectRatio(image.aspectRatio) ?? 2;
  return {
    targetWidth: NOTIFICATION_IMAGE_TARGET_WIDTH,
    targetHeight: Math.round(NOTIFICATION_IMAGE_TARGET_WIDTH / aspectRatio),
    aspectRatio,
    maxFileSizeBytes: image.maxBytes,
    allowedMimeTypes: ALLOWED_IMAGE_TYPES,
  };
}

/** What to do with a picked picture. */
export type ImagePlan = 'asIs' | 'scale' | 'crop';

/**
 * Exactly the target size: upload as it is. The right shape and at least as wide: scale down on a canvas. Anything
 * else: open the cropper locked to the shape.
 */
export function planImage(size: { width: number; height: number }, rules: NotificationImageRules): ImagePlan {
  if (size.width === rules.targetWidth && size.height === rules.targetHeight) return 'asIs';
  if (size.height > 0 && size.width >= rules.targetWidth) {
    const ratio = size.width / size.height;
    if (Math.abs(ratio - rules.aspectRatio) / rules.aspectRatio < NOTIFICATION_IMAGE_ASPECT_TOLERANCE) return 'scale';
  }
  return 'crop';
}

/** Null when the crop came out at the target size; otherwise the sizes, for the message. */
export function cropSizeProblem(
  size: { width: number; height: number },
  rules: NotificationImageRules,
): { width: number; height: number; targetWidth: number; targetHeight: number } | null {
  return size.width === rules.targetWidth && size.height === rules.targetHeight
    ? null
    : { ...size, targetWidth: rules.targetWidth, targetHeight: rules.targetHeight };
}

/**
 * Encodes at each quality in turn until the result fits `maxBytes`. Null when even the lowest quality is too big.
 * `encode` draws the picture and returns the encoded blob (a canvas in the browser, a fake in tests).
 */
export async function encodeUnderLimit(
  encode: (quality: number) => Promise<Blob | null>,
  maxBytes: number,
  qualities: readonly number[] = NOTIFICATION_IMAGE_QUALITIES,
): Promise<Blob | null> {
  for (const quality of qualities) {
    const blob = await encode(quality);
    if (blob && (maxBytes <= 0 || blob.size <= maxBytes)) return blob;
  }
  return null;
}

/** Draws any picture (file or blob) at the target size on a canvas and encodes it as JPEG within the size limit. */
export async function renderToTarget(source: Blob, rules: NotificationImageRules): Promise<Blob | null> {
  return drawToTarget(source, rules, null);
}

/**
 * Draws one part of a picture (picture pixels, e.g. the cropper's frame) at the target size and encodes it as JPEG
 * within the size limit. The result is always `targetWidth` × `targetHeight`, scaled up or down.
 */
export async function cropToTarget(
  source: Blob,
  area: { x: number; y: number; width: number; height: number },
  rules: NotificationImageRules,
): Promise<Blob | null> {
  return drawToTarget(source, rules, area);
}

async function drawToTarget(
  source: Blob,
  rules: NotificationImageRules,
  area: { x: number; y: number; width: number; height: number } | null,
): Promise<Blob | null> {
  const image = await loadImage(source);
  const canvas = document.createElement('canvas');
  canvas.width = rules.targetWidth;
  canvas.height = rules.targetHeight;
  const context = canvas.getContext('2d');
  if (!context) throw new Error('Canvas unavailable');
  // JPEG has no transparency: paint white first so transparent PNGs don't turn black.
  context.fillStyle = '#ffffff';
  context.fillRect(0, 0, canvas.width, canvas.height);
  context.imageSmoothingQuality = 'high';
  if (area) {
    context.drawImage(image, area.x, area.y, area.width, area.height, 0, 0, rules.targetWidth, rules.targetHeight);
  } else {
    context.drawImage(image, 0, 0, rules.targetWidth, rules.targetHeight);
  }
  return encodeUnderLimit(
    (quality) => new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/jpeg', quality)),
    rules.maxFileSizeBytes,
  );
}

function loadImage(source: Blob): Promise<HTMLImageElement> {
  return new Promise((resolve, reject) => {
    const url = URL.createObjectURL(source);
    const image = new Image();
    image.onload = () => {
      URL.revokeObjectURL(url);
      resolve(image);
    };
    image.onerror = () => {
      URL.revokeObjectURL(url);
      reject(new Error('Failed to load image'));
    };
    image.src = url;
  });
}
