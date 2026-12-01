import { usePushSettings } from '../provider';

/** "Page 2 of 5" with previous and next. Nothing when everything fits on one page. */
export function Pagination({
  page,
  pageSize,
  total,
  onChange,
}: {
  page: number;
  pageSize: number;
  total: number;
  onChange: (page: number) => void;
}) {
  const settings = usePushSettings();
  const pages = Math.max(1, Math.ceil(total / Math.max(1, pageSize)));
  if (pages <= 1) return null;
  const go = (next: number) => onChange(Math.min(Math.max(1, next), pages));
  return (
    <nav className="hpc-pagination" aria-label={settings.labels.pagination}>
      <button type="button" className="hpc-btn hpc-btn--sm" disabled={page <= 1} onClick={() => go(page - 1)}>
        <span aria-hidden="true">‹</span> {settings.labels.pagePrevious}
      </button>
      <span className="hpc-pagination__where" aria-live="polite">
        {settings.text('pageOf', { page, pages })}
      </span>
      <button type="button" className="hpc-btn hpc-btn--sm" disabled={page >= pages} onClick={() => go(page + 1)}>
        {settings.labels.pageNext} <span aria-hidden="true">›</span>
      </button>
    </nav>
  );
}
