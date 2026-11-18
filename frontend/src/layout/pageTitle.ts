// Page titles (P6-6 decision 4a, WCAG 2.4.2 "Page Titled"): every page names itself in the tab and to screen readers.
import { createContext, useContext, useEffect } from 'react';

/** What a route can say about itself: `handle: { title }` in app/routes.tsx. */
export interface RouteHandle {
  title?: string;
}

/** "Requests · ForgeSuite"; just "ForgeSuite" when a page has no title (Home). */
export const documentTitle = (title: string | null | undefined) => (title ? `${title} · ForgeSuite` : 'ForgeSuite');

/** Set by AppShell, which writes document.title: one writer, so a parent's effect can't overwrite a page's own title. */
export const PageTitleContext = createContext<(title: string | null) => void>(() => undefined);

/**
 * A page's own title, more specific than its route's ("Large purchase" rather than "Approval flow"), while the page is
 * shown. Undefined (still loading) leaves the route's title in place.
 */
export function usePageTitle(title: string | undefined) {
  const setTitle = useContext(PageTitleContext);
  useEffect(() => {
    if (title === undefined) return undefined;
    setTitle(title);
    return () => {
      setTitle(null);
    };
  }, [title, setTitle]);
}
