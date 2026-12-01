import { useRef, type KeyboardEvent } from 'react';

export interface TabOption<T extends string = string> {
  value: T;
  label: string;
  /** Language of the label (language tabs). */
  lang?: string;
  dir?: 'ltr' | 'rtl';
}

/**
 * Segmented tabs (WAI-ARIA tablist). Arrow keys, Home and End move between tabs; only the selected tab is in the tab
 * order. Tab ids are `${idPrefix}-${value}`, so the panel can point at the selected one.
 */
export function Tabs<T extends string>({
  options,
  value,
  onChange,
  label,
  idPrefix,
  panelId,
}: {
  options: readonly TabOption<T>[];
  value: T;
  onChange: (value: T) => void;
  label: string;
  idPrefix: string;
  panelId?: string;
}) {
  const buttons = useRef<(HTMLButtonElement | null)[]>([]);

  const onKey = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    const count = options.length;
    let next = -1;
    if (event.key === 'ArrowRight') next = (index + 1) % count;
    else if (event.key === 'ArrowLeft') next = (index - 1 + count) % count;
    else if (event.key === 'Home') next = 0;
    else if (event.key === 'End') next = count - 1;
    if (next < 0) return;
    event.preventDefault();
    const option = options[next];
    if (!option) return;
    onChange(option.value);
    buttons.current[next]?.focus();
  };

  return (
    <div className="hpc-tabs" role="tablist" aria-label={label}>
      {options.map((tab, index) => (
        <button
          key={tab.value}
          ref={(element) => {
            buttons.current[index] = element;
          }}
          type="button"
          role="tab"
          id={`${idPrefix}-${tab.value}`}
          aria-controls={panelId}
          aria-selected={tab.value === value}
          tabIndex={tab.value === value ? 0 : -1}
          lang={tab.lang}
          dir={tab.dir}
          onClick={() => onChange(tab.value)}
          onKeyDown={(event) => onKey(event, index)}
        >
          {tab.label}
        </button>
      ))}
    </div>
  );
}
