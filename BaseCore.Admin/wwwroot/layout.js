// 新标签页打开：走「程序点一下 <a target=_blank rel=noopener>」这条路。
// 为什么不用 window.open(url, '_blank', 'noopener') 再判空：带 noopener 时 Chrome（以及按规范实现的其他
// 浏览器）**无论开没开成功都返回 null**，于是正常打开了也会误报「被浏览器拦截了」——2026-11-16 的
// 大屏按钮就是这条假警报；程序触发的 <a> 点击也不会被弹窗拦截器拦，所以根本不用再判拦截。
// 做成全局函数（而不是某个对象的方法）：bcLayout / bcHomeSearch / bcReportView 都要用，
// 挂在某个命名空间下时很容被调用方写成别的命名空间（2026-11-16 就因此报过
// 「window.bcLayout.openUrlInNewTab is not a function」，直接把交互连接打挂）。
window.bcOpenUrlInNewTab = function (url) {
    try {
        var link = document.createElement('a');
        link.href = url;
        link.target = '_blank';
        link.rel = 'noopener noreferrer';
        link.style.display = 'none';
        document.body.appendChild(link);
        link.click();
        link.remove();
        return true;
    } catch (e) {
        return false;
    }
};

// 首帧主题：服务端把用户偏好写在 [data-bc-theme] 上（后台 .bc-admin 用个人设置、登录页固定 light），
// 这段静态脚本读出来交给 window.bcTheme.apply。
// 为什么不在 MainLayout / LoginLayout 的 <HeadContent> 里写 <script>：HeadContent 是交互式渲染的，
// Blazor 插 head 片段走 insertMarkup → 用 innerHTML 造节点再 appendChild，片段里带 <script> 时浏览器抛
//   Uncaught SyntaxError: Failed to execute 'appendChild' on 'Node': Invalid or unexpected token
// DOM 补丁被打断、电路随后被断（控制台跟着报 Connection disconnected with error 'Server returned an error on close'），
// 表现是「语音录完点停止没反应、再点也没反应」。所以动态值一律走数据属性 + 静态脚本。
(function () {
    function applyThemeFromDom() {
        var host = document.querySelector('[data-bc-theme]');
        if (!host || !window.bcTheme) { return; }
        var mode = (host.getAttribute('data-bc-theme') || '').trim();
        if (!mode) { return; }
        try { window.bcTheme.apply(mode); } catch (error) { /* 主题只是外观，失败不打断页面 */ }
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', applyThemeFromDom);
    } else {
        applyThemeFromDom();
    }
})();

// 布局级浏览器端小工具（window.bcLayout）
// 背景：.bc-content 是布局里持久存在的滚动容器，SPA 切换页签时 Blazor 只替换它的子内容，
// 不会重置 scrollTop —— 上一页滚动过之后切到别的页签，新页会以“已经滚下去”的形态出现，
// 表现为整块界面上移（和“基础数据页签切换时界面整体上移”的现象一致）。
window.bcLayout = {
    // 把内容区滚动位置归零（导航完成后调用）
    resetContentScroll: function () {
        var el = document.querySelector('.bc-content');
        if (el && el.scrollTop !== 0) {
            el.scrollTop = 0;
        }
        return true;
    },

    // 判断一个元素里的文字有没有被 CSS 截断（-webkit-line-clamp / 省略号）
    // 供“提示条过长时给个『全文』入口”用：按实际排版结果判断，比按字数猜可靠
    isClamped: function (el) {
        if (!el) {
            return false;
        }
        return el.scrollHeight > el.clientHeight + 1;
    }
};

