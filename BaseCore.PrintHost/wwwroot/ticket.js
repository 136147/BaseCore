/*!
 * ticket.js — 登录态引导（后台「外部应用承载页」iframe 票据 / ?token= / 直连登录页）
 * ---------------------------------------------------------------------------
 * 打印服务的页面一律静态渲染（Blazor SSR），登录态只有一层：服务端加密 Cookie
 * `bc_printhost_token`（见 Web/PrintHostTokenCookie.cs）。这里负责把它拿到手：
 *
 *   · 后台菜单点进来时页面在 ExtApp 的 iframe 里 → 先发 bc-extapp-ready，
 *     等父页面 postMessage 投递票据，再 POST /api/session 换成 Cookie 并刷新一次；
 *   · 地址上带 ?token=<JWT> 或 #Ticket=<票据>（调试、邮件链接）→ 直接兑换；
 *   · 两者都没有 → 接口返回 401 时回 /login 让用户登录。
 *
 * 未登录就把整页 401，iframe 里这段 JS 根本没机会跑、票据永远换不掉，所以
 * 鉴权中间件只拦 /api/**，页面一律放行（与本文件是同一套约定）。
 */
(function () {
    'use strict';

    var EXCHANGE_URL = '/api/session';
    var READY_INTERVAL = 600;
    var READY_TIMEOUT = 20000;

    // BaseCore 站点地址：票据兑换绑定了签发时的 TargetOrigin，必须由浏览器直连 BaseCore 才认得出来源，
    // 服务端代发请求没有 Origin 头会被判「票据与请求来源不匹配」。地址由 App.razor 内联注入
    // （window.__PRINT_BASE__）；没有注入时退回同源，反代到同一域名下也能用。
    var BASECORE_BASE = (function () {
        var injected = typeof window.__PRINT_BASE__ === 'string' ? window.__PRINT_BASE__.trim() : '';
        if (injected) {
            return injected.replace(/\/+$/, '');
        }
        return window.location.origin || '';
    })();

    var exchanging = false;
    var exchanged = false;
    var readyTimer = null;
    var readyStopTimer = null;

    /**
     * 是否「从后台跳进来的独立页面」。三种入口都算：
     * 1) 后台承载页 iframe：window.parent !== window，票据由父页面 postMessage 投递；
     * 2) 后台用一次性票据直接开新页：地址带 ticket=…（通常还带 embed=1）；
     * 3) 后台显式要求 embed=1：如 /print?code=…&preview=1&embed=1、/design?code=…&embed=1。
     * 命中后页头（用户信息 / 退出登录 / 本服务导航）整块隐藏，只留打印服务本身的能力。
     */
    function embedded() {
        if (window.parent && window.parent !== window) {
            return true;
        }
        return /[?&](?:embed=1(?:&|$)|ticket=)/i.test(window.location.search || '');
    }

    /* ------------------------------------------------------------------ 票据来源 */

    /**
     * 从 URL 上取票据，并标出它是不是 JWT。
     * 为什么要区分：`?token=` 是后台调试链接/邮件链接里的 JWT，直接丢给 /api/session；
     * hash 里的 `#Ticket=` 是后台承载页投递的 opaque 票据，本身不是 JWT，必须先兑换。
     */
    function readTicketFromUrl() {
        var search = window.location.search || '';
        var match = /[?&]token=([^&]+)/i.exec(search);
        if (match) {
            return { value: decodeURIComponent(match[1]), jwt: true };
        }
        // 后台「设计 / 预览打印」按钮是直接开新页（/design?code=…&ticket=…&embed=1），
        // 票据落在查询串上；它不是 JWT，同样要先换 /api/session 拿会话。
        match = /[?&]ticket=([^&]+)/i.exec(search);
        if (match) {
            return { value: decodeURIComponent(match[1]), jwt: false };
        }
        var hash = window.location.hash || '';
        match = /(?:^#|&)(?:Ticket|ticket|token)=([^&]+)/.exec(hash);
        return match ? { value: decodeURIComponent(match[1]), jwt: false } : null;
    }

    function stripTicketFromUrl() {
        try {
            var url = window.location.pathname + window.location.search.replace(/[?&](token|Ticket|ticket)=[^&]+/gi, '')
                // 被删掉的是第一个参数时，匹配里的 '?' 也一起被吃掉了，剩下的以 '&' 开头：
                // 以前只补了 '?&'，于是 "?ticket=…&embed=1" 会变成 "/print&embed=1"（直接 404）。
                .replace(/^&/, '?')
                .replace(/\?&/, '?').replace(/[?&]$/, '');
            if (window.history && window.history.replaceState) {
                window.history.replaceState(null, document.title, url || window.location.pathname);
            }
        } catch (e) {
            /* 老内核忽略即可：刷新后票据不会重复兑换 */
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

    /* ------------------------------------------------------------------ 兑换 */

    /** 兼容三种响应形状：data.token / data.accessToken / 裸 token（大小写都认） */
    function pickToken(value) {
        if (!value || typeof value !== 'object') {
            return null;
        }
        var keys = ['token', 'Token', 'accessToken', 'AccessToken'];
        for (var i = 0; i < keys.length; i++) {
            if (value[keys[i]]) {
                return value[keys[i]];
            }
        }
        return null;
    }

    /**
     * 把 opaque 票据换成 JWT（浏览器直连 BaseCore）。
     * 为什么不能省这一跳：后台承载页投递的是一次性票据，不是访问令牌；
     * 直接当令牌 POST /api/session 只会被判「票据无效」——这正是「点菜单进来没登录态」的原因。
     */
    function exchangeTicket(ticket) {
        return fetch(BASECORE_BASE + '/api/ExtAppTicket/Exchange', {
            method: 'POST',
            // 不带 credentials：兑换接口是匿名的，跨站带 Cookie 只会多一次预检
            headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' },
            body: JSON.stringify({ ticket: ticket })
        }).then(function (response) {
            return response.text().then(function (raw) {
                var payload = null;
                try {
                    payload = raw ? JSON.parse(raw) : null;
                } catch (e) {
                    payload = null;
                }
                // BaseCore 统一用 ApiRepData 包一层，令牌在 data 里；也兼容没包装的响应
                var token = pickToken(payload && (payload.data || payload.Data)) || pickToken(payload);
                if (!token) {
                    var message = payload && (payload.message || payload.Message);
                    throw new Error(message || ('票据兑换失败（HTTP ' + response.status + '）'));
                }
                return token;
            });
        });
    }

    /**
     * 票据入口：先换 JWT，再落本服务会话。
     * 兑换与落会话分两步失败，是因为两边的错误提示不同（票据过期 / 会话建立失败），
     * 分开报用户才知道该回后台重新打开，还是刷新页面重试。
     */
    function consumeTicket(ticket) {
        if (!ticket || exchanging || exchanged) {
            return;
        }
        exchanging = true;
        exchangeTicket(ticket).then(function (token) {
            exchanging = false;
            exchange(token);
        }).catch(function (error) {
            exchanging = false;
            var message = (error && error.message) || '票据兑换失败';
            if (!embedded()) {
                window.location.href = '/login';
                return;
            }
            notify('登录授权失败：' + message);
            startReady();
        });
    }

    function exchange(ticket) {
        if (!ticket || exchanging || exchanged) {
            return;
        }
        exchanging = true;
        fetch(EXCHANGE_URL, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' },
            body: JSON.stringify({ token: ticket })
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
                stripTicketFromUrl();
                // 页面骨架是兑换之前渲染的，刷新一次让列表/用户信息按新会话重来
                window.location.reload();
                return;
            }
            var message = (result.data && (result.data.message || result.data.error)) || '票据无效或已过期';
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
        if (type === 'bc-extapp-ticket' || type === 'BC-EXTAPP-TICKET') {
            // 后台投递的是票据（opaque）就先兑换；兼容直接投令牌的旧外壳
            var ticket = data.ticket || data.Ticket;
            if (ticket) {
                consumeTicket(ticket);
                return;
            }
            var token = data.token || data.Token;
            if (token) {
                exchange(token);
            }
        }
    });

    /* ------------------------------------------------------------------ 对外 */

    window.PrintHostSession = {
        embedded: embedded,
        /** 接口 401 时调用：嵌入场景只提示（票据可能还在路上），独立打开回登录页。 */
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
        var ticket = readTicketFromUrl();
        if (ticket) {
            if (ticket.jwt) {
                exchange(ticket.value);
            } else {
                consumeTicket(ticket.value);
            }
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
