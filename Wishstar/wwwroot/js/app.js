// Wishstar client script: Blazor startup & reconnection, scroll/filter persistence, image uploads,
// login/logout and service worker registration.
(() => {
    'use strict';

    // UI language is set on <html lang> by the server (user setting or browser language).
    const t = (en, de) => document.documentElement.lang === 'de' ? de : en;

    // ------------------------------------------------------------------ storage
    const storage = {
        get(key) {
            try { return sessionStorage.getItem('wishstar:' + key); } catch { return null; }
        },
        set(key, value) {
            try {
                if (value === null || value === undefined) sessionStorage.removeItem('wishstar:' + key);
                else sessionStorage.setItem('wishstar:' + key, value);
            } catch { /* private mode / quota: not critical */ }
        }
    };

    // ------------------------------------------------------------------ scroll position
    // The browser can't restore the list position on its own (the list is rendered by Blazor after
    // navigation), so it is saved when leaving the list and restored once the list has rendered.
    if ('scrollRestoration' in history) history.scrollRestoration = 'manual';

    const isListPage = () => location.pathname === '/' || location.pathname === '/wishlist';

    const scroll = {
        save() {
            if (isListPage()) storage.set('list-scroll', String(Math.round(window.scrollY)));
        },
        restore() {
            const y = parseInt(storage.get('list-scroll') || '0', 10);
            if (!(y > 0)) return;
            // Wait for layout, then jump without animation. Retry briefly in case the list is still growing.
            let attempts = 0;
            const apply = () => {
                window.scrollTo({ top: y, behavior: 'instant' });
                if (Math.abs(window.scrollY - y) > 2 && ++attempts < 10) setTimeout(apply, 50);
            };
            requestAnimationFrame(() => requestAnimationFrame(apply));
        }
    };

    // A tab that is hidden may be discarded or reloaded; remember where the list was.
    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'hidden') scroll.save(); });
    window.addEventListener('pagehide', () => scroll.save());

    // ------------------------------------------------------------------ in-app navigation
    // Forms return with history.back() when they were opened from inside the app, which keeps the history
    // clean and returns to the exact previous state. A small stack (per tab) remembers which entries we pushed.
    const currentUrl = () => location.pathname + location.search;
    const readStack = () => { try { return JSON.parse(storage.get('nav-stack') || '[]'); } catch { return []; } };
    const writeStack = (stack) => storage.set('nav-stack', JSON.stringify(stack.slice(-20)));

    const nav = {
        go(url) {
            if (!window.Blazor || typeof Blazor.navigateTo !== 'function') return false;
            scroll.save();
            const target = new URL(url, location.origin);
            const stack = readStack();
            stack.push(target.pathname + target.search);
            writeStack(stack);
            Blazor.navigateTo(target.pathname + target.search);
            return true;
        },
        back() {
            const stack = readStack();
            if (stack.length > 0 && stack[stack.length - 1] === currentUrl() && history.length > 1) {
                stack.pop();
                writeStack(stack);
                history.back();
                return true;
            }
            return false;
        }
    };

    // ------------------------------------------------------------------ image upload
    const MAX_DIMENSION = 2048;

    async function downscale(file, maxDimension = MAX_DIMENSION, maxBytes = 2_500_000) {
        if (typeof createImageBitmap !== 'function') return file;
        let bitmap;
        try {
            bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' });
        } catch {
            return file; // Let the server try (e.g. formats the browser can't decode).
        }

        const scale = Math.min(1, maxDimension / Math.max(bitmap.width, bitmap.height));
        if (scale === 1 && file.size <= maxBytes) {
            bitmap.close();
            return file;
        }

        const canvas = document.createElement('canvas');
        canvas.width = Math.round(bitmap.width * scale);
        canvas.height = Math.round(bitmap.height * scale);
        const ctx = canvas.getContext('2d');
        ctx.imageSmoothingQuality = 'high';
        ctx.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
        bitmap.close();

        // Keep transparency for PNG/WebP/GIF sources, otherwise JPEG is smallest and universally supported.
        const keepAlpha = /png|webp|gif/i.test(file.type);
        const type = keepAlpha ? 'image/webp' : 'image/jpeg';
        const blob = await new Promise(resolve => canvas.toBlob(resolve, type, 0.9));
        if (!blob || (keepAlpha && blob.type !== 'image/webp')) {
            const png = await new Promise(resolve => canvas.toBlob(resolve, 'image/png'));
            return png && png.size < file.size ? png : file;
        }
        return blob.size < file.size ? blob : file;
    }

    async function postImage(input, url, maxDimension, maxBytes, failureMessage) {
        const file = input && input.files && input.files[0];
        if (!file) return { ok: false, data: null, error: null };
        if (file.type && !file.type.startsWith('image/')) {
            input.value = '';
            return { ok: false, data: null, error: t('Please choose an image file.', 'Bitte eine Bilddatei wählen.') };
        }

        try {
            const blob = await downscale(file, maxDimension, maxBytes);
            const form = new FormData();
            form.append('file', blob, file.name || 'image');
            const response = await fetch(url, { method: 'POST', body: form, credentials: 'same-origin' });
            if (!response.ok) {
                const message = response.status === 401
                    ? t('Your session has expired. Please log in again.', 'Sitzung abgelaufen. Bitte neu anmelden.')
                    : response.status === 429
                        ? t('Too many uploads in a short time. Please wait a moment.', 'Zu viele Uploads auf einmal. Bitte kurz warten.')
                        : (await response.text()) || failureMessage;
                return { ok: false, data: null, error: message.replace(/^"|"$/g, '') };
            }
            return { ok: true, data: await response.json(), error: null };
        } catch {
            return { ok: false, data: null, error: failureMessage + t(' Check your connection and try again.', ' Bitte Verbindung prüfen und nochmal versuchen.') };
        } finally {
            input.value = '';
        }
    }

    const upload = {
        async fromInput(input) {
            const result = await postImage(input, '/api/icon/upload', MAX_DIMENSION, 2_500_000, t('The photo could not be uploaded.', 'Das Foto konnte nicht hochgeladen werden.'));
            return { ok: result.ok, fileName: result.data && result.data.fileName, error: result.error };
        },

        /** Sends a shop screenshot for import. Kept large (small print must stay readable for OCR). */
        async screenshotFromInput(input) {
            const result = await postImage(input, '/api/import/screenshot', 2560, 8_000_000, t('The screenshot could not be read.', 'Der Screenshot konnte nicht gelesen werden.'));
            const data = result.data || {};
            return {
                ok: result.ok, error: result.error,
                name: data.name || null, fullTitle: data.fullTitle || null,
                price: typeof data.price === 'number' ? data.price : null,
                currency: data.currency || null, fileName: data.fileName || null
            };
        }
    };

    // ------------------------------------------------------------------ paste
    // The wish form listens for pasted images (Ctrl+V); the file waits here until the user picks what it is for.
    let pastedFile = null;
    let pasteHandler = null;

    const paste = {
        listen(dotNetRef) {
            paste.stop();
            pasteHandler = (event) => {
                const data = event.clipboardData;
                const file = data && [...data.files].find(f => f.type.startsWith('image/'));
                if (!file) return;
                // Text pasted into a field keeps working, even when the clipboard also holds an image.
                const target = event.target;
                if ((target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement) && data.types.includes('text/plain')) return;
                event.preventDefault();
                pastedFile = file;
                dotNetRef.invokeMethodAsync('OnImagePasted');
            };
            document.addEventListener('paste', pasteHandler);
        },
        stop() {
            if (pasteHandler) document.removeEventListener('paste', pasteHandler);
            pasteHandler = null;
            pastedFile = null;
        },
        /** Puts the pasted image into a file input, so the regular upload/import code can send it. */
        attach(input) {
            if (!pastedFile || !input) return false;
            const transfer = new DataTransfer();
            transfer.items.add(pastedFile);
            input.files = transfer.files;
            pastedFile = null;
            return true;
        }
    };

    // ------------------------------------------------------------------ picker
    const picker = {
        /** Opens a <select>'s list (after "Show all" was picked). Needs a recent click; silently skipped otherwise. */
        open(select) {
            if (!select) return;
            select.focus();
            try { select.showPicker(); } catch { /* unsupported or no user activation */ }
        }
    };

    // ------------------------------------------------------------------ wish card taps
    // Touch screens can't hover: the first tap on a card shows its edit/delete buttons, the next one opens the link.
    document.addEventListener('click', (event) => {
        if (!matchMedia('(hover: none)').matches || !(event.target instanceof Element)) return;
        const card = event.target.closest('.wish-card');
        document.querySelectorAll('.wish-card.is-active').forEach(c => { if (c !== card) c.classList.remove('is-active'); });
        if (!card || card.classList.contains('is-active') || !card.querySelector('.wish-actions')) return;
        card.classList.add('is-active');
        event.preventDefault();
        event.stopPropagation();
    }, true);

    // ------------------------------------------------------------------ auth
    const IMAGE_CACHE_PREFIX = 'wishstar-img';

    const auth = {
        async switchTo(userId) {
            try {
                await fetch('/api/account/switch', {
                    method: 'POST',
                    credentials: 'same-origin',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ userId })
                });
            } catch { /* ignore: the reload shows whichever account is active */ }
            location.replace('/wishlist');
        },
        async logout() {
            try { await fetch('/api/logout', { method: 'POST', credentials: 'same-origin' }); } catch { /* ignore */ }
            // Private images may be in the offline cache: drop them on logout.
            if ('caches' in window) {
                const keys = await caches.keys();
                await Promise.all(keys.filter(k => k.startsWith(IMAGE_CACHE_PREFIX)).map(k => caches.delete(k)));
            }
            location.replace('/wishlist');
        }
    };

    // Links to the static login/register pages are plain page loads. Left to Blazor's interactive router they
    // turn into a server-side forced reload that waits for an answer from the unloading page and is logged as a
    // circuit failure two minutes later. Stopping the click here (capture phase) keeps Blazor's handler out of it.
    document.addEventListener('click', (event) => {
        if (event.target instanceof Element && event.target.closest('a[data-full-load]')) event.stopPropagation();
    }, true);

    // The login and register pages are static (no Blazor circuit), so their forms are handled here.
    document.addEventListener('submit', async (event) => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement)) return;

        // Blazor forms must never fall back to a native submit before the circuit is ready.
        if (form.hasAttribute('data-no-native-submit')) {
            event.preventDefault();
            return;
        }

        const endpoint = form.dataset.authForm;
        if (!endpoint) return;
        event.preventDefault();

        const button = form.querySelector('button[type="submit"]');
        const error = form.querySelector('[data-auth-error]');
        const original = button.innerHTML;
        button.disabled = true;
        button.innerHTML = '<i class="fas fa-circle-notch fa-spin" aria-hidden="true"></i> <span>' + t('Please wait…', 'Bitte warten…') + '</span>';
        error.hidden = true;

        try {
            const body = Object.fromEntries(new FormData(form));
            if (body.email) body.email = body.email.trim();
            const response = await fetch(endpoint, {
                method: 'POST',
                credentials: 'same-origin',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(body)
            });

            if (response.ok) {
                const data = await response.json().catch(() => ({}));
                if (data.approved === false) {
                    // Registered, but an admin has to approve the account first.
                    form.hidden = true;
                    document.querySelector('[data-auth-done]').hidden = false;
                    return;
                }
                location.replace(form.dataset.returnUrl || '/wishlist');
                return;
            }

            error.textContent = response.status === 429
                ? t('Too many attempts. Please wait a few minutes and try again.', 'Zu viele Versuche. Bitte ein paar Minuten warten.')
                : ((await response.text()).replace(/^"|"$/g, '') || t('Something went wrong. Please try again.', 'Etwas ist schiefgelaufen. Bitte nochmal versuchen.'));
        } catch {
            error.textContent = t('Could not reach the server. Check your connection and try again.', 'Server nicht erreichbar. Bitte Verbindung prüfen.');
        }

        error.hidden = false;
        button.disabled = false;
        button.innerHTML = original;
    }, true);

    // ------------------------------------------------------------------ reconnection
    // Blazor Server keeps the UI state on the server and talks to it over a WebSocket. Mobile browsers and
    // background tabs drop that socket regularly. Instead of the default blocking "Reconnecting…" overlay:
    //  * reconnect immediately when the tab becomes visible again,
    //  * show a small, delayed toast only if reconnecting actually takes a moment,
    //  * if the server has already discarded the session, silently reload (scroll position is kept).
    const reconnectToast = document.getElementById('components-reconnect-modal');
    let reconnectState = 'hide';

    async function reconnectNow() {
        if (!window.Blazor || typeof Blazor.reconnect !== 'function') return;
        try {
            const reconnected = await Blazor.reconnect();
            if (!reconnected) {
                // The server no longer knows this session: start a fresh one.
                scroll.save();
                location.reload();
            }
        } catch {
            /* Server unreachable (offline); retried on the next visibility change. */
        }
    }

    if (reconnectToast) {
        reconnectToast.addEventListener('components-reconnect-state-changed', (event) => {
            reconnectState = event.detail.state;
            reconnectToast.classList.toggle('is-visible', reconnectState === 'show' || reconnectState === 'retrying' || reconnectState === 'failed');
            reconnectToast.classList.toggle('is-failed', reconnectState === 'failed');
            const text = reconnectToast.querySelector('.reconnect-text');
            if (text) text.textContent = reconnectState === 'failed' ? t('Connection lost – tap to retry', 'Verbindung weg – tippen zum Wiederholen') : t('Reconnecting…', 'Verbinde neu…');

            if (reconnectState === 'rejected') {
                scroll.save();
                location.reload();
            }
        });

        reconnectToast.addEventListener('click', () => { if (reconnectState === 'failed') reconnectNow(); });
    }

    document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'visible' && reconnectState === 'failed') reconnectNow();
    });
    window.addEventListener('online', () => { if (reconnectState === 'failed') reconnectNow(); });

    // ------------------------------------------------------------------ start
    window.wishstar = { storage, scroll, nav, upload, paste, picker, auth };

    if (!window.Blazor) {
        console.error('Wishstar: _framework/blazor.web.js failed to load; interactive features are unavailable.');
        return;
    }

    Blazor.start({
        circuit: {
            configureSignalR(builder) {
                // Must stay above the server's keep-alive interval (15s); generous because browsers throttle
                // timers in background tabs.
                builder.withServerTimeout(120000).withKeepAliveInterval(15000);
            },
            reconnectionOptions: {
                maxRetries: 60,
                // Retry quickly at first (most drops are brief), then back off.
                retryIntervalMilliseconds: (previousAttempts) =>
                    previousAttempts < 3 ? 500 : previousAttempts < 10 ? 2000 : 5000
            }
        }
    });

    // ------------------------------------------------------------------ PWA
    if ('serviceWorker' in navigator && window.isSecureContext) {
        window.addEventListener('load', () => {
            navigator.serviceWorker.register('/service-worker.js', { scope: '/' }).catch(() => { /* not critical */ });
        });
    }
})();