// 说明浮层（InfoHint 的 .bc-info-pop）的「点外面就关」。
// 开关状态在组件里（_open），所以这里要把“点到了外面”这件事回传给 Blazor：
// 用 document 捕获阶段的 pointerdown，判定点击是否落在 .bc-info 之内，落在外面才关。
// 为什么不用遮罩层：感叹号常常排在标题栏/表格工具栏里，遮罩会把同一行的按钮盖住，
// 想点「保存」就得先点一次遮罩，等于多一次点击。
// 也不监听 click：pointerdown 更早，且不会因为浮层里的点击被 stopPropagation 挡住。
window.bcInfo = {
    // 浮层摆位：默认贴在感叹号右下方，但靠右边/靠底部的感叹号会把浮层挤出视口
    // （现象：页面多出一条横向滚动条、文字下沿被裁掉）。这里按可用空间翻边：
    //   右侧放不下 → 贴右边缘对齐（加 .bc-info-pop-left）
    //   下方放不下 → 优先翻到上方（加 .bc-info-pop-top），上方也放不下就限高、浮层内部纵向滚动
    place: function (el) {
        if (!el) {
            return false;
        }

        var pop = el.querySelector('[data-info-pop]');
        if (!pop) {
            return false;
        }

        var pad = 8;

        var apply = function () {
            var vw = window.innerWidth || document.documentElement.clientWidth;
            var vh = window.innerHeight || document.documentElement.clientHeight;

            pop.classList.remove('bc-info-pop-left', 'bc-info-pop-top');
            pop.style.maxHeight = '';
            pop.style.maxWidth = '';
            pop.style.marginLeft = '0px';

            var host = el.getBoundingClientRect();

            // 1) 横向：右边放不下就整体左移（保持贴着感叹号），左移也放不下才收窄宽度
            var rect = pop.getBoundingClientRect();
            if (rect.right > vw - pad) {
                var shift = Math.min(rect.right - (vw - pad), Math.max(0, host.left - pad));
                if (shift > 0) {
                    pop.style.marginLeft = -shift + 'px';
                }

                rect = pop.getBoundingClientRect();
                if (rect.right > vw - pad) {
                    pop.style.maxWidth = Math.max(220, vw - pad * 2) + 'px';
                    rect = pop.getBoundingClientRect();
                    if (rect.left < pad) {
                        pop.style.marginLeft = (parseFloat(pop.style.marginLeft) || 0) + (pad - rect.left) + 'px';
                    }
                }
            }

            // 2) 纵向：下方放不下优先翻到上方，上方也放不下就限高、浮层内部纵向滚动
            rect = pop.getBoundingClientRect();
            if (rect.bottom > vh - pad) {
                var below = vh - host.bottom - pad;
                var above = host.top - pad;
                if (above > below && above > 140) {
                    pop.classList.add('bc-info-pop-top');
                    rect = pop.getBoundingClientRect();
                    if (rect.top < pad) {
                        pop.style.maxHeight = Math.max(120, rect.height - (pad - rect.top)) + 'px';
                    }
                } else {
                    pop.style.maxHeight = Math.max(120, below) + 'px';
                }
            }
        };

        // 先量一次，再在下一帧量一次：浮层刚插进来时字体/滚动条可能还没定，
        // 只量一次会出现「横着挤出去 / 下沿被裁」的老问题。
        apply();
        if (window.requestAnimationFrame) {
            window.requestAnimationFrame(apply);
        }

        return true;
    },

    // 打开时挂监听；同一个元素重复打开会先摘掉旧的，避免监听叠加
    watchDismiss: function (el, dotNetRef) {
        if (!el || !dotNetRef) {
            return false;
        }

        window.bcInfo.unwatchDismiss(el);

        var close = function () {
            window.bcInfo.unwatchDismiss(el);
            try {
                dotNetRef.invokeMethodAsync('CloseFromOutside');
            } catch (e) {
                // 组件已释放（页面切走）：忽略
            }
        };

        var onPointerDown = function (ev) {
            var target = ev.target;
            // 点在感叹号按钮或浮层文字里：交回组件自己处理（按钮负责切换，浮层里点哪都不该关）
            if (target && el.contains(target)) {
                return;
            }
            close();
        };

        var onKeyDown = function (ev) {
            if (ev.key === 'Escape') {
                close();
            }
        };

        el.__bcInfoPointerDismiss = onPointerDown;
        el.__bcInfoKeyDismiss = onKeyDown;
        document.addEventListener('pointerdown', onPointerDown, true);
        document.addEventListener('keydown', onKeyDown, true);
        return true;
    },

    // 收起或组件销毁时摘掉监听
    unwatchDismiss: function (el) {
        if (!el) {
            return false;
        }
        if (el.__bcInfoPointerDismiss) {
            document.removeEventListener('pointerdown', el.__bcInfoPointerDismiss, true);
            el.__bcInfoPointerDismiss = null;
        }
        if (el.__bcInfoKeyDismiss) {
            document.removeEventListener('keydown', el.__bcInfoKeyDismiss, true);
            el.__bcInfoKeyDismiss = null;
        }
        return true;
    }
};

