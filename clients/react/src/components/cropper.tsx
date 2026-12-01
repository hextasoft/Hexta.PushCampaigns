import {
  cropStep,
  initialCrop,
  maxCropWidth,
  minCropWidth,
  moveCrop,
  resizeCrop,
  type CropArea,
  type PictureSize,
} from '@hexta/push-campaigns-core';
import { useEffect, useId, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import { usePushSettings } from '../provider';

/**
 * A small cropper with a frame locked to one shape: drag the frame or move it with the arrow keys (Shift moves
 * further), make it bigger or smaller with + and − or the size slider. The frame is kept in the picture's own pixels
 * and drawn as percentages, so nothing depends on the layout.
 */
export function Cropper({
  file,
  size,
  aspectRatio,
  onChange,
  description,
}: {
  file: Blob;
  /** The picture's pixel size. */
  size: PictureSize;
  /** Width / height, e.g. 2. */
  aspectRatio: number;
  /** The frame, in picture pixels, whenever it changes (and once at the start). */
  onChange: (area: CropArea) => void;
  /** Id of the text that explains the cropper. */
  description?: string;
}) {
  const settings = usePushSettings();
  const labels = settings.labels;
  const id = useId();
  const [area, setArea] = useState<CropArea>(() => initialCrop(size, aspectRatio));
  const [source, setSource] = useState<string | null>(null);
  const stageRef = useRef<HTMLDivElement>(null);
  const drag = useRef<{ pointer: number; startX: number; startY: number; area: CropArea } | null>(null);
  const changeRef = useRef(onChange);
  changeRef.current = onChange;

  useEffect(() => {
    const url = URL.createObjectURL(file);
    setSource(url);
    return () => URL.revokeObjectURL(url);
  }, [file]);

  useEffect(() => {
    setArea(initialCrop(size, aspectRatio));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [size.width, size.height, aspectRatio, file]);

  useEffect(() => {
    changeRef.current(area);
  }, [area]);

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    const step = cropStep(size, event.shiftKey);
    let next: CropArea | null = null;
    if (event.key === 'ArrowLeft') next = moveCrop(area, -step, 0, size, aspectRatio);
    else if (event.key === 'ArrowRight') next = moveCrop(area, step, 0, size, aspectRatio);
    else if (event.key === 'ArrowUp') next = moveCrop(area, 0, -step, size, aspectRatio);
    else if (event.key === 'ArrowDown') next = moveCrop(area, 0, step, size, aspectRatio);
    else if (event.key === '+' || event.key === '=') next = resizeCrop(area, 1.1, size, aspectRatio);
    else if (event.key === '-' || event.key === '_') next = resizeCrop(area, 1 / 1.1, size, aspectRatio);
    if (!next) return;
    event.preventDefault();
    setArea(next);
  };

  /** Picture pixels per screen pixel. */
  const scale = () => {
    const width = stageRef.current?.getBoundingClientRect().width ?? 0;
    return width > 0 ? size.width / width : 1;
  };

  const onPointerDown = (event: PointerEvent<HTMLDivElement>) => {
    if (event.button !== 0) return;
    event.currentTarget.setPointerCapture?.(event.pointerId);
    drag.current = { pointer: event.pointerId, startX: event.clientX, startY: event.clientY, area };
  };
  const onPointerMove = (event: PointerEvent<HTMLDivElement>) => {
    const current = drag.current;
    if (!current || current.pointer !== event.pointerId) return;
    const factor = scale();
    setArea(
      moveCrop(current.area, (event.clientX - current.startX) * factor, (event.clientY - current.startY) * factor, size, aspectRatio),
    );
  };
  const onPointerUp = (event: PointerEvent<HTMLDivElement>) => {
    if (drag.current?.pointer === event.pointerId) drag.current = null;
  };

  const widest = maxCropWidth(size, aspectRatio);
  const smallest = minCropWidth(size, aspectRatio);
  const percent = (value: number, of: number) => `${(value / of) * 100}%`;

  return (
    <div className="hpc-cropper">
      <div className="hpc-cropper__stage" ref={stageRef} style={{ aspectRatio: `${size.width} / ${size.height}` }}>
        {source && <img src={source} alt={labels.imageAlt} className="hpc-cropper__image" draggable={false} />}
        <div
          className="hpc-cropper__frame"
          role="group"
          tabIndex={0}
          aria-label={labels.cropFrame}
          aria-describedby={description}
          aria-keyshortcuts="ArrowLeft ArrowRight ArrowUp ArrowDown Shift+ArrowLeft + -"
          data-testid="crop-frame"
          style={{
            left: percent(area.x, size.width),
            top: percent(area.y, size.height),
            width: percent(area.width, size.width),
            height: percent(area.height, size.height),
          }}
          onKeyDown={onKeyDown}
          onPointerDown={onPointerDown}
          onPointerMove={onPointerMove}
          onPointerUp={onPointerUp}
          onPointerCancel={onPointerUp}
        />
      </div>
      {widest > smallest && (
        <div className="hpc-cropper__size">
          <label className="hpc-label" htmlFor={`${id}-size`}>
            {labels.cropSize}
          </label>
          <input
            id={`${id}-size`}
            type="range"
            min={Math.round(smallest)}
            max={Math.round(widest)}
            step={1}
            value={Math.round(area.width)}
            onChange={(event) => setArea(resizeCrop(area, Number(event.target.value) / area.width, size, aspectRatio))}
          />
        </div>
      )}
    </div>
  );
}
