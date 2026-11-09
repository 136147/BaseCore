// Blazor 断线重连提示中文化。
//
// 背景：连接断开时 blazor.web.js 自己造一个 `<div id="components-reconnect-modal">`（id 由
// reconnectionOptions.dialogId 决定），并且**挂的是 Shadow DOM**（host.attachShadow({mode:'open'})），
// 里面的文案是框架硬编码英文：
//     show()   → "Rejoining the server..."
//     update() → "Rejoin failed... trying again in 25 seconds"
//     failed() → "Failed to rejoin.<br />Please retry or reload the page."
//   按钮     → "Retry" / "Resume"
// 因为文案在 shadow root 里，普通的 document.querySelector/文本替换（以及 CSS）都碰不到，
// 所以这里取出 host.shadowRoot，用 MutationObserver 就地翻译——框架每秒改写一次状态也不影响。
(function () {
    'use strict';

    if (window.bcReconnectZhInstalled) {
        return;
    }
    window.bcReconnectZhInstalled = true;

    const fixedMap = new Map([
        ['Rejoining the server...', '正在重新连接服务器…'],
        ['The session has been paused by the server.', '会话已被服务器暂停。'],
        ['Failed to rejoin.', '重新连接失败。'],
        ['Failed to resume the session.', '恢复会话失败。'],
        ['Please retry or reload the page.', '请重试，或重新加载页面。'],
        ['Retry', '重试'],
        ['Resume', '继续'],
        ['Attempting to reconnect...', '正在尝试重新连接…']
    ]);

    // 带秒数的倒计时文案（框架：`Rejoin failed... trying again in ${n} ${e}`）
    // 用户要求把“重新加入失败”改成“服务已断开”，更贴近断线本身而不是“重连动作失败”。
    const patterns = [
        { re: /^Rejoin failed\.\.\.\s*trying again in\s*(\d+)\s*seconds?/i, build: m => `服务已断开，${m[1]} 秒后重试…` },
        { re: /^Rejoin failed\.\.\.\s*trying again in\s*1\s*second/i, build: () => '服务已断开，1 秒后重试…' },
        { re: /^Rejoining the server\.\.\./i, build: () => '正在重新连接服务器…' },
        { re: /^Attempting to reconnect in\s*(\d+)\s*seconds?/i, build: m => `将在 ${m[1]} 秒后尝试重新连接…` }
    ];

    function translate(text) {
        const trimmed = (text || '').trim();
        if (!trimmed) {
            return null;
        }

        if (fixedMap.has(trimmed)) {
            return fixedMap.get(trimmed);
        }

        for (const item of patterns) {
            const matched = trimmed.match(item.re);
            if (matched) {
                return item.build(matched);
            }
        }

        return null;
    }

    function translateTree(root) {
        if (!root) {
            return;
        }

        const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
        let node = walker.nextNode();
        while (node) {
            const next = walker.nextNode();
            const translated = translate(node.nodeValue);
            if (translated) {
                node.nodeValue = translated;
            }
            node = next;
        }
    }

    const hookedRoots = new WeakSet();

    function hookShadowRoot(root) {
        if (!root || hookedRoots.has(root)) {
            return;
        }

        hookedRoots.add(root);
        translateTree(root);

        // 框架每秒 update() 一次（倒计时），每次都会改 innerHTML —— 跟着改回中文
        new MutationObserver(() => translateTree(root)).observe(root, {
            childList: true,
            subtree: true,
            characterData: true
        });
    }

    function sweep() {
        const host = document.getElementById('components-reconnect-modal');
        if (!host) {
            return;
        }

        // shadow root 是 open 模式，host.shadowRoot 可直接访问
        hookShadowRoot(host.shadowRoot);
    }

    // 弹窗是断线那一刻才创建/插入的，所以盯 body 的增删
    new MutationObserver(sweep).observe(document.body, { childList: true, subtree: true });

    // 兜底：宿主可能在脚本执行之后才被创建，前几秒多探几次
    let ticks = 0;
    const timer = setInterval(() => {
        sweep();
        if (++ticks > 60) {
            clearInterval(timer);
        }
    }, 200);

    sweep();
})();