// 顶栏消息铃铛（MessageCenterBell 的 .bc-msg-panel）的「点别处就收起来」。
// 面板是一个普通浮层、没有遮罩：不监听 outside 时它只能再点一次铃铛才关，
// 用户点页面其它地方会以为它已经收了（现象：点菜单/表格后浮层还压在内容上）。
// 判定与 bcInfo 一致（document 捕获阶段 pointerdown + Esc），原因也一致：
//   pointerdown 比 click 更早，且不会被面板里按钮的 click 处理挡住；
//   落在 .bc-msg-bell 之内一律不管——铃铛按钮自己负责开/合，面板里的消息项、「全部已读」各管各的。
window.bcBell = {
    watch: function (el, dotNetRef) {
        if (!el || !dotNetRef) {
            return false;
        }

        window.bcBell.unwatch(el);

        var close = function () {
            window.bcBell.unwatch(el);
            try {
                dotNetRef.invokeMethodAsync('CloseFromOutside');
            } catch (e) {
                // 组件已释放（切页/登出）：忽略
            }
        };

        var onPointerDown = function (ev) {
            var target = ev.target;
            if (target && el.contains(target)) {
                return;
            }
            close();
        };

        var onKeyDown = function (ev) {
            if (ev.key === 'Escape') {
                close();
            }
        };

        el.__bcBellPointerDismiss = onPointerDown;
        el.__bcBellKeyDismiss = onKeyDown;
        document.addEventListener('pointerdown', onPointerDown, true);
        document.addEventListener('keydown', onKeyDown, true);
        return true;
    },

    unwatch: function (el) {
        if (!el) {
            return false;
        }
        if (el.__bcBellPointerDismiss) {
            document.removeEventListener('pointerdown', el.__bcBellPointerDismiss, true);
            el.__bcBellPointerDismiss = null;
        }
        if (el.__bcBellKeyDismiss) {
            document.removeEventListener('keydown', el.__bcBellKeyDismiss, true);
            el.__bcBellKeyDismiss = null;
        }
        return true;
    }
};

// 详情弹窗长文本的「复制」：Clipboard API 优先，非安全上下文（http + 非 localhost）
// 或浏览器拒绝写剪贴板时退回隐藏 textarea + execCommand，两条路都失败返回 false，
// 由 Blazor 侧提示用户手动选中复制——不要静默失败。
window.bcDetail = {
    copy: function (text) {
        if (!text) {
            return false;
        }

        function fallback(value) {
            try {
                var area = document.createElement('textarea');
                area.value = value;
                area.setAttribute('readonly', '');
                area.style.position = 'fixed';
                area.style.top = '-1000px';
                area.style.opacity = '0';
                document.body.appendChild(area);
                area.select();
                var ok = document.execCommand('copy');
                document.body.removeChild(area);
                return ok;
            } catch (e) {
                return false;
            }
        }

        if (navigator.clipboard && window.isSecureContext) {
            return navigator.clipboard.writeText(text).then(function () {
                return true;
            }).catch(function () {
                return fallback(text);
            });
        }

        return fallback(text);
    }
};


// 为什么用 MutationObserver 克隆残影，而不是给每个组件加「正在关闭」状态：
//   1) 全站弹窗都是 .bc-modal-mask + .bc-modal 这一套（确认框、提示框、行内弹窗、表单弹窗、
//      生成流水号都算），逐个组件改造要动十几处 Razor 和它们各自的关闭路径；
//   2) Blazor 关闭弹窗时是直接把节点从 DOM 里摘掉的，CSS 根本没有「还在、但要不透明度变 0」的阶段，
//      只有等节点被摘掉的这一刻克隆一份出来，退场动画才有地方跑。
// 克隆体 pointer-events:none、挂在 body 上，动画跑完自动删除；它不属于 Blazor 的节点树，
// 组件状态不受影响，出任何异常也只是少一段退场动画。
window.bcModalFx = (function () {
    var EXIT_MS = 150;   // 与 app.css 里 bc-mask-out .14s 对齐
    var started = false;

    function spawnGhost(mask) {
        try {
            var clone = mask.cloneNode(true);
            clone.classList.add('bc-modal-ghost');
            clone.style.pointerEvents = 'none';
            document.body.appendChild(clone);
            window.setTimeout(function () {
                if (clone.parentNode) {
                    clone.parentNode.removeChild(clone);
                }
            }, EXIT_MS + 80);
        } catch (e) {
            // 克隆失败就退化成「直接消失」：功能不受影响
        }
    }

    function collectMasks(node, out) {
        if (!node || node.nodeType !== 1) {
            return;
        }
        if (node.classList && node.classList.contains('bc-modal-mask')) {
            out.push(node);
            return;
        }
        if (!node.querySelectorAll) {
            return;
        }
        var found = node.querySelectorAll('.bc-modal-mask');
        for (var i = 0; i < found.length; i++) {
            out.push(found[i]);
        }
    }

    function start() {
        if (started || !document.body) {
            return;
        }
        started = true;
        var observer = new MutationObserver(function (records) {
            for (var r = 0; r < records.length; r++) {
                var removed = records[r].removedNodes;
                for (var i = 0; i < removed.length; i++) {
                    var masks = [];
                    collectMasks(removed[i], masks);
                    for (var m = 0; m < masks.length; m++) {
                        // 残影自己也会被移除，别再给残影造残影
                        if (!masks[m].classList.contains('bc-modal-ghost')) {
                            spawnGhost(masks[m]);
                        }
                    }
                }
            }
        });
        observer.observe(document.body, { childList: true, subtree: true });
    }

    if (document.body) {
        start();
    } else {
        document.addEventListener('DOMContentLoaded', start);
    }

    return { start: start };
})();

