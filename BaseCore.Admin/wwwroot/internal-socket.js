// 内部 Socket（SignalR）前端封装：登录后由 MainLayout 调 bcSocket.connect()，
// 收到服务端推送的 forceLogout 就弹窗提示并在 5 秒后回登录页。
(function () {
    const state = { connection: null, connecting: null, handlers: [] };

    function overlay(title, text, redirect, seconds) {
        if (document.querySelector('[data-bc-socket-mask]')) { return; }
        // 接口 401 引发的 Blazor「登录状态已失效」弹窗可能已经先弹出来了（强踢自己时两条路径同时到）：
        // 那边会自己倒计时跳登录页，这里不再叠第二个。
        if (window.bcSessionEnd && window.bcSessionEnd.isVisible()) { return; }
        const mask = document.createElement('div');
        mask.setAttribute('data-bc-socket-mask', '1');
        mask.style.cssText = 'position:fixed;inset:0;z-index:2147483000;background:rgba(15,23,42,.42);display:flex;align-items:center;justify-content:center';
        const box = document.createElement('div');
        box.style.cssText = 'width:min(26rem,92vw);background:#fff;border-radius:.6rem;box-shadow:0 1rem 3rem rgba(15,23,42,.35);padding:1.1rem 1.25rem;font-family:inherit';
        box.innerHTML = '<h3 style="margin:0 0 .5rem;font-size:1.05rem;color:#111827">' + title + '</h3>'
            + '<p style="margin:0 0 .35rem;color:#374151;font-size:.9rem;line-height:1.6">' + text + '</p>'
            + '<p data-bc-socket-count style="margin:0 0 .9rem;color:#6b7280;font-size:.82rem">' + seconds + ' 秒后自动跳转到登录页…</p>'
            + '<button type="button" data-bc-socket-go style="padding:.38rem .9rem;border:1px solid #0d6efd;border-radius:.375rem;background:#0d6efd;color:#fff;font-size:.88rem;cursor:pointer">立即登录</button>';
        mask.appendChild(box);
        document.body.appendChild(mask);
        // 占位：让 Blazor 的 OnSessionExpired 知道提示已经出现，别再叠一个弹窗
        if (window.bcSessionEnd) { window.bcSessionEnd.mark(); }

        const go = () => { window.location.href = redirect || '/admin/login'; };
        box.querySelector('[data-bc-socket-go]').addEventListener('click', go);
        let left = seconds;
        const timer = setInterval(function () {
            left -= 1;
            const el = box.querySelector('[data-bc-socket-count]');
            if (el && left > 0) { el.textContent = left + ' 秒后自动跳转到登录页…'; }
            if (left <= 0) { clearInterval(timer); go(); }
        }, 1000);
    }

    async function connect(url) {
        if (state.connection) { return true; }
        if (state.connecting) { return state.connecting; }
        if (!window.signalR) { return false; }
        state.connecting = (async function () {
            const connection = new window.signalR.HubConnectionBuilder()
                .withUrl(url)
                .withAutomaticReconnect([0, 2000, 5000, 10000])
                .build();

            connection.on('forceLogout', function (payload) {
                const reason = (payload && payload.reason) || '您的账号已在其它设备登录，请重新登录。';
                overlay('登录状态已失效', reason, (payload && payload.redirect) || '/admin/login', 5);
            });
            connection.on('ReceiveMessage', function (payload) {
                state.handlers.forEach(function (h) { try { h(payload); } catch (e) { console.warn(e); } });
            });

            await connection.start();
            state.connection = connection;
            startHeartbeat(connection);
            return true;
        })();
        try { return await state.connecting; } finally { state.connecting = null; }
    }

    // 页面心跳：只复用这条已有的 SignalR 连接（服务端 InternalSocketHub.Ping），不新开 HTTP 接口。
    // 触发条件＝「标签页可见 + 最近 5 分钟有鼠标/键盘操作」：这样开着页面在用不会掉线（服务端滑动续期会话），
    // 人走开了就不发，空闲超时（默认 120 分钟）照旧生效。
    const HEARTBEAT_MS = 60 * 1000;
    const ACTIVE_WINDOW_MS = 5 * 60 * 1000;

    function startHeartbeat(connection) {
        if (state.heartbeatTimer) { return; }
        let lastActive = Date.now();
        const touchActive = function () { lastActive = Date.now(); };
        ['mousedown', 'keydown', 'wheel', 'touchstart', 'pointerdown'].forEach(function (name) {
            window.addEventListener(name, touchActive, { passive: true });
        });

        state.heartbeatTimer = setInterval(function () {
            if (!state.connection) { return; }
            if (document.visibilityState !== 'visible') { return; }
            if (Date.now() - lastActive > ACTIVE_WINDOW_MS) { return; }
            if (state.connection.state !== 'Connected') { return; }
            state.connection.invoke('Ping').catch(function () { /* 连接抖动：下一轮再试 */ });
        }, HEARTBEAT_MS);
    }

    async function disconnect() {
        if (!state.connection) { return; }
        try { await state.connection.stop(); } catch (e) { /* 忽略 */ }
        state.connection = null;
    }

    async function invoke(method, ...args) {
        if (!state.connection) { return null; }
        return await state.connection.invoke(method, ...args);
    }

    function onMessage(handler) { state.handlers.push(handler); }

    window.bcSocket = { connect: connect, disconnect: disconnect, invoke: invoke, onMessage: onMessage, overlay: overlay };
})();