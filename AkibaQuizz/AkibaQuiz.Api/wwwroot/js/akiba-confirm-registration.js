// Keep confirmation tokens out of GET request URLs, access logs and referrers.
// A manual code field remains available if a mail client strips the fragment.
(() => {
    'use strict';
    const input = document.getElementById('aq-confirm-code');
    const wrap = document.getElementById('aq-confirm-code-wrap');
    if (!input || !wrap) return;
    const code = new URLSearchParams(location.hash.slice(1)).get('code');
    if (!code || code.length > 4096 || !/^[A-Za-z0-9_-]+$/.test(code)) return;
    input.value = code;
    wrap.hidden = true;
    history.replaceState(null, '', location.pathname + location.search);
})();
