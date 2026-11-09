/*
 * 外部应用承载页的通道脚本（/admin/extapp/{code} 专用）。
 *
 * 为什么需要它：会话令牌不再拼在网址里（查询串会进服务器访问日志、Referer、外层历史）。
 * 现在传的是**一次性票据**，两张通道：
 *   · iframe 的 fragment（#Ticket=…，浏览器不会把它发给服务端）；
 *   · postMessage：目标页加载后先发一条 {type:'bc-extapp-ready'}，
 *     外壳收到后再用**目标自己的 origin**（绝不用 '*'）把 {type:'bc-extapp-ticket', ticket} 发过去。
 *
 * 票据只能用一次（服务端兑换即作废，60 秒过期），所以这里对同一张票据最多投递一次。
 *
 * 目标页面接法（任选其一，示例见 /_content/BaseCore.Admin/extapp-integration.html）：
 *   1) postMessage（推荐）：window.addEventListener('message', e => {
 *        if (e.origin !== '外壳 origin') return;
 *        if (e.data && e.data.type === 'bc-extapp-ticket') { /* e.data.ticket *\/ }
 *      });
 *      并在加载完成后主动 parent.postMessage({type:'bc-extapp-ready'}, '外壳 origin')。
 *   2) fragment 兜底：从 location.hash 里读 Ticket=…。
 * 拿到票据后：POST /api/ExtAppTicket/Exchange { ticket } → { token }，之后请求带 Authorization: Bearer {token}。
 */

export function attach(frame, dotnet, targetOrigin, payload) {
    let disposed = false;
    let loaded = false;
    // 票据一次性，但“投出去”不等于“对方收到”：iframe 的 load 事件可能在我们挂监听之前就发过了
    // （src 在渲染时就写好，JS 是渲染后才 import 的），所以这里做两件事：
    //   · 挂完监听立刻盲投一次（对方已经就绪就直接拿到）；
    //   · 收到目标页的 bc-extapp-ready 再投一次（对方晚就绪就靠这条兜底）。
    // 用 lastPost 做 800ms 去抖，避免 ready 连发导致目标页重复兑换（目标页也应忽略已兑换后的重复票据）。
    let lastPost = 0;

    const postTicket = () => {
        if (disposed || !frame || !frame.contentWindow) {
            return;
        }

        const now = Date.now();
        if (now - lastPost < 800) {
            return;
        }

        lastPost = now;
        try {
            // targetOrigin 必须是具体的 origin（不能是 '*'），否则等于把票据广播给任何被导航过去的页面
            frame.contentWindow.postMessage(
                {
                    type: 'bc-extapp-ticket',
                    ticket: payload.ticket,
                    menu: payload.menu,
                    exchangeUrl: payload.exchangeUrl,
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
        postTicket();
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
            postTicket();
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
    postTicket();

    return {
        dispose() {
            disposed = true;
            window.clearTimeout(timer);
            frame.removeEventListener('load', onLoad);
            window.removeEventListener('message', onMessage);
        }
    };
}
