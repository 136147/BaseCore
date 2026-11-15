/*
 * 外部应用承载页的通道脚本（/admin/extapp/{code} 专用）。
 *
 * 为什么需要它：目标页在另一个站点，拿不到后台的 Cookie；后台会话里的 JWT 又只存在服务端
 * （页面 JS 读不到），所以由服务端把**会话令牌**交给这里，再由这里交给目标页。两条通道：
 *   · iframe 的 fragment（#Token=…，浏览器不会把它发给服务端）；目标页读到后应立刻
 *     history.replaceState 把它从地址上抹掉，再用它 POST 自己的 /api/session 换加密 Cookie；
 *   · postMessage：目标页加载后先发一条 {type:'bc-extapp-ready'}，
 *     外壳收到后再用**目标自己的 origin**（绝不用 '*'）把 {type:'bc-extapp-token', token} 发过去。
 *
 * 为什么不用一次性票据：票据兑换出来的本来就是同一张令牌，中间那一跳只多一次 Redis 依赖
 * 和一次失败机会（见 docs/票据机制去掉-方案对比与改动清单-2026-11-15.md）。
 *
 * 目标页面接法（任选其一，示例见 /_content/BaseCore.Admin/extapp-integration.html）：
 *   1) postMessage（推荐）：window.addEventListener('message', e => {
 *        if (e.origin !== '外壳 origin') return;
 *        if (e.data && e.data.type === 'bc-extapp-token') { /* e.data.token *\/ }
 *      });
 *      并在加载完成后主动 parent.postMessage({type:'bc-extapp-ready'}, '外壳 origin')。
 *   2) fragment 兜底：从 location.hash 里读 Token=…。
 * 拿到令牌后：POST /api/session { token } → 服务端写加密 Cookie，之后请求自动带上。
 */

export function attach(frame, dotnet, targetOrigin, payload) {
    let disposed = false;
    let loaded = false;
    // iframe 的 load 事件可能在我们挂监听之前就已经发过了（src 在渲染时就写好，JS 是渲染后才 import 的），
    // 所以这里做两件事：
    //   · 挂完监听立刻盲投一次（对方已经就绪就直接拿到）；
    //   · 收到目标页的 bc-extapp-ready 再投一次（对方晚就绪就靠这条兜底）。
    // 用 lastPost 做 800ms 去抖，避免 ready 连发导致目标页重复处理。
    let lastPost = 0;

    const postToken = () => {
        if (disposed || !frame || !frame.contentWindow) {
            return;
        }

        const now = Date.now();
        if (now - lastPost < 800) {
            return;
        }

        lastPost = now;
        try {
            // targetOrigin 必须是具体的 origin（不能是 '*'），否则等于把令牌广播给任何被导航过去的页面
            frame.contentWindow.postMessage(
                {
                    type: 'bc-extapp-token',
                    token: payload.token,
                    menu: payload.menu,
                    issuedAt: payload.issuedAt
                },
                targetOrigin);
        } catch (err) {
            // 目标还没 ready 或跨域限制，等 ready 消息再投一次即可，这里不打断页面
        }
    };

    const onLoad = () => {
        if (disposed) {
            return;
        }
        loaded = true;
        postToken();
        dotnet.invokeMethodAsync('OnFrameLoaded').catch(() => { });
    };

    const onMessage = (event) => {
        if (disposed || event.source !== frame.contentWindow) {
            return;
        }
        // 只接受目标 origin 的 ready 握手；event.origin 是发送时快照，所以还要求 source 是本 iframe
        if (targetOrigin !== '*' && event.origin !== targetOrigin) {
            return;
        }
        if (event.data && event.data.type === 'bc-extapp-ready') {
            postToken();
        }
    };

    const timer = window.setTimeout(() => {
        if (disposed || loaded) {
            return;
        }
        // 12 秒没 load：多半是被 X-Frame-Options / CSP frame-ancestors 拦了，或站点连不上
        dotnet.invokeMethodAsync('OnFrameTimeout').catch(() => { });
    }, 12000);

    frame.addEventListener('load', onLoad);
    window.addEventListener('message', onMessage);

    // 盲投一次：覆盖“load 已经过去、目标页也已经就绪”的常见情形
    postToken();

    return {
        dispose() {
            disposed = true;
            window.clearTimeout(timer);
            frame.removeEventListener('load', onLoad);
            window.removeEventListener('message', onMessage);
        }
    };
}
