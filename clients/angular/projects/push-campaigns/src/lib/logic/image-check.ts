/** Picture checks before upload, against `GET /config` → `image` (the server checks again and has the last word). */

export interface ImageFacts {
  bytes: number;
  type: string;
  width: number;
  height: number;
}

/** Types the push services show everywhere. */
export const ALLOWED_IMAGE_TYPES = ['image/jpeg', 'image/png', 'image/webp'] as const;

/** Problems that stop an upload. */
export type ImageProblem = { kind: 'notImage'; type: string } | { kind: 'tooBig'; bytes: number; maxBytes: number };

/** Advice that doesn't stop an upload: the picture isn't the recommended shape, so phones will crop it. */
export interface ShapeAdvice {
  width: number;
  height: number;
  ratio: string;
  exampleWidth: number;
  exampleHeight: number;
}

/** How far from the recommended shape a picture may be (2 %) before the advice shows. */
export const ASPECT_TOLERANCE = 0.02;

/** `"2:1"` → 2. Null when not `W:H` with positive numbers. */
export function parseAspectRatio(ratio: string | null | undefined): number | null {
  const match = /^\s*(\d+(?:\.\d+)?)\s*:\s*(\d+(?:\.\d+)?)\s*$/.exec(ratio ?? '');
  if (!match) return null;
  const width = Number(match[1]);
  const height = Number(match[2]);
  return width > 0 && height > 0 ? width / height : null;
}

/** A size for the hint: 1024 wide at the recommended shape (1024 × 512 for 2:1). */
export function exampleSize(ratio: string | null | undefined): { width: number; height: number } | null {
  const wanted = parseAspectRatio(ratio);
  return wanted === null ? null : { width: 1024, height: Math.round(1024 / wanted) };
}

/** Type and size, before the file is decoded. */
export function checkImageFile(
  file: { size: number; type: string },
  limits: { maxBytes: number },
): ImageProblem | null {
  if (!(ALLOWED_IMAGE_TYPES as readonly string[]).includes(file.type)) return { kind: 'notImage', type: file.type };
  if (limits.maxBytes > 0 && file.size > limits.maxBytes) {
    return { kind: 'tooBig', bytes: file.size, maxBytes: limits.maxBytes };
  }
  return null;
}

/** Advice when the picture is not the recommended shape (null when it is, or when no shape is configured). */
export function shapeAdvice(
  size: { width: number; height: number },
  aspectRatio: string | null | undefined,
): ShapeAdvice | null {
  const wanted = parseAspectRatio(aspectRatio);
  if (wanted === null || size.height <= 0 || size.width <= 0) return null;
  const actual = size.width / size.height;
  if (Math.abs(actual - wanted) / wanted <= ASPECT_TOLERANCE) return null;
  const example = exampleSize(aspectRatio)!;
  return {
    width: size.width,
    height: size.height,
    ratio: aspectRatio!.trim(),
    exampleWidth: example.width,
    exampleHeight: example.height,
  };
}

/** Reads a picture's pixel size in the browser (gives up after `timeoutMs`). */
export function readImageSize(file: Blob, timeoutMs = 3000): Promise<{ width: number; height: number }> {
  return new Promise((resolve, reject) => {
    const url = URL.createObjectURL(file);
    const image = new Image();
    const done = () => {
      clearTimeout(timer);
      URL.revokeObjectURL(url);
    };
    const timer = setTimeout(() => {
      done();
      reject(new Error('timeout'));
    }, timeoutMs);
    image.onload = () => {
      done();
      resolve({ width: image.naturalWidth, height: image.naturalHeight });
    };
    image.onerror = () => {
      done();
      reject(new Error('unreadable'));
    };
    image.src = url;
  });
}