// ===== 左侧菜单：收缩/展开 + 窄屏抽屉（window.bcSidebar）=====
// 状态为什么挂在 <html data-bc-sidebar="collapsed"> / <html data-bc-sidebar-open="1"> 上，
// 而不是放在 Blazor 组件字段里：
//   1) 布局是 prerender: true 的 —— 服务端先吐一份 HTML，首帧 HTML 里没有用户上次的选择，
//      等电路建好才加 class 的话，用户会看到侧栏「先 232px、再跳到 64px」闪一下。
//      App.razor <head> 里有一段内联脚本，在 body 解析之前就把记忆里的状态打到 <html> 上；
//   2) <html> 在 Blazor 渲染树之外，切页签 / 品牌刷新引起的重渲染不会把这个 class 抹掉。
// CSS 只认上面两个属性钩子（见 app.css「左侧菜单：收缩/展开」段），Razor 里不出现收缩状态。
window.bcSidebar = (function () {
    var STORE_KEY = 'bc.sidebar.collapsed';
    var MOBILE_QUERY = '(max-width: 900px)';
    var root = document.documentElement;

    function isMobile() {
        return !!(window.matchMedia && window.matchMedia(MOBILE_QUERY).matches);
    }

    // localStorage 在隐私模式 / 被禁用时会抛异常：读不到就当展开，写不进去就只影响记忆
    function storedCollapsed() {
        try {
            return window.localStorage.getItem(STORE_KEY) === '1';
        } catch (e) {
            return false;
        }
    }

    function storeCollapsed(value) {
        try {
            window.localStorage.setItem(STORE_KEY, value ? '1' : '0');
        } catch (e) {
            // 存不下就算了：刷新后回到默认展开，不影响当前操作
        }
    }

    function isCollapsed() {
        return root.getAttribute('data-bc-sidebar') === 'collapsed';
    }

    function isDrawerOpen() {
        return root.getAttribute('data-bc-sidebar-open') === '1';
    }

    function setCollapsed(value, persist) {
        if (value) {
            root.setAttribute('data-bc-sidebar', 'collapsed');
        } else {
            root.removeAttribute('data-bc-sidebar');
        }
        if (persist) {
            storeCollapsed(value);
        }
        if (value) {
            hideTip();
        }
        return value;
    }

    function setDrawer(open) {
        if (open) {
            root.setAttribute('data-bc-sidebar-open', '1');
        } else {
            root.removeAttribute('data-bc-sidebar-open');
        }
        return open;
    }

    // 断点来回切时对齐状态：桌面 = 记忆里的「收起」，窄屏 = 抽屉默认关着（窄屏没有「只剩图标」这回事）
    function sync() {
        if (isMobile()) {
            root.removeAttribute('data-bc-sidebar');
            setDrawer(false);
        } else {
            setDrawer(false);
            setCollapsed(storedCollapsed(), false);
        }
        return isCollapsed();
    }

    function toggle() {
        if (isMobile()) {
            return setDrawer(!isDrawerOpen());
        }
        return setCollapsed(!isCollapsed(), true);
    }

    // 侧栏收起时点一级模块（NavMenu.razor 的 ToggleGroupAsync）：先展开整条侧栏并记住这个选择
    function expand() {
        setDrawer(false);
        return setCollapsed(false, true);
    }

    // ---- 收起态图标悬浮名字 -------------------------------------------------
    // 为什么不用原生 title：侧栏菜单在 .bc-sidebar-nav（overflow:auto）里，向右溢出的浮层会被裁掉；
    // 原生 tooltip 不能定制样式、和后台整体观感也不搭。这里自己挂一个 fixed 浮标到 body 上。
    var tipEl = null;
    var tipHost = null;

    function hideTip() {
        if (tipEl && tipEl.parentNode) {
            tipEl.parentNode.removeChild(tipEl);
        }
        tipEl = null;
        tipHost = null;
    }

    function showTip(host, text) {
        if (tipHost === host && tipEl) {
            return;
        }
        hideTip();
        if (!host || !text) {
            return;
        }
        var tip = document.createElement('div');
        tip.className = 'bc-rail-tip';
        tip.textContent = text;
        document.body.appendChild(tip);
        var rect = host.getBoundingClientRect();
        tip.style.top = Math.round(rect.top + rect.height / 2) + 'px';
        tip.style.left = Math.round(rect.right + 10) + 'px';
        tipEl = tip;
        tipHost = host;
    }

    // 事件一律走 document 委托：菜单节点是 Blazor 渲染的，切页面时会整段重建，
    // 直接绑在菜单项上的监听会跟着节点一起丢。
    document.addEventListener('pointerover', function (ev) {
        if (isMobile() || !isCollapsed()) {
            return;
        }
        var target = ev.target;
        if (!target || !target.closest) {
            return;
        }
        var host = target.closest('.bc-sidebar [data-bc-tip]');
        if (host) {
            showTip(host, host.getAttribute('data-bc-tip'));
        }
    }, true);

    document.addEventListener('pointerout', function (ev) {
        if (!tipEl) {
            return;
        }
        var target = ev.target;
        var host = target && target.closest ? target.closest('.bc-sidebar [data-bc-tip]') : null;
        if (!host) {
            return;
        }
        // 在同一个图标内部移动（文字 ↔ 图标）不算离开
        if (ev.relatedTarget && host.contains(ev.relatedTarget)) {
            return;
        }
        hideTip();
    }, true);

    // 侧栏滚动 / 窗口缩放之后浮标位置就不对了，直接收掉（再 hover 会重新算）
    document.addEventListener('scroll', hideTip, true);
    window.addEventListener('resize', hideTip);

    // ---- 点击：开关按钮、遮罩、窄屏里点了菜单就收抽屉 ------------------------
    document.addEventListener('click', function (ev) {
        var target = ev.target;
        if (!target || !target.closest) {
            return;
        }

        if (target.closest('[data-bc-sidebar-toggle]')) {
            toggle();
            return;
        }

        // 遮罩点一下就收起（不拦默认行为，遮罩本身没有可点内容）
        if (target.closest('.bc-sidebar-mask')) {
            setDrawer(false);
            return;
        }

        // 窄屏抽屉：点了菜单里的链接就说明要去目标页，抽屉必须让开。
        // 只认 a（真导航），模块折叠按钮不在此列——那是想继续看子菜单，不是离开。
        if (isMobile() && isDrawerOpen() && target.closest('.bc-sidebar a')) {
            setDrawer(false);
        }
    }, false);

    // Esc 收起抽屉（键盘用户也得能关）
    document.addEventListener('keydown', function (ev) {
        // 品牌区是 div[role=button]（整块当开关用），原生 button 的 Enter/Space 浏览器已经帮它点过了，
        // 这里只补 div 的键盘触发，否则会把「键盘点一次」变成切两次。
        if ((ev.key === 'Enter' || ev.key === ' ' || ev.key === 'Spacebar') &&
            ev.target && ev.target.closest &&
            ev.target.closest('[data-bc-sidebar-toggle][role="button"]')) {
            ev.preventDefault();
            toggle();
            return;
        }
        if (ev.key === 'Escape' && isDrawerOpen()) {
            setDrawer(false);
        }
    }, false);

    // 断点切换：matchMedia 的 change 只在真正跨过 900px 时触发
    var wasMobile = isMobile();
    function onViewportChange() {
        var now = isMobile();
        if (now === wasMobile) {
            return;
        }
        wasMobile = now;
        sync();
    }

    if (window.matchMedia) {
        var mq = window.matchMedia(MOBILE_QUERY);
        if (mq.addEventListener) {
            mq.addEventListener('change', onViewportChange);
        } else if (mq.addListener) {
            mq.addListener(onViewportChange);
        }
    }

    // 脚本跑到这里时 body 已解析完（layout.js 放在 </body> 前），把状态对齐一次：
    // 窄屏下不能残留桌面态，桌面态则确认与 localStorage 一致（内联脚本可能被 CSP 之类拦掉）。
    sync();

    // ---- 跟随当前页定位菜单 -------------------------------------------------
    // 点右边页签 / 直接输地址进来时，左侧那个菜单项可能在滚动区外（菜单一多就滚下去看不见），
    // Blazor 侧（MainLayout）负责把它所在的父级分组都展开，这里只把高亮项滚进可视区。
    // 只在 .bc-sidebar-nav 内部滚，不带整页跳；已经可见就不动，避免每次切页都轻微抖一下。
    function revealActive() {
        var nav = document.querySelector('.bc-sidebar-nav');
        if (!nav) {
            return false;
        }
        var active = nav.querySelector('.bc-menu-active');
        if (!active) {
            return false;
        }
        var navRect = nav.getBoundingClientRect();
        var rect = active.getBoundingClientRect();
        var pad = 8;
        if (rect.top >= navRect.top + pad && rect.bottom <= navRect.bottom - pad) {
            return true;
        }
        var delta = rect.top - navRect.top - (nav.clientHeight - rect.height) / 2;
        var top = Math.max(0, nav.scrollTop + delta);
        if (nav.scrollTo) {
            nav.scrollTo({ top: top, behavior: 'smooth' });
        } else {
            nav.scrollTop = top;
        }
        return true;
    }

    return {
        // 供 Blazor 调用（NavMenu.razor 的 ToggleGroupAsync / IsSidebarCollapsedAsync）
        isCollapsed: isCollapsed,
        expand: expand,
        collapse: function () {
            return setCollapsed(true, true);
        },
        toggle: toggle,
        sync: sync,
        // 供 Blazor 调用（MainLayout 切页/首屏后把当前菜单滚进可视区）
        revealActive: revealActive
    };
})();

