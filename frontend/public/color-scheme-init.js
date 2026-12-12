// Sets the colour scheme on <html> before the page paints, so a dark-mode reader doesn't see a white flash while React
// loads. It does what MUI's <InitColorSchemeScript> would, but as a file: the gateway's CSP is script-src 'self'
// (ADR-020), which blocks inline scripts. Loaded synchronously from index.html's <head> (ADR-022).
//
// Keep the two names in step with src/app/theme.tsx (colorSchemeAttribute, modeStorageKey); a unit test checks.
(function () {
  try {
    var attribute = 'data-mui-color-scheme';
    var mode = localStorage.getItem('mui-mode') || 'system';
    var light = localStorage.getItem('mui-color-scheme-light') || 'light';
    var dark = localStorage.getItem('mui-color-scheme-dark') || 'dark';
    var scheme = mode === 'dark' ? dark : mode === 'light' ? light : '';
    if (mode === 'system') {
      scheme = window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches ? dark : light;
    }
    if (scheme) document.documentElement.setAttribute(attribute, scheme);
  } catch (e) {
    // Storage blocked (private mode, policy): React sets the scheme a moment later instead.
  }
})();
