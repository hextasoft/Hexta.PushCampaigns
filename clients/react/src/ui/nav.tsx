import type { MouseEvent, ReactNode } from 'react';

/** A place in the campaign pages. The pages never import a router: they ask the product to go there. */
export type PushRoute =
  | { page: 'list' }
  | { page: 'new' }
  | { page: 'edit'; id: string }
  | { page: 'report'; id: string };

export interface PushNavigateOptions {
  /** A message for the list to show once (for example "Campaign scheduled."), as `notice` on `<CampaignList>`. */
  notice?: string;
}

/** How the pages move between each other. */
export interface PushNavigationProps {
  /** Go to another page, e.g. with React Router: `(to, options) => navigate(base + pushRoutePath(to), { state: options })`. */
  onNavigate: (to: PushRoute, options?: PushNavigateOptions) => void;
  /**
   * The address of a page, e.g. `(to) => '/admin/campaigns/' + pushRoutePath(to)`. With it the pages draw real links
   * (open in a new tab, copy address); without it they draw buttons.
   */
  hrefFor?: (to: PushRoute) => string;
}

/**
 * The path of a page relative to where the product mounts them, matching the Angular library's routes: `''` list,
 * `new`, `:id` editor, `:id/results` report.
 */
export function pushRoutePath(to: PushRoute): string {
  switch (to.page) {
    case 'list':
      return '';
    case 'new':
      return 'new';
    case 'edit':
      return encodeURIComponent(to.id);
    case 'report':
      return `${encodeURIComponent(to.id)}/results`;
  }
}

/** A link to another page: an `<a href>` when the product gives addresses, else a button. */
export function NavLink({
  to,
  navigation,
  className,
  children,
  ariaLabel,
}: {
  to: PushRoute;
  navigation: PushNavigationProps;
  className?: string;
  children: ReactNode;
  ariaLabel?: string;
}) {
  const href = navigation.hrefFor?.(to);
  if (href !== undefined) {
    const onClick = (event: MouseEvent<HTMLAnchorElement>) => {
      // Let the browser handle new tabs and windows.
      if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
      event.preventDefault();
      navigation.onNavigate(to);
    };
    return (
      <a href={href} className={className} onClick={onClick} aria-label={ariaLabel}>
        {children}
      </a>
    );
  }
  return (
    <button type="button" className={className} onClick={() => navigation.onNavigate(to)} aria-label={ariaLabel}>
      {children}
    </button>
  );
}