// 「会话失效」提示去重：强制下线自己时，SignalR 的 forceLogout 覆盖层（internal-socket.js）
// 与接口 401 引发的 Blazor 弹窗（MainLayout.OnSessionExpired）几乎同时到达，两边都弹就会出现两个弹窗。
// 谁先弹谁调 mark() 占位，另一条路径调 isVisible() 看到已占位就跳过。
window.bcSessionEnd = (function () {
    var marked = false;
    return {
        mark: function () { marked = true; },
        isVisible: function () {
            return marked === true
                || !!document.querySelector('[data-bc-socket-mask]')
                || !!document.querySelector('.bc-session-modal');
        }
    };
})();

// 「用户自己点了退出登录」的标记：服务端登出会顺手把本会话的所有连接踢下线（同会话其它页签确实该看到提示），
// 但本页马上整页跳去登录页，此时再弹「登录状态已失效，请重新登录」就是多余的（用户反馈的退出后冒弹窗）。
// 标记只在当前文档有效：跳走以后自然失效，不会影响下一次登录。
window.bcMarkSelfLogout = function () { window.__bcSelfLogout = true; };
window.bcIsSelfLogout = function () { return window.__bcSelfLogout === true; };

// 平台配置 · 选择模型弹窗：键盘 ↑↓ 移动高亮时，把那一行滚进可视区。
// 列表自己有滚动条（max-height），浏览器不会替我们滚，所以要按 data-model-index 找到行。
window.bcScrollAiModelIntoView = function (index) {
    var list = document.querySelector('[data-ai-model-list]');
    if (!list) { return; }
    var item = list.querySelector('[data-model-index="' + Number(index) + '"]');
    if (!item) { return; }
    if (typeof item.scrollIntoView === 'function') {
        item.scrollIntoView({ block: 'nearest' });
    }
};

