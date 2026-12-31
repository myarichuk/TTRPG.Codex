/* TTRPG.Codex website: a few progressive enhancements. Every page works without this file. */
(() => {
    'use strict';
    const $ = (sel, root = document) => root.querySelector(sel);
    const $$ = (sel, root = document) => [...root.querySelectorAll(sel)];
    const store = {
        get(key) { try { return localStorage.getItem(key); } catch { return null; } },
        set(key, value) { try { localStorage.setItem(key, value); } catch { /* private mode: not worth failing for */ } },
    };

    // ---- theme -------------------------------------------------------------------------------
    const root = document.documentElement;
    $$('[data-theme-toggle]').forEach((btn) => btn.addEventListener('click', () => {
        const next = root.getAttribute('data-theme') === 'light' ? 'dark' : 'light';
        root.setAttribute('data-theme', next);
        store.set('codex-site-theme', next);
        btn.setAttribute('aria-pressed', String(next === 'light'));
    }));

    // ---- mobile menu -------------------------------------------------------------------------
    const header = $('.site-header');
    const menuBtn = $('[data-menu-toggle]');
    if (header && menuBtn) {
        menuBtn.addEventListener('click', () => {
            const open = header.toggleAttribute('data-open');
            menuBtn.setAttribute('aria-expanded', String(open));
        });
        $$('.nav a').forEach((a) => a.addEventListener('click', () => { header.removeAttribute('data-open'); menuBtn.setAttribute('aria-expanded', 'false'); }));
    }

    // ---- copy buttons ------------------------------------------------------------------------
    $$('[data-copy]').forEach((btn) => btn.addEventListener('click', async () => {
        const code = btn.closest('.codeblock')?.querySelector('code');
        if (!code) return;
        try {
            await navigator.clipboard.writeText(code.textContent.replace(/\n$/, ''));
            const label = btn.querySelector('[data-label]');
            const original = label.textContent;
            label.textContent = btn.dataset.copied;
            btn.setAttribute('data-done', '');
            setTimeout(() => { label.textContent = original; btn.removeAttribute('data-done'); }, 1800);
        } catch { /* clipboard blocked: the text stays selectable */ }
    }));

    // ---- lightbox ----------------------------------------------------------------------------
    const box = $('dialog.lightbox');
    if (box && typeof box.showModal === 'function') {
        const img = $('img', box), cap = $('.cap', box);
        $$('button.zoom').forEach((btn) => btn.addEventListener('click', () => {
            const src = $('img', btn);
            img.src = btn.dataset.full || src.currentSrc || src.src;
            img.alt = src.alt;
            cap.textContent = btn.dataset.caption || src.alt;
            box.showModal();
        }));
        box.addEventListener('click', (e) => { if (e.target === box || e.target.closest('[data-close]')) box.close(); });
    } else {
        $$('button.zoom').forEach((btn) => { btn.style.cursor = 'default'; });
    }

    // ---- folding sections ----------------------------------------------------------
    const folds = $$('details.fold');
    if (folds.length) {
        const reveal = () => {
            const target = document.getElementById(decodeURIComponent(location.hash.slice(1)));
            if (!target?.closest('details.fold')) return;
            for (let d = target.closest('details'); d; d = d.parentElement.closest('details')) d.open = true;
            target.scrollIntoView();
        };
        reveal();
        window.addEventListener('hashchange', reveal);
        // a second press on the same link changes no address
        document.addEventListener('click', (e) => { const a = e.target.closest('a[href^="#"]'); if (a && a.hash === location.hash) setTimeout(reveal); });

        const all = $('[data-fold-all]');
        if (all) {
            const label = all.textContent;
            const everyOpen = () => folds.every((d) => d.open);
            const name = () => { all.textContent = everyOpen() ? all.dataset.close : label; };
            all.hidden = false;
            all.addEventListener('click', () => { const open = !everyOpen(); folds.forEach((d) => { d.open = open; }); name(); });
            folds.forEach((d) => d.addEventListener('toggle', name));
        }
        $$('[data-next-step]').forEach((btn) => {
            btn.hidden = false;
            btn.addEventListener('click', () => {
                const here = btn.closest('details'), next = here.nextElementSibling;
                here.open = false;
                next.open = true;
                $('summary', next).focus({ preventScroll: true });
                next.scrollIntoView();
            });
        });

        // paper has nothing to press
        let closed = [];
        window.addEventListener('beforeprint', () => { closed = folds.filter((d) => !d.open); closed.forEach((d) => { d.open = true; }); });
        window.addEventListener('afterprint', () => closed.forEach((d) => { d.open = false; }));
    }

    // ---- table of contents: mark the section being read --------------------------------------
    const tocLinks = $$('.toc a[href^="#"]');
    if (tocLinks.length && 'IntersectionObserver' in window) {
        const byId = new Map(tocLinks.map((a) => [decodeURIComponent(a.hash.slice(1)), a]));
        const visible = new Set();
        const mark = () => {
            const first = [...byId.keys()].find((id) => visible.has(id)) ?? [...byId.keys()].filter((id) => { const box = document.getElementById(id).getClientRects()[0]; return box && box.top < 120; }).pop();
            tocLinks.forEach((a) => a.toggleAttribute('aria-current', a === byId.get(first)));
            if (first) byId.get(first).setAttribute('aria-current', 'true');
        };
        const io = new IntersectionObserver((entries) => {
            entries.forEach((e) => (e.isIntersecting ? visible.add(e.target.id) : visible.delete(e.target.id)));
            mark();
        }, { rootMargin: '-80px 0px -65% 0px' });
        byId.forEach((_, id) => { const el = document.getElementById(id); if (el) io.observe(el); });
    }

    // ---- the guide used to be one page: send guide/#table to the page that holds it now ----------
    const moved = $('[data-moved]');
    if (moved) {
        const goOn = () => { const to = JSON.parse(moved.dataset.moved)[decodeURIComponent(location.hash.slice(1))]; if (to) location.replace(to); };
        goOn();
        window.addEventListener('hashchange', goOn);
    }

    // ---- search ------------------------------------------------------------------------------
    // A box over the page, opened by its buttons or Ctrl/Cmd+K, as in the app. The matching is in search.js, loaded the first time.
    const finder = $('dialog.search-box');
    if (finder && typeof finder.showModal === 'function') {
        const SHOWN = 20;
        const form = $('form', finder), input = $('input', form), list = $('ul', form), status = $('[role="status"]', form), hint = status.textContent;
        let engine;
        const load = () => (engine ??= Promise.all([import('./search.js'), fetch(form.dataset.search).then((r) => (r.ok ? r.json() : Promise.reject(r.status)))])
            .then(([code, index]) => ({ find: code.searcher(index, root.lang), excerpt: code.excerpt }))
            .catch(() => { engine = undefined; return null; }));
        const show = async () => {
            const query = input.value;
            if (query.trim().length < 2) { list.replaceChildren(); status.textContent = hint; return; }
            const search = await load();
            if (!search || query !== input.value) return;
            const hits = search.find(query);
            list.replaceChildren(...hits.slice(0, SHOWN).map((hit) => {
                const item = document.createElement('li'), a = document.createElement('a'), page = document.createElement('small'), text = document.createElement('span');
                a.href = form.dataset.base + hit.url;
                page.textContent = hit.heading ? hit.page : '';
                text.append(...search.excerpt(hit.text, hit.words).map(([part, found]) => {
                    if (!found) return part;
                    const mark = document.createElement('mark');
                    mark.textContent = part;
                    return mark;
                }));
                a.append(page, hit.heading || hit.page, text);
                item.append(a);
                return item;
            }));
            status.textContent = !hits.length ? form.dataset.none : (hits.length > SHOWN ? form.dataset.many : form.dataset.found).replace('{0}', hits.length).replace('{1}', SHOWN);
        };
        const open = () => {
            if ($('dialog[open]')) return finder.open;
            finder.showModal();
            input.focus();
            input.select();
            load();
            return true;
        };
        $$('[data-search-open]').forEach((btn) => { btn.hidden = false; btn.addEventListener('click', open); });
        if (/Mac|iPhone|iPad/.test(navigator.userAgent)) $$('.search-open kbd').forEach((kbd) => { kbd.textContent = '⌘K'; });
        document.addEventListener('keydown', (e) => {
            // by the key's place on the keyboard too, for the Russian and Hebrew layouts
            if ((e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey && (e.key.toLowerCase() === 'k' || (e.code === 'KeyK' && !/^[a-z]$/i.test(e.key))) && open()) e.preventDefault();
        });
        input.addEventListener('input', show);
        form.addEventListener('submit', async (e) => { e.preventDefault(); await show(); $('a', list)?.click(); });
        form.addEventListener('keydown', (e) => {
            // the browser would only empty the box; what was typed waits for the next time, as in the app
            if (e.key === 'Escape') { e.preventDefault(); finder.close(); return; }
            if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
            const stops = [input, ...$$('a', list)], at = stops.indexOf(document.activeElement);
            if (at < 0) return;
            e.preventDefault();
            stops[Math.min(Math.max(at + (e.key === 'ArrowDown' ? 1 : -1), 0), stops.length - 1)].focus();
        });
        // a result on this same page would otherwise stay behind the box
        finder.addEventListener('click', (e) => { if (e.target === finder || e.target.closest('[data-close], li a')) finder.close(); });
    }

    // ---- suggest the visitor's language, once, without redirecting ---------------------------
    $$('[data-lang-link]').forEach((a) => a.addEventListener('click', () => store.set('codex-site-lang', 'chosen')));
    const banner = $$('.lang-banner').find((b) => (navigator.languages || [navigator.language]).some((l) => (l || '').toLowerCase().startsWith(b.dataset.for)));
    if (banner && !store.get('codex-site-lang')) {
        banner.hidden = false;
        $('button', banner).addEventListener('click', () => { banner.hidden = true; store.set('codex-site-lang', 'chosen'); });
    }

    // ---- downloads: highlight the visitor's system, link the newest release's own files ------
    const ua = navigator.userAgent || '';
    // an iPad says it is a Mac, but no Mac has a touch screen
    const handheld = /Android|iPhone|iPad/.test(ua) || (/Mac/.test(ua) && navigator.maxTouchPoints > 1);
    const os = handheld ? null : /Windows/.test(ua) ? 'win' : /Mac/.test(ua) ? 'mac' : /Linux|X11|CrOS/.test(ua) ? 'linux' : null;
    $$('.platform[data-os]').forEach((card) => {
        const mine = card.dataset.os === os;
        card.toggleAttribute('data-recommended', mine);
        const pill = $('.pill', card);
        if (pill) pill.hidden = !mine;
    });

    // the install page opens the visitor's own system
    const own = document.getElementById({ win: 'windows', mac: 'macos', linux: 'linux' }[os])?.closest('details.fold');
    if (own) own.open = true;
    // on a phone: send the install page to the computer it is for
    if (handheld) $$('[data-on-phone]').forEach((box) => { box.hidden = false; });
    $$('[data-share]').forEach((btn) => btn.addEventListener('click', async () => {
        const url = new URL(btn.dataset.share, document.baseURI).href;
        try {
            if (navigator.share) await navigator.share({ title: 'TTRPG.Codex', url });
            else { await navigator.clipboard.writeText(url); btn.textContent = btn.dataset.copied; }
        } catch { /* closed without sending */ }
    }));

    const pick = {
        'win-setup': (n) => /-setup\.exe$/i.test(n),
        'win-zip': (n) => /\.zip$/i.test(n) && !/^system-/i.test(n),
        'mac-pkg': (n) => /\.pkg$/i.test(n),
        'mac-tgz': (n) => /\.tar\.gz$/i.test(n) && /osx|macos|mac/i.test(n),
        'linux-deb': (n) => /\.deb$/i.test(n),
        'linux-tgz': (n) => /\.tar\.gz$/i.test(n) && /linux/i.test(n),
    };
    const sizeText = (bytes, digits = 1) => new Intl.NumberFormat(document.documentElement.lang, { style: 'unit', unit: bytes < 1e6 ? 'kilobyte' : 'megabyte', maximumFractionDigits: bytes < 1e6 ? 0 : digits }).format(bytes / (bytes < 1e6 ? 1e3 : 1e6));
    const hosts = $$('[data-release]');
    if (hosts.length && 'fetch' in window) {
        fetch(hosts[0].dataset.release, { headers: { Accept: 'application/vnd.github+json' } })
            .then((r) => (r.ok ? r.json() : Promise.reject(r.status)))
            .then((release) => {
                $$('[data-release-version]').forEach((el) => { el.textContent = release.tag_name; el.closest('[hidden]')?.removeAttribute('hidden'); });
                $$('[data-release-date]').forEach((el) => {
                    el.textContent = new Intl.DateTimeFormat(document.documentElement.lang, { dateStyle: 'long' }).format(new Date(release.published_at));
                });
                $$('[data-asset]').forEach((a) => {
                    const asset = release.assets.find((x) => pick[a.dataset.asset]?.(x.name));
                    if (!asset) return;
                    a.href = asset.browser_download_url;
                    a.title = asset.name;
                    if (asset.size) $('[data-asset-size]', a).textContent = sizeText(asset.size, 0);
                });
                // The cards were written when the site was built; a release made since may carry a newer version of a system.
                $$('[data-system]').forEach((card) => {
                    const start = `system-${card.dataset.system}-`;
                    const asset = release.assets.find((x) => x.name.startsWith(start) && /^\d.*\.zip$/.test(x.name.slice(start.length)));
                    if (!asset) return;
                    $('[data-system-file]', card).href = asset.browser_download_url;
                    $('[data-system-version]', card).textContent = asset.name.slice(start.length, -'.zip'.length);
                    $('[data-system-size]', card).textContent = sizeText(asset.size);
                });
            })
            .catch(() => { /* rate-limited or offline: the links already point at the releases page */ });
    }
})();
