import { clampCrop, cropStep, initialCrop, maxCropWidth, minCropWidth, moveCrop, resizeCrop, roundCrop } from './crop';

describe('crop frame', () => {
  const photo = { width: 3000, height: 2000 };

  it('starts with the widest 2:1 frame, centred', () => {
    expect(initialCrop(photo, 2)).toEqual({ x: 0, y: 250, width: 3000, height: 1500 });
    expect(initialCrop({ width: 800, height: 1200 }, 2)).toEqual({ x: 0, y: 400, width: 800, height: 400 });
    expect(maxCropWidth({ width: 1000, height: 300 }, 2)).toBe(600);
  });

  it('moves within the picture', () => {
    const start = { x: 0, y: 0, width: 1000, height: 500 };
    expect(moveCrop(start, 100, 50, photo, 2)).toEqual({ x: 100, y: 50, width: 1000, height: 500 });
    expect(moveCrop(start, -100, 5000, photo, 2)).toEqual({ x: 0, y: 1500, width: 1000, height: 500 });
    expect(moveCrop(start, 9999, 0, photo, 2).x).toBe(2000);
  });

  it('resizes around its centre, keeping the shape and the limits', () => {
    const start = { x: 1000, y: 500, width: 1000, height: 500 };
    expect(resizeCrop(start, 1.2, photo, 2)).toEqual({ x: 900, y: 450, width: 1200, height: 600 });
    expect(resizeCrop(start, 100, photo, 2).width).toBe(3000);
    expect(resizeCrop(start, 0.01, photo, 2).width).toBe(minCropWidth(photo, 2));
    expect(minCropWidth({ width: 20, height: 10 }, 2)).toBe(20);
  });

  it('clamps any frame back into shape', () => {
    expect(clampCrop({ x: -10, y: -10, width: 5000, height: 1 }, photo, 2)).toEqual({ x: 0, y: 0, width: 3000, height: 1500 });
  });

  it('steps 1 % of the width per arrow key, 10 % with Shift', () => {
    expect(cropStep(photo)).toBe(30);
    expect(cropStep(photo, true)).toBe(300);
    expect(cropStep({ width: 50, height: 50 })).toBe(1);
    expect(roundCrop({ x: 0.4, y: 1.6, width: 10.5, height: 5.2 })).toEqual({ x: 0, y: 2, width: 11, height: 5 });
  });
});
