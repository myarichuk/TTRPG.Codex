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

    // ---- the guide's folding sections ----------------------------------------------------------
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

    // ---- search the guide --------------------------------------------------------------------
    $$('form.search').forEach((form) => {
        const input = $('input', form), list = $('ul', form), status = $('[role="status"]', form);
        const fold = (s) => s.toLowerCase().normalize('NFKD').replace(/\p{M}/gu, '');
        let index;
        const load = () => (index ??= fetch(form.dataset.search).then((r) => (r.ok ? r.json() : Promise.reject(r.status)))
            .then((rows) => rows.map(([page, heading, url, text]) => ({ page, heading, url, text, title: fold(`${page} ${heading}`), all: fold(`${page} ${heading} ${text}`) }))));
        const show = async () => {
            const query = input.value;
            const words = fold(query).split(/\s+/).filter(Boolean);
            if (words.join('').length < 2) { list.replaceChildren(); status.textContent = ''; return; }
            let rows;
            try { rows = await load(); } catch { index = undefined; return; }
            if (query !== input.value) return;
            const inTitle = (row) => words.filter((w) => row.title.includes(w)).length;
            const hits = rows.filter((row) => words.every((w) => row.all.includes(w))).sort((a, b) => inTitle(b) - inTitle(a)).slice(0, 12);
            list.replaceChildren(...hits.map((row) => {
                const item = document.createElement('li'), a = document.createElement('a'), page = document.createElement('small'), text = document.createElement('span');
                a.href = form.dataset.base + row.url;
                a.textContent = row.heading || row.page;
                page.textContent = row.heading ? row.page : '';
                // letter by letter, so a place in the folded text is the same place in the original (й folds to и)
                const at = Math.max(0, row.text.replace(/./g, (c) => fold(c)[0] ?? ' ').indexOf(words[0]) - 30);
                const from = at ? row.text.indexOf(' ', at) + 1 : 0;
                text.textContent = `${from ? '… ' : ''}${row.text.slice(from, from + 90)}…`;
                a.append(page, text);
                item.append(a);
                return item;
            }));
            status.textContent = hits.length ? form.dataset.found.replace('{0}', hits.length) : form.dataset.none;
            status.classList.toggle('visually-hidden', hits.length > 0);
        };
        form.hidden = false;
        input.addEventListener('focus', () => load().catch(() => { index = undefined; }), { once: true });
        input.addEventListener('input', show);
        form.addEventListener('submit', (e) => { e.preventDefault(); $('a', list)?.click(); });
        form.addEventListener('keydown', (e) => { if (e.key === 'Escape' && input.value) { e.preventDefault(); input.value = ''; show(); input.focus(); } });
    });

    // ---- suggest the visitor's language, once, without redirecting ---------------------------
    $$('[data-lang-link]').forEach((a) => a.addEventListener('click', () => store.set('codex-site-lang', 'chosen')));
    const banner = $$('.lang-banner').find((b) => (navigator.languages || [navigator.language]).some((l) => (l || '').toLowerCase().startsWith(b.dataset.for)));
    if (banner && !store.get('codex-site-lang')) {
        banner.hidden = false;
        $('button', banner).addEventListener('click', () => { banner.hidden = true; store.set('codex-site-lang', 'chosen'); });
    }

    // ---- downloads: highlight the visitor's system, link the newest release's own files ------
    const ua = navigator.userAgent || '';
    const os = /Android|iPhone|iPad/.test(ua) ? null : /Windows/.test(ua) ? 'win' : /Mac/.test(ua) ? 'mac' : /Linux|X11|CrOS/.test(ua) ? 'linux' : null;
    $$('.platform[data-os]').forEach((card) => {
        const mine = card.dataset.os === os;
        card.toggleAttribute('data-recommended', mine);
        const pill = $('.pill', card);
        if (pill) pill.hidden = !mine;
    });

    const pick = {
        'win-setup': (n) => /-setup\.exe$/i.test(n),
        'win-zip': (n) => /\.zip$/i.test(n) && !/^system-/i.test(n),
        'mac-pkg': (n) => /\.pkg$/i.test(n),
        'mac-tgz': (n) => /\.tar\.gz$/i.test(n) && /osx|macos|mac/i.test(n),
        'linux-deb': (n) => /\.deb$/i.test(n),
        'linux-tgz': (n) => /\.tar\.gz$/i.test(n) && /linux/i.test(n),
    };
    const sizeText = (bytes) => new Intl.NumberFormat(document.documentElement.lang, { style: 'unit', unit: bytes < 1e6 ? 'kilobyte' : 'megabyte', maximumFractionDigits: bytes < 1e6 ? 0 : 1 }).format(bytes / (bytes < 1e6 ? 1e3 : 1e6));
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
                    if (asset) { a.href = asset.browser_download_url; a.title = asset.name; }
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
