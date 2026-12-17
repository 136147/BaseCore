// 全局等待反馈（2026-12-16）：
// 1) 点击按钮/链接后，等待超过 100ms 才在元素内部显示呼吸点（快操作不闪），
//    服务端 UiComponentBase 在事件处理结束时调用 bcBusy.eventDone() 精准收尾；
// 2) 站内链接/路由切换时，超过 80ms 才显示顶部进度条 + 内容区遮罩“正在加载…”；
// 3) 任何等待都有 30s 兜底，避免异常路径把界面卡在等待态。
(function () {
    if (window.bcBusy) {
        return;
    }

    var CLICK_VISUAL_DELAY = 100;
    var NAV_VISUAL_DELAY = 80;
    var NAV_FALLBACK_MS = 15000;
    var BUSY_MAX_MS = 30000;

    // key = element, value = { timer, timeout, disabled, kind }
    var tokens = new Map();

    function setBusyVisual(el, on) {
        if (!el) { return; }
        if (on) {
            el.setAttribute('data-bc-busy', '1');
            el.setAttribute('aria-busy', 'true');
        } else {
            el.removeAttribute('data-bc-busy');
            el.removeAttribute('aria-busy');
        }
    }

    function finish(el) {
        var token = tokens.get(el);
        if (!token) { return; }
        tokens.delete(el);
        if (token.timer) { window.clearTimeout(token.timer); }
        if (token.timeout) { window.clearTimeout(token.timeout); }
        setBusyVisual(el, false);
    }

    function finishAll() {
        var elements = [];
        tokens.forEach(function (_value, el) { elements.push(el); });
        for (var i = 0; i < elements.length; i++) {
            finish(elements[i]);
        }
    }

    function begin(el, immediate) {
        if (!el || tokens.has(el)) {
            return;
        }

        var token = { timer: null, timeout: null, disabled: false, kind: 'event' };
        tokens.set(el, token);

        function show() {
            token.timer = null;
            if (!el.isConnected) {
                tokens.delete(el);
                return;
            }

            setBusyVisual(el, true);
            // 不改 el.disabled：按钮的 disabled 由 Blazor 自己管，JS 改完在组件重渲染后
            // 可能与服务端状态脱节；等待期间靠 [data-bc-busy] 的 pointer-events:none 防重复点击。
            token.timeout = window.setTimeout(function () { finish(el); }, BUSY_MAX_MS);
        }

        if (immediate) {
            show();
        } else {
            token.timer = window.setTimeout(show, CLICK_VISUAL_DELAY);
        }
    }

    function isModifierClick(ev) {
        return ev.button !== 0 || ev.ctrlKey || ev.metaKey || ev.shiftKey || ev.altKey;
    }

    function isSkippedControl(el) {
        if (!el || !el.closest) { return true; }
        if (el.closest('[data-bc-no-busy]')) { return true; }
        if (el.matches('[data-bs-toggle], [data-bs-dismiss]')) { return true; }
        if (el.matches('[data-bc-sidebar-toggle]')) { return true; }
        if (el.matches('.bc-menu-toggle')) { return true; }
        if (el.disabled || el.getAttribute('aria-disabled') === 'true') { return true; }
        return false;
    }

    function isNavLink(el, ev) {
        if (!el || el.tagName !== 'A') { return false; }
        var href = el.getAttribute('href');
        if (!href || href.charAt(0) === '#') { return false; }
        if (/^javascript:/i.test(href)) { return false; }
        if (el.target && el.target !== '' && el.target !== '_self') { return false; }
        if (el.hasAttribute('download')) { return false; }
        if (isModifierClick(ev)) { return false; }
        try {
            var url = new URL(el.href, window.location.href);
            if (url.origin !== window.location.origin) { return false; }
        } catch (e) {
            return false;
        }
        return true;
    }

    // 点的是「当前已经所在的页面」（例如左侧菜单连点两次、再点一次当前页签）：
    // Blazor 路由不会重新渲染，也就没有 DOM mutation 去收尾，旧实现会把遮罩挂到 120s 兜底才消失。
    // 这种点击不产生导航，直接跳过导航等待与点击呼吸点（也不该有 30s 的按钮等待态残留）。
    function isSamePage(href) {
        try {
            var url = new URL(href, window.location.href);
            return url.origin === window.location.origin
                && url.pathname === window.location.pathname
                && url.search === window.location.search;
        } catch (e) {
            return false;
        }
    }

    var CLICK_SELECTOR = 'button, a, [role="button"], .bc-tab-link, .bc-menu-link, .bc-pet-anchor, [data-bc-clickable]';

    document.addEventListener('click', function (ev) {
        var target = ev.target;
        if (!target || !target.closest) { return; }
        var el = target.closest(CLICK_SELECTOR);
        if (!el) { return; }

        var navLink = isNavLink(el, ev);

        // 站内链接点击：立即挂上导航等待（延迟 80ms 才真正显示，快速跳转不闪）
        if (navLink) {
            if (isSamePage(el.href)) {
                return;
            }
            startNav(el.href, false, el.hasAttribute('data-enhance-nav') && el.getAttribute('data-enhance-nav') === 'false');
        }

        if (isSkippedControl(el)) { return; }
        if (el.tagName === 'A' && !el.getAttribute('href')) { return; }
        if (el.tagName === 'A' && !navLink) { return; }

        // 立刻登记点击 token（真正的视觉延迟/禁用由 begin 内部的定时器控制，不会在 Blazor
        // 处理本次点击前改 DOM）；这样同步完成的事件处理调用 eventDone 时也能把 token 收掉，
        // 不会出现“先收尾、后亮起”而卡满 30 秒兜底的等待态。
        if (!el.isConnected) { return; }
        begin(el, false);
    }, false);

    // ===== 路由/页面切换等待 =====
    var nav = {
        active: false,
        full: false,
        timer: null,
        stopTimer: null,
        fallbackTimer: null,
        showAt: 0,
        shown: false,
        observer: null,
        progress: null,
        veil: null,
        onResize: null
    };

    function ensureNavNodes() {
        if (!nav.progress) {
            var progress = document.createElement('div');
            progress.className = 'bc-nav-progress';
            progress.setAttribute('data-bc-nav-progress', '1');
            progress.innerHTML = '<span></span>';
            document.body.appendChild(progress);
            nav.progress = progress;
        }

        if (!nav.veil) {
            var content = document.querySelector('.bc-content');
            if (content) {
                var veil = document.createElement('div');
                veil.className = 'bc-nav-veil';
                veil.setAttribute('data-bc-nav-veil', '1');
                veil.setAttribute('role', 'status');
                veil.setAttribute('aria-live', 'polite');
                veil.innerHTML = '<div class="bc-nav-veil-card">'
                    + '<span class="bc-busy-dots" aria-hidden="true"><i></i><i></i><i></i></span>'
                    + '<span>正在加载…</span>'
                    + '</div>';
                document.body.appendChild(veil);
                nav.veil = veil;

                function place() {
                    if (!nav.veil) { return; }
                    var host = document.querySelector('.bc-content');
                    if (!host) { return; }
                    var rect = host.getBoundingClientRect();
                    nav.veil.style.left = rect.left + 'px';
                    nav.veil.style.top = rect.top + 'px';
                    nav.veil.style.width = rect.width + 'px';
                    nav.veil.style.height = rect.height + 'px';
                }

                nav.onResize = place;
                place();
                window.addEventListener('resize', place);
            }
        }
    }

    function showNav() {
        nav.timer = null;
        if (!nav.active) { return; }
        ensureNavNodes();
        nav.shown = true;
        nav.showAt = Date.now();
        if (nav.progress) { nav.progress.hidden = false; }
        if (nav.veil) { nav.veil.hidden = false; }
    }

    function stopNav(immediate) {
        if (!nav.active && !nav.timer && !nav.progress) {
            return;
        }

        if (nav.timer) {
            window.clearTimeout(nav.timer);
            nav.timer = null;
        }
        if (nav.stopTimer) {
            window.clearTimeout(nav.stopTimer);
            nav.stopTimer = null;
        }
        if (nav.fallbackTimer) {
            window.clearTimeout(nav.fallbackTimer);
            nav.fallbackTimer = null;
        }
        if (nav.observer) {
            nav.observer.disconnect();
            nav.observer = null;
        }

        var hide = function () {
            if (nav.progress) {
                nav.progress.hidden = true;
            }
            if (nav.veil) {
                nav.veil.hidden = true;
            }
        };

        var minRemain = nav.shown ? Math.max(0, 220 - (Date.now() - nav.showAt)) : 0;
        if (!immediate && minRemain > 0) {
            nav.stopTimer = window.setTimeout(function () {
                nav.stopTimer = null;
                hide();
            }, minRemain);
        } else {
            hide();
        }

        nav.active = false;
        nav.shown = false;
        finishAll();
    }

    function onDomMutation() {
        if (!nav.active) {
            return;
        }

        // 新页面内容有一次渲染了：等一小段安静时间收掉遮罩（避免页面还在连续渲染时闪断）
        if (nav.stopTimer) {
            window.clearTimeout(nav.stopTimer);
        }
        var settle = nav.full ? 0 : 160;
        if (settle <= 0) {
            return;
        }

        nav.stopTimer = window.setTimeout(function () {
            if (!nav.full) {
                stopNav(false);
            }
        }, settle);
    }

    function startNav(targetHref, fromHistory, full) {
        if (nav.active) {
            nav.full = nav.full || !!full;
            return;
        }

        // 上一次导航刚结束、遮罩还在最小时长的隐藏倒计时里：开始新导航时把它取消，
        // 否则旧定时器会把新导航的遮罩提前隐藏（连点两次菜单时表现不稳定）。
        if (nav.stopTimer) {
            window.clearTimeout(nav.stopTimer);
            nav.stopTimer = null;
        }

        nav.active = true;
        nav.full = !!full;
        nav.shown = false;

        if (fromHistory) {
            // history.pushState 已经改完地址：不等 80ms 直接显示（代码触发的跳转）
            showNav();
        } else {
            nav.timer = window.setTimeout(showNav, NAV_VISUAL_DELAY);
        }

        if (document.body && window.MutationObserver) {
            nav.observer = new MutationObserver(onDomMutation);
            nav.observer.observe(document.body, { childList: true, subtree: true, characterData: true });
        }

        // 整页跳转由浏览器卸载当前文档；SPA 跳转若迟迟没有 DOM 变更，兜底收尾
        if (!nav.full) {
            nav.fallbackTimer = window.setTimeout(function () {
                stopNav(false);
            }, NAV_FALLBACK_MS);
        }
    }

    // Router.NavigateTo 走 history.pushState/replaceState，不经过链接点击
    var lastHref = window.location.href;
    function wrapHistory(name) {
        var original = window.history[name];
        if (typeof original !== 'function') { return; }
        window.history[name] = function () {
            var result = original.apply(this, arguments);
            try {
                if (window.location.href !== lastHref) {
                    lastHref = window.location.href;
                    if (!nav.active) {
                        startNav(window.location.href, true, false);
                    }
                }
            } catch (e) { }
            return result;
        };
    }
    wrapHistory('pushState');
    wrapHistory('replaceState');

    window.addEventListener('popstate', function () {
        lastHref = window.location.href;
        startNav(window.location.href, false, false);
    });

    window.addEventListener('pagehide', function () {
        stopNav(true);
    });

    window.addEventListener('pageshow', function () {
        stopNav(true);
    });

    if (window.Blazor && typeof window.Blazor.addEventListener === 'function') {
        try {
            window.Blazor.addEventListener('enhancedload', function () { stopNav(false); });
            window.Blazor.addEventListener('enhancednavigationstart', function () { startNav(window.location.href, false, false); });
            window.Blazor.addEventListener('enhancednavigationend', function () { stopNav(false); });
        } catch (e) { }
    }

    window.bcBusy = {
        begin: function (el) { begin(el, true); },
        end: function (el) { finish(el); },
        eventDone: function () {
            // 服务端事件处理完成：清掉所有“点击类”等待（导航遮罩自己按路由收尾）
            finishAll();
        },
        stopNav: function () { stopNav(true); },
        // 路由导航的页面 DOM 已应用（MainLayout.OnAfterRender 调用），按最短展示时长收尾
        routeDone: function () { stopNav(false); },
        isBusy: function () { return tokens.size > 0; }
    };
})();