// ---- 页签关闭后清掉这个页面的网格现场 -------------------------------------
// 关页签 = 这个页面的现场作废：下次再打开必须是空的查询框、重新查一次列表，
// 不能把上次输入的条件和数据行又贴出来。
// 服务端那份「页签现场」由 NavTabBar 顺手清（UiGridTabCache.RemoveByRoute），
// 这里只负责 sessionStorage 里的两份：查询条件快照 bc:grid-state:{route}|... 与行缓存 bc:grid-rows:{账号}:bc:grid-state:{route}|...
window.bcGridCache = (function () {
    function normalize(route) {
        var trimmed = String(route || '').trim();
        if (trimmed.length > 1 && trimmed.charAt(trimmed.length - 1) === '/') {
            trimmed = trimmed.substring(0, trimmed.length - 1);
        }
        return trimmed;
    }

    // 菜单里存的是 /plat/tenant，页面路由是 /admin/plat/tenant，两种都要能对上
    function variants(route) {
        var base = normalize(route);
        if (!base) {
            return [];
        }
        var list = [base];
        if (base.indexOf('/admin') === 0) {
            list.push(base.substring('/admin'.length));
        } else if (base.charAt(0) === '/') {
            list.push('/admin' + base);
        }
        return list;
    }

    return {
        // 返回清掉的条数（排查用：切页签前关掉页面，日志里能看到清了几条）
        clearRoute: function (route) {
            var prefixes = [];
            var list = variants(route);
            for (var i = 0; i < list.length; i++) {
                prefixes.push('bc:grid-state:' + list[i] + '|');
            }

            var removed = 0;
            try {
                var keys = [];
                for (var k = 0; k < sessionStorage.length; k++) {
                    keys.push(sessionStorage.key(k));
                }

                for (var j = 0; j < keys.length; j++) {
                    var key = keys[j];
                    if (!key) {
                        continue;
                    }

                    for (var p = 0; p < prefixes.length; p++) {
                        // 用 indexOf 而不是 startsWith：行缓存键前面还有 bc:grid-rows:{账号}: 一段
                        if (key.indexOf(prefixes[p]) >= 0) {
                            sessionStorage.removeItem(key);
                            removed++;
                            break;
                        }
                    }
                }
            } catch (e) {
                return 0;
            }

            return removed;
        }
    };
})();

