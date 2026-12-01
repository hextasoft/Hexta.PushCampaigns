/**
 * The crop frame of the picture cropper, in the picture's own pixels. The frame keeps the configured shape (2:1 for
 * notifications); the result is drawn at the target size by `cropToTarget`. No framework and no layout: a cropper
 * shows the frame as percentages of the picture, so these functions are all it needs.
 */

export interface CropArea {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface PictureSize {
  width: number;
  height: number;
}

/** The widest frame of the shape that fits in the picture. */
export function maxCropWidth(size: PictureSize, aspectRatio: number): number {
  return Math.max(1, Math.min(size.width, size.height * aspectRatio));
}

/** The smallest frame offered: a fifth of the widest, at least 32 pixels (or the widest when the picture is tiny). */
export function minCropWidth(size: PictureSize, aspectRatio: number): number {
  const widest = maxCropWidth(size, aspectRatio);
  return Math.min(widest, Math.max(32, widest / 5));
}

/** The widest frame of the shape, centred (what the cropper starts with). */
export function initialCrop(size: PictureSize, aspectRatio: number): CropArea {
  const width = maxCropWidth(size, aspectRatio);
  const height = width / aspectRatio;
  return { x: (size.width - width) / 2, y: (size.height - height) / 2, width, height };
}

/** Keeps the frame inside the picture, at the shape, within the smallest and widest sizes. */
export function clampCrop(area: CropArea, size: PictureSize, aspectRatio: number): CropArea {
  const width = Math.min(maxCropWidth(size, aspectRatio), Math.max(minCropWidth(size, aspectRatio), area.width));
  const height = width / aspectRatio;
  const x = Math.min(Math.max(0, area.x), Math.max(0, size.width - width));
  const y = Math.min(Math.max(0, area.y), Math.max(0, size.height - height));
  return { x, y, width, height };
}

/** Moves the frame by `dx`, `dy` picture pixels, stopping at the edges. */
export function moveCrop(area: CropArea, dx: number, dy: number, size: PictureSize, aspectRatio: number): CropArea {
  return clampCrop({ ...area, x: area.x + dx, y: area.y + dy }, size, aspectRatio);
}

/** Makes the frame `factor` times wider (and as much taller), around its centre. */
export function resizeCrop(area: CropArea, factor: number, size: PictureSize, aspectRatio: number): CropArea {
  const width = Math.min(maxCropWidth(size, aspectRatio), Math.max(minCropWidth(size, aspectRatio), area.width * factor));
  const height = width / aspectRatio;
  const centreX = area.x + area.width / 2;
  const centreY = area.y + area.height / 2;
  return clampCrop({ x: centreX - width / 2, y: centreY - height / 2, width, height }, size, aspectRatio);
}

/** How far one arrow key press moves the frame: 1 % of the picture's width (10 % with Shift). */
export function cropStep(size: PictureSize, large = false): number {
  return Math.max(1, Math.round(size.width / 100)) * (large ? 10 : 1);
}

/** Whole pixels, for drawing. */
export function roundCrop(area: CropArea): CropArea {
  return {
    x: Math.round(area.x),
    y: Math.round(area.y),
    width: Math.round(area.width),
    height: Math.round(area.height),
  };
}
