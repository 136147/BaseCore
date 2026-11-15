/*!
 * ticket.js — 登录态引导（后台「外部应用承载页」直投会话令牌 / ?token= / 直连登录页）
 * ---------------------------------------------------------------------------
 * 打印服务的页面一律静态渲染（Blazor SSR），登录态只有一层：服务端加密 Cookie
 * `bc_printhost_token`（见 Web/PrintHostTokenCookie.cs）。这里负责把它拿到手：
 *
 *   · 后台菜单点进来时页面在 ExtApp 的 iframe 里 → 先发 bc-extapp-ready，
 *     等父页面 postMessage 投递会话令牌（bc-extapp-token），再 POST /api/session 落 Cookie 刷新一次；
 *   · 地址上带 #Token=<会话 JWT>（后台直开新页）或 ?token=<会话 JWT>（调试、邮件链接）→ 直接落会话；
 *   · 两者都没有 → 接口返回 401 时回 /login 让用户登录。
 *
 * 投递的是后台当前会话的访问令牌本身，没有「兑换票据」这一跳（见
 * docs/票据机制去掉-方案对比与改动清单-2026-11-15.md）。
 *
 * 未登录就把整页 401，iframe 里这段 JS 根本没机会跑、令牌永远拿不到，所以
 * 鉴权中间件只拦 /api/**，页面一律放行（与本文件是同一套约定）。
 */
(function () {
    'use strict';

    var SESSION_URL = '/api/session';
    var READY_INTERVAL = 600;
    var READY_TIMEOUT = 20000;

    var exchanging = false;
    var exchanged = false;
    var readyTimer = null;
    var readyStopTimer = null;

    /**
     * 是否「从后台跳进来的独立页面」。三种入口都算：
     * 1) 后台承载页 iframe：window.parent !== window，令牌由父页面 postMessage 投递；
     * 2) 后台用令牌直接开新页：地址带 #Token=…（通常还带 embed=1）；
     * 3) 后台显式要求 embed=1：如 /print?code=…&preview=1&embed=1、/design?code=…&embed=1。
     * 命中后页头（用户信息 / 退出登录 / 本服务导航）整块隐藏，只留打印服务本身的能力。
     */
    function embedded() {
        if (window.parent && window.parent !== window) {
            return true;
        }
        return /[?&](?:embed=1(?:&|$)|token=)/i.test(window.location.search || '');
    }

    /* ------------------------------------------------------------------ 令牌来源 */

    /**
     * 从 URL 上取会话令牌（JWT）。
     * 两种形状：查询串 `?token=`（调试/邮件链接）与 hash `#Token=`（后台开新页时拼的，
     * fragment 不会发给服务端，也不会进访问日志）。
     */
    function readTokenFromUrl() {
        var search = window.location.search || '';
        var match = /[?&]token=([^&]+)/i.exec(search);
        if (match) {
            return decodeURIComponent(match[1]);
        }
        var hash = window.location.hash || '';
        if (!hash) {
            return null;
        }
        match = /(?:^#|&)(?:Token|token)=([^&]+)/.exec(hash);
        return match ? decodeURIComponent(match[1]) : null;
    }

    function stripTokenFromUrl() {
        try {
            var search = window.location.search.replace(/[?&]token=[^&]+/gi, '')
                // 被删掉的是第一个参数时，匹配里的 '?' 也一起被吃掉了，剩下的以 '&' 开头。
                .replace(/^&/, '?')
                .replace(/\?&/, '?').replace(/[?&]$/, '');
            var hash = /(?:^#|&)(?:Token|token)=/i.test(window.location.hash || '') ? '' : (window.location.hash || '');
            var url = window.location.pathname + search + hash;
            if (window.history && window.history.replaceState) {
                window.history.replaceState(null, document.title, url || window.location.pathname);
            }
        } catch (e) {
            /* 老内核忽略即可：刷新后地址栏里还留着令牌，不影响会话 */
        }
    }

    /* ------------------------------------------------------------------ 提示 */

    function notify(message) {
        var wrap = document.getElementById('printToastWrap');
        if (!wrap || !message) {
            return;
        }
        var node = document.createElement('div');
        node.className = 'bc-print-toast';
        node.textContent = message;
        wrap.appendChild(node);
        setTimeout(function () {
            node.remove();
        }, 3600);
    }

    /* ------------------------------------------------------------------ 落会话 */

    /**
     * 把会话令牌交给本服务，换成加密 Cookie（服务端再向 BaseCore 验一次会话）。
     * 失败分两种：令牌已失效（后台退出登录/过期）→ 提示回后台重新打开；网络抖动 → 提示稍后重试。
     */
    function exchange(token) {
        if (!token || exchanging || exchanged) {
            return;
        }
        exchanging = true;
        fetch(SESSION_URL, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' },
            body: JSON.stringify({ token: token })
        }).then(function (response) {
            return response.text().then(function (raw) {
                var data = null;
                try {
                    data = raw ? JSON.parse(raw) : null;
                } catch (e) {
                    data = null;
                }
                return { ok: response.ok, data: data };
            });
        }).then(function (result) {
            exchanging = false;
            if (result.ok && result.data && result.data.ok) {
                exchanged = true;
                stopReady();
                stripTokenFromUrl();
                // 页面骨架是落会话之前渲染的，刷新一次让列表/用户信息按新会话重来
                window.location.reload();
                return;
            }
            var message = (result.data && (result.data.message || result.data.error)) || '登录状态已失效，请重新登录';
            if (!embedded()) {
                window.location.href = '/login';
                return;
            }
            notify('登录授权失败：' + message);
            startReady();
        }).catch(function () {
            exchanging = false;
            if (!embedded()) {
                window.location.href = '/login';
            }
        });
    }

    /* ------------------------------------------------------------------ iframe 握手 */

    function sendReady() {
        try {
            window.parent.postMessage({ type: 'bc-extapp-ready', app: 'printhost' }, '*');
        } catch (e) {
            /* 跨域被拒就等父页面主动投递 */
        }
    }

    function startReady() {
        if (!embedded() || readyTimer) {
            return;
        }
        sendReady();
        readyTimer = setInterval(sendReady, READY_INTERVAL);
        readyStopTimer = setTimeout(stopReady, READY_TIMEOUT);
    }

    function stopReady() {
        if (readyTimer) {
            clearInterval(readyTimer);
            readyTimer = null;
        }
        if (readyStopTimer) {
            clearTimeout(readyStopTimer);
            readyStopTimer = null;
        }
    }

    window.addEventListener('message', function (event) {
        var data = event.data;
        if (!data || typeof data !== 'object') {
            return;
        }
        var type = data.type || data.Type;
        if (type === 'bc-extapp-token' || type === 'BC-EXTAPP-TOKEN') {
            var token = data.token || data.Token;
            if (token) {
                exchange(token);
            }
        }
    });

    /* ------------------------------------------------------------------ 对外 */

    window.PrintHostSession = {
        embedded: embedded,
        /** 接口 401 时调用：嵌入场景只提示（令牌可能还在路上），独立打开回登录页。 */
        unauthorized: function (message) {
            if (embedded()) {
                notify(message || '正在获取后台登录授权，请稍候…');
                startReady();
                return;
            }
            window.location.href = '/login';
        }
    };

    function boot() {
        if (embedded()) {
            document.documentElement.setAttribute('data-printhost-embedded', '1');
        }
        var token = readTokenFromUrl();
        if (token) {
            exchange(token);
            return;
        }
        startReady();
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', boot);
    } else {
        boot();
    }
})();