// ---- 顶栏头像下拉 -----------------------------------------------------------
// 展开/收起交给原生 <details>（不占 Blazor 状态，点别处也不会重渲染整个布局），
// 这里只补浏览器默认没有的两条：点面板外部收起、按 Esc 收起；
// 点下拉里的「个人信息 / 退出登录」后主动收起，整页导航回来时才不会还开着。
window.bcTopbar = (function () {
    var bound = false;

    function closeAll(except) {
        var menus = document.querySelectorAll('details.bc-user-menu[open]');
        for (var i = 0; i < menus.length; i++) {
            if (menus[i] !== except) {
                menus[i].open = false;
            }
        }
    }

    function bind() {
        if (bound) {
            return;
        }

        bound = true;

        document.addEventListener('click', function (e) {
            var target = e.target;
            if (!target || typeof target.closest !== 'function') {
                closeAll(null);
                return;
            }

            var menu = target.closest('details.bc-user-menu');
            if (!menu) {
                closeAll(null);
                return;
            }

            if (target.closest('.bc-user-dropdown-item')) {
                menu.open = false;
            }
        });

        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape') {
                closeAll(null);
            }
        });
    }

    bind();

    return {
        close: function () {
            closeAll(null);
        }
    };
})();

// ---- 首页菜单搜索（HomeMenuSearch.razor） -----------------------------------
// 两个首页（/admin/home、/admin/plat/home）共用：候选面板的「点别处收起」，
// 以及搜索历史在 localStorage 里的读写。历史键由 Blazor 侧拼好传进来：
//   bc.home-search.v1:{tenant|platform}:{tenantId}:{account}
// 按作用域 + 租户 + 账号隔离，换账号登录不会看到上一个人的历史。
window.bcHomeSearch = {
    watch: function (el, dotNetRef) {
        if (!el || !dotNetRef) {
            return false;
        }

        window.bcHomeSearch.unwatch(el);

        var close = function () {
            window.bcHomeSearch.unwatch(el);
            try {
                dotNetRef.invokeMethodAsync('CloseFromOutside');
            } catch (e) {
                // 组件已释放（切页/登出）：忽略
            }
        };

        var onPointerDown = function (ev) {
            var target = ev.target;
            if (target && el.contains(target)) {
                return;
            }
            close();
        };

        var onKeyDown = function (ev) {
            if (ev.key === 'Escape') {
                close();
            }
        };

        el.__bcHomeSearchPointerDismiss = onPointerDown;
        el.__bcHomeSearchKeyDismiss = onKeyDown;
        document.addEventListener('pointerdown', onPointerDown, true);
        document.addEventListener('keydown', onKeyDown, true);
        return true;
    },

    unwatch: function (el) {
        if (!el) {
            return false;
        }
        if (el.__bcHomeSearchPointerDismiss) {
            document.removeEventListener('pointerdown', el.__bcHomeSearchPointerDismiss, true);
            el.__bcHomeSearchPointerDismiss = null;
        }
        if (el.__bcHomeSearchKeyDismiss) {
            document.removeEventListener('keydown', el.__bcHomeSearchKeyDismiss, true);
            el.__bcHomeSearchKeyDismiss = null;
        }
        return true;
    },

    // 历史以 JSON 字符串存取（Blazor 侧用 System.Text.Json 解析）。
    // 隐私模式/被禁用时 localStorage 会抛异常，这里一律吞掉：搜索本身不受影响。
    historyLoad: function (key) {
        try {
            return window.localStorage.getItem(key);
        } catch (e) {
            return null;
        }
    },

    historySave: function (key, json) {
        try {
            window.localStorage.setItem(key, json);
            return true;
        } catch (e) {
            return false;
        }
    },

    historyClear: function (key) {
        try {
            window.localStorage.removeItem(key);
            return true;
        } catch (e) {
            return false;
        }
    },

    // 菜单配成「新窗口打开」的页签：与侧栏菜单一致，不占后台页签栏
    openInNewWindow: function (href) {
        return window.bcOpenUrlInNewTab(href);
    },

    // 键盘上下移动候选项后，把当前项滚进面板可视区
    scrollActive: function () {
        var el = document.querySelector('.bc-home-search-result.is-active');
        if (el && typeof el.scrollIntoView === 'function') {
            el.scrollIntoView({ block: 'nearest' });
        }
    }
};

// ---- 报表运行页：导出文件保存 / 打印 ----
// 导出走 Blazor 侧 UiApiClient.DownloadAsync（带会话令牌），拿到字节后在这里落盘：
// 不用 <a download> 直链，避免令牌进 URL。
window.bcReportView = {
    saveFile: function (name, contentType, base64) {
        try {
            var binary = atob(base64);
            var bytes = new Uint8Array(binary.length);
            for (var i = 0; i < binary.length; i++) {
                bytes[i] = binary.charCodeAt(i);
            }

            var blob = new Blob([bytes], { type: contentType || 'application/octet-stream' });
            var url = URL.createObjectURL(blob);
            var link = document.createElement('a');
            link.href = url;
            link.download = name || 'report.xlsx';
            document.body.appendChild(link);
            link.click();
            link.remove();
            setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
        } catch (e) {
            window.alert('导出文件保存失败：' + e);
        }
    },

    print: function () {
        window.print();
    },

    // 大屏 / 独立窗口：同站新标签页打开。
    // 不要用 window.open(...) 拿到 null 就弹「被浏览器拦截」：带 noopener 时它恒为 null；
    // 也不要用某个命名空间下的方法（2026-11-16 大屏按钮就因为写成 window.bcLayout.x 而报
    // 「is not a function」把交互连接打挂）。
    openWindow: function (url) {
        return window.bcOpenUrlInNewTab(url);
    },

    closeWindow: function () {
        try { window.close(); } catch (e) { /* 非脚本打开的窗口浏览器会拒绝，忽略 */ }
    },

    requestFullscreen: function () {
        var el = document.documentElement;
        if (el.requestFullscreen) {
            el.requestFullscreen().catch(function () { /* 用户拒绝/不支持，保持原样 */ });
        }
    },

    // 报表运行页的「按报表记住」偏好：列设置/列顺序/筛选/排序/参数值。
    // 存 localStorage 而不是 sessionStorage —— 切页签、刷新、关掉浏览器再进来都还在；
    // 组件本身会被销毁（页签切换 = 重新导航），只能靠这里把它接回来。
    readPref: function (key) {
        try {
            return window.localStorage.getItem(key);
        } catch (e) {
            return null;
        }
    },

    writePref: function (key, json) {
        try {
            if (json) {
                window.localStorage.setItem(key, json);
            } else {
                window.localStorage.removeItem(key);
            }
        } catch (e) {
            /* 隐私模式或配额满：记不住偏好不影响查询 */
        }
    }
};


/**
 * 会话自愈：整页重载一次，让 Blazor 新建一个「带身份」的电路。
 *
 * 背景（真实缺陷）：登录页本身是交互式渲染的，在它上面点「继续」走的是 Blazor 增强导航，
 * 于是后台页面在**登录页那张匿名电路**里被实例化——电路的身份在创建时就固定成匿名，
 * UiSessionAccessor 拿不到会话 ID，所有界面接口都被判成未登录，界面显示空菜单并弹
 * 「登录状态已失效」，随后把**其实仍然有效**的会话整份登出。
 * Cookie 是好的，整页重载就能恢复（新电路的预渲染阶段带身份）。
 *
 * 只自愈一次：15 秒内已经重载过还失效，说明会话真的不能用，交给正常登出流程。
 * @returns {boolean} true=已经触发重载（调用方不要再弹失效窗）
 */
window.bcSessionRecover = function () {
    try {
        var key = 'bc.sessionRecoverAt';
        var last = Number(window.sessionStorage.getItem(key) || '0');
        if (last > 0 && Date.now() - last < 15000) {
            return false;
        }
        window.sessionStorage.setItem(key, String(Date.now()));
        window.location.reload();
        return true;
    } catch (e) {
        /* sessionStorage 不可用（隐私模式）：不重载，交给正常登出 */
        return false;
    }
};
