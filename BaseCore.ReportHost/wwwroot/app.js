/* 报表工作台主脚本：令牌处理、接口封装、报表列表（增删改查/发布/运行）、数据集（增删改查/试运行）、
   视图切换与通用弹窗。画布设计器在 designer.js（window.ReportDesigner）。
   本文件不依赖任何框架：ReportHost 只做静态页 + 反代，鉴权仍由 BaseCore 判定。 */
(function () {
    'use strict';

    // 本脚本的挂载根（以自身地址为准）：站点根部署是 http://host:5499/，IIS 子应用下是 http://host:8888/report/。
    // 下面 api/host-info 这类取址请求不能写死站点根绝对路径，否则子应用下会打到根站点（BaseCore）去 404。
    var APP_ROOT = (function () {
        var script = document.currentScript;
        if (script && script.src) { return script.src.replace(/[^/]*$/, ''); }
        return location.origin + '/';
    })();

    // 站点挂载段（'' 或 '/report'）。统一入口后本服务固定挂在 /report 下，
    // 所以「SPA 内部路由」（/reports、/design、/wizard…）的地址一律要先拼上它，
    // 判视图时也要先把它剥掉——否则 /report/design 会被当成陌生路径、页面内跳转也会跳出子应用。
    var APP_BASE = (function () {
        try { return new URL(APP_ROOT).pathname.replace(/\/+$/, ''); } catch (error) { return ''; }
    })();

    // 当前地址在 SPA 内部的路由（去掉挂载段），供视图判定使用。
    function currentRoute() {
        var path = location.pathname || '/';
        if (APP_BASE && (path === APP_BASE || path.indexOf(APP_BASE + '/') === 0)) {
            path = path.slice(APP_BASE.length) || '/';
        }
        return path;
    }

    var RH = window.RH = {
        state: {
            token: '',
            view: 'reports',
            baseCore: '',           // BaseCore 站点地址（后端 /api/host-info 下发，用于打开运行页）
            platform: false,        // 当前令牌是否平台身份（决定运行页与管理页前缀）
            // 列表筛选条件（keyword = 编码/名称模糊框；category / layoutMode / datasetType = 快捷筛选，
            // 值原样进请求体顶层，对应搜索 DTO 自己的属性，不走 queryParams 的动态列白名单）
            reportPage: { index: 1, size: 20, total: 0, keyword: '', category: '', layoutMode: '' },
            datasetPage: { index: 1, size: 20, total: 0, keyword: '', datasetType: '' },
            reports: [],
            datasets: [],
            connections: null,
            datasetCache: null
        },
        esc: esc,
        api: api,
        toast: toast,
        setStatus: setStatus,
        openModal: openModal,
        closeModal: closeModal,
        confirm: confirmDialog,
        refresh: function () { return show(currentView()); }
    };

    var mainEl = document.getElementById('rh-main');
    var statusEl = document.getElementById('rh-status');
    var toastEl = document.getElementById('rh-toast');
    var navEl = document.getElementById('rh-nav');

    // 嵌入形态（后台点「设计 / 新建」开的新标签页）没有页头，「返回系统」原来是一个 fixed 浮层压在
    // 右上角，会盖住列表工具条（组件库 / 新建报表 / 新建看板）和设计器工具条右侧的按钮；做成占一整行
    // 又白占高度。现在把它挂进当前页签自己那一行工具条的最右边：不占额外一行，也不会遮挡任何按钮。
    var exitNode = null;

    function placeExitButton() {
        exitNode = exitNode || document.getElementById('rh-exit');
        if (!exitNode) { return; }
        if (!isEmbedded()) {
            exitNode.classList.remove('is-placed');
            return;
        }
        // 设计器 / 报表列表 / 数据集 / 组件库 / 向导各自的工具条，按优先级取第一个
        var host = document.querySelector('.rh-ds-tools')
            || document.querySelector('.bc-print-tools')
            || document.querySelector('.rh-toolbar');
        if (!host) { return; }
        exitNode.classList.add('is-placed');
        if (host.lastElementChild !== exitNode) { host.appendChild(exitNode); }
    }

    // 布局只有两类（2026-11）：「图表(1)」从来没有可用的设计入口、选它建出来的报表永远没有图；
    // 「类 Excel(3)」那套单元格模板问题太多（合并/汇总/字段绑定都别扭），已连同设计器一起删掉。
    // 存量数据在宿主启动期退回「表格」，后端也只接受 layoutMode 0/1。
    var layoutNames = { 0: '表格', 1: '画布' };
    var layoutOptions = [[0, '表格'], [1, '画布']];
    // 列表里「看板」是 LayoutMode=2 的产品叫法（画布设计器做出来的那块），筛选下拉与类型列都用这套文案，
    // 保证「选了什么」和「看到什么」一一对应（选「看板」不会筛出一堆写着「画布」的行）。
    var layoutFilterNames = { 0: '表格', 1: '看板' };
    var layoutFilterOptions = [[0, '表格'], [1, '看板']];
    var datasetTypeNames = { 0: '本地库 SQL', 1: '外部库 SQL', 2: 'HTTP 接口' };
    var datasetTypeOptions = [[0, '本地库 SQL'], [1, '外部库 SQL（复用数据库连接）'], [2, 'HTTP 接口']];
    // 工具条上的筛选下拉用短文案：一行里还挤着关键字框和「查询 / 重置」，带说明的那版会把工具条撑开换行
    var datasetTypeShortOptions = [[0, '本地库 SQL'], [1, '外部库 SQL'], [2, 'HTTP 接口']];
    var orientationOptions = [['Portrait', '纵向'], ['Landscape', '横向']];
    var componentTypeNames = { 0: '文本', 1: '表格', 2: '图表', 3: '参数', 4: '图片', 5: '分隔线', 6: '组合' };

    /* ───────── 基础工具 ───────── */

    function esc(value) {
        return String(value === null || value === undefined ? '' : value)
            .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
    }

    function setStatus(text) {
        if (statusEl) { statusEl.textContent = text || ''; }
    }

    var toastTimer = null;
    function toast(message, isError) {
        if (!toastEl) { return; }
        toastEl.textContent = message;
        toastEl.className = 'rh-toast' + (isError ? ' is-error' : '');
        toastEl.hidden = false;
        clearTimeout(toastTimer);
        toastTimer = setTimeout(function () { toastEl.hidden = true; }, isError ? 6000 : 3200);
    }

    function attr(value) { return esc(value); }

    function text(value) {
        if (value === null || value === undefined || value === '') { return '—'; }
        return esc(value);
    }

    function num(value, fallback) {
        var n = Number(value);
        return isFinite(n) ? n : (fallback === undefined ? 0 : fallback);
    }

    function formatTime(value) {
        if (!value) { return '—'; }
        var d = new Date(value);
        if (isNaN(d.getTime())) { return esc(value); }
        function pad(n) { return n < 10 ? '0' + n : String(n); }
        return d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate()) + ' ' + pad(d.getHours()) + ':' + pad(d.getMinutes());
    }

    /* ───────── 令牌 ───────── */
    // 进入方式（与打印服务一致）：{ReportHost}/design?code=xxx&embed=1#Token={JWT}
    // 令牌放 fragment（不发往服务端），落 sessionStorage 后立刻从地址里抹掉。
    // 地址里可能同时有「路由哈希」和「令牌」两个 #（如 /#/datasets#Token=xxx），
    // 所以不能整段丢给 URLSearchParams（它会把 '#Token=' 并进参数名，令牌永远取不到）。
    function readToken(text) {
        var m = /(?:^|[#&?])token=([^&#]+)/i.exec(text || '');
        if (!m || !m[1]) { return ''; }
        try { return decodeURIComponent(m[1]); } catch (error) { return m[1]; }
    }

    function stripToken(text) {
        // '#/datasets#Token=x' → '#/datasets#'，'?a=1&token=x' → '?a=1&'，再收掉结尾的分隔符
        return String(text || '')
            .replace(/([#&?])token=[^&#]*/ig, '$1')
            .replace(/[?&]+$/, '')
            .replace(/#+$/, '');
    }

    function bootstrapToken() {
        var token = readToken(location.hash) || readToken(location.search);
        if (token) {
            sessionStorage.setItem('rh.token', token);
            var hash = stripToken(location.hash);
            var search = stripToken(location.search);
            if (hash !== location.hash || search !== location.search) {
                history.replaceState(null, '', location.pathname + search + hash);
            }
        }
        return sessionStorage.getItem('rh.token') || '';
    }

    function authHeaders(extra) {
        var headers = extra || {};
        if (RH.state.token) { headers.Authorization = 'Bearer ' + RH.state.token; }
        return headers;
    }

    // 只读 JWT 载荷判断是不是平台身份（令牌真伪由 BaseCore 校验，这里只决定链接前缀）
    function detectPlatform(token) {
        try {
            var payload = token.split('.')[1];
            if (!payload) { return false; }
            var json = JSON.parse(decodeURIComponent(escape(atob(payload.replace(/-/g, '+').replace(/_/g, '/')))));
            var flag = json.IsPlatformUser || json.isPlatformUser;
            return String(flag).toLowerCase() === 'true';
        } catch (error) {
            return false;
        }
    }

    /* ───────── 嵌入形态 ───────── */
    // index.html 的 <head> 里已经判定过一次（iframe 或查询串里的 ?embed=1 / ?token=），
    // 这里只读结果：嵌入时页头由 css 隐藏，右上角只留「返回系统」。
    // 注意：`#Token=` 不算嵌入——后台 SSO 登录回来也带它，那是完整工作台。
    function isEmbedded() {
        return document.documentElement.getAttribute('data-rh-embedded') === '1';
    }

    // 嵌入形态下的站内跳转：embed=1 只在打开时的地址里，跳到 /design、/wizard、/ 就丢了，
    // 统一从这里补回去（独立形态原样返回，页头照旧显示）。
    function pageUrl(path) {
        // 先补挂载段（/report），再处理嵌入模式的 embed=1；这样独立端口与子应用下的地址形态一致。
        var target = APP_BASE + (path.charAt(0) === '/' ? path : '/' + path);
        if (!isEmbedded()) { return target; }
        var hashIndex = target.indexOf('#');
        var head = hashIndex >= 0 ? target.slice(0, hashIndex) : target;
        var tail = hashIndex >= 0 ? target.slice(hashIndex) : '';
        return head + (head.indexOf('?') >= 0 ? '&' : '?') + 'embed=1' + tail;
    }

    function adminBaseUrl() {
        return RH.state.baseCore || '';
    }

    /* 后台地址的两种形态（2026-11-28 修「/report/reports 打开只报登录失效、不跳登录页」）：
       ① 独立端口/独立域名部署 → host-info 给的是绝对地址（http://127.0.0.1:5199、http://域名）；
       ② 挂在主站点子应用下（IIS /report）→ host-info 给空串，因为主应用就在**同源的站点根**，
          写死 scheme+host 反而会在反向代理/https 下变成混合内容。空串时 `'' + '/admin/login'`
          就是正确的相对地址，所以「能不能跳后台」不能只看 baseCore 是否为空 —— 还要看本页是不是挂在子路径下。 */
    function hasAdminBase() {
        return !!adminBaseUrl() || !!APP_BASE;
    }

    // 没有可跳地址时返回空串，调用方退回「手工提示」文案
    function adminLoginUrl() {
        return hasAdminBase() ? adminBaseUrl() + '/admin/login?app=reporthost' : '';
    }

    function reportListPath() {
        return RH.state.platform ? '/admin/plat/report' : '/admin/report';
    }

    // 返回系统：与打印服务同一套动作——脚本打开的标签页能关就关，关不掉退回后台报表列表
    function backToSystem() {
        window.close();
        setTimeout(function () {
            if (window.closed) { return; }
            var base = adminBaseUrl();
            if (hasAdminBase()) {
                location.href = base + reportListPath();
            } else {
                toast('请从后台「报表管理」列表重新打开本页。', true);
            }
        }, 150);
    }

    function bindExit() {
        var exit = document.getElementById('rh-exit');
        if (!exit) { return; }
        exit.addEventListener('click', backToSystem);
    }

    // 被后台承载页（/admin/extapp/…）嵌进 iframe 时，令牌不走地址而是 postMessage 投递：
    // 先声明就绪，收到 bc-extapp-token 后落 sessionStorage 再重载（与打印服务、定时任务页一致）。
    function listenTokenFromParent() {
        window.addEventListener('message', function (event) {
            var data = event.data || {};
            if (data.type !== 'bc-extapp-token' || !data.token) { return; }
            sessionStorage.setItem('rh.token', String(data.token));
            location.reload();
        });
        try {
            window.parent.postMessage({ type: 'bc-extapp-ready', app: 'reporthost' }, '*');
        } catch (error) { /* 父页面不可达就等手动打开 */ }
    }

    /* ───────── 接口 ───────── */

    /* 会话还活着吗？后台对「没有令牌」回 401、对「令牌过期/伪造」回 403（Furion 的 AppAuthorizeHandler 走 Forbid），
       而「有令牌但没这个权限」同样是 403 —— 光看状态码分不出来。所以 403 时拿令牌问一次自己的资料：
       连 /api/UiProfile/Load 都取不到，才判定会话失效，回后台登录页；能取到就说明是权限不足，照原样报错。 */
    var sessionAlivePromise = null;
    function sessionAlive() {
        if (!RH.state.token) { return Promise.resolve(false); }
        if (sessionAlivePromise) { return sessionAlivePromise; }
        sessionAlivePromise = fetch('/api/UiProfile/Load', {
            method: 'POST',
            headers: authHeaders({ 'Content-Type': 'application/json' }),
            body: '{}'
        }).then(function (response) {
            return response.ok;
        }).catch(function () {
            return true; // 网络抖动不算会话失效，别把人踢去登录页
        });
        return sessionAlivePromise;
    }

    function toLoginOrThrow(message) {
        RH.state.token = '';
        try { sessionStorage.removeItem('rh.token'); } catch (error) { /* 隐私模式 */ }
        var login = adminLoginUrl();
        if (!login) {
            return message;
        }
        setStatus('登录已失效，正在跳转到登录页…');
        location.replace(login);
        return '登录状态已失效，正在跳转到后台登录页…';
    }

    async function api(path, body, method) {
        var res = await fetch(path, {
            method: method || 'POST',
            headers: authHeaders({ 'Content-Type': 'application/json' }),
            body: body === undefined ? undefined : JSON.stringify(body)
        });
        var raw = await res.text();
        var json = null;
        if (raw) { try { json = JSON.parse(raw); } catch (error) { json = null; } }
        if (res.status === 401 || res.status === 403) {
            /* 会话失效就别再把「请从后台列表点设计」这种死胡同文案糊在列表里（2026-11-28 用户就卡在这一句上），
               能算出后台登录地址就整页送过去——子应用形态的地址是相对路径（见 adminLoginUrl）。 */
            var alive = res.status === 401 ? false : await sessionAlive();
            if (!alive) {
                throw new Error(toLoginOrThrow('登录状态已失效：请从后台报表列表点「设计」重新打开（或带上 #Token= 令牌）。'));
            }
            throw new Error('没有权限：当前账号没有这项报表权限，请联系管理员授权。');
        }
        if (!res.ok) {
            throw new Error((json && json.message) || ('接口返回 HTTP ' + res.status + (raw ? '：' + raw.slice(0, 200) : '')));
        }
        if (json && json.succeeded === false) {
            throw new Error(json.message || '接口返回失败');
        }
        return json ? json.data : null;
    }

    function listBody(page, keyword, filters) {
        var body = {
            pageIndex: page.index,
            pageSize: page.size,
            all: false,
            queryParams: {
                filedParams: keyword
                    ? [{ filedName: 'name', filedValue: keyword, isKeyword: true, conditionalType: 1 }]
                    : []
            }
        };
        /* 快捷筛选（类别 / 类型）放请求体顶层：SysReportSearchDto.Category|LayoutMode、
           SysReportDatasetSearchDto.DatasetType 是搜索 DTO 自己的属性，服务层用 .WhereIF 拼条件；
           塞进 queryParams.filedParams 反而要过「动态列白名单」，类别这种自由文本列也没法做区间模糊。 */
        if (filters) {
            Object.keys(filters).forEach(function (key) {
                var value = filters[key];
                if (value === undefined || value === null || value === '') { return; }
                body[key] = value;
            });
        }
        return body;
    }

    /* 工具条里的筛选下拉：第一项是「全部」，其余来自枚举选项表。
       类名用 Bootstrap 的 .form-select —— 工具条本身由 app.css / workbench.css 的
       .bc-print-search 排布，自己写一套输入框会和关键字框高度对不齐。 */
    function filterSelect(id, options, value, allLabel) {
        return '<select class="form-select" id="' + id + '">'
            + '<option value="">' + esc(allLabel || '全部') + '</option>'
            + options.map(function (pair) {
                var val = Array.isArray(pair) ? pair[0] : pair.value;
                var label = Array.isArray(pair) ? pair[1] : pair.label;
                return '<option value="' + attr(val) + '"' + (String(value) === String(val) ? ' selected' : '') + '>' + esc(label) + '</option>';
            }).join('')
            + '</select>';
    }

    /* ───────── 弹窗 ───────── */

    var modalEl = null;
    var modalCleanup = null;

    function closeModal() {
        if (modalCleanup) { try { modalCleanup(); } catch (error) { /* 忽略 */ } modalCleanup = null; }
        if (modalEl && modalEl.parentNode) { modalEl.parentNode.removeChild(modalEl); }
        modalEl = null;
        document.body.classList.remove('rh-modal-open');
    }

    function openModal(options) {
        closeModal();
        var mask = document.createElement('div');
        mask.className = 'rh-modal-mask';
        mask.innerHTML = '<div class="rh-modal" role="dialog" aria-modal="true" style="width:' + (options.width || '640px') + '">'
            + '<div class="rh-modal-head"><span class="rh-modal-title">' + esc(options.title || '') + '</span>'
            + '<button type="button" class="rh-icon-btn" data-modal-close title="关闭">×</button></div>'
            + '<div class="rh-modal-body">' + (options.body || '') + '</div>'
            + '<div class="rh-modal-foot">' + (options.footer || '<button type="button" class="rh-btn" data-modal-close>关闭</button>') + '</div>'
            + '</div>';
        document.body.appendChild(mask);
        modalEl = mask;
        document.body.classList.add('rh-modal-open');

        mask.addEventListener('click', function (event) {
            if (event.target === mask && !options.sticky) { closeModal(); }
            if (event.target.closest && event.target.closest('[data-modal-close]')) { closeModal(); }
        });
        var onKey = function (event) {
            if (event.key === 'Escape' && !options.sticky) { closeModal(); }
        };
        window.addEventListener('keydown', onKey);
        modalCleanup = function () { window.removeEventListener('keydown', onKey); };

        if (options.onMount) { options.onMount(mask); }
        var firstInput = mask.querySelector('input:not([type=checkbox]),textarea,select');
        if (firstInput) { setTimeout(function () { firstInput.focus(); }, 30); }
        return mask;
    }

    function confirmDialog(message, okText, danger) {
        return new Promise(function (resolve) {
            var decided = false;
            var mask = openModal({
                title: '请确认',
                width: '440px',
                body: '<div class="rh-hint" style="line-height:1.7">' + message + '</div>',
                footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>取消</button>'
                    + '<button type="button" class="rh-btn ' + (danger ? 'rh-btn-danger' : 'rh-btn-primary') + '" data-yes>' + esc(okText || '确定') + '</button>',
                onMount: function (root) {
                    root.querySelector('[data-yes]').addEventListener('click', function () { decided = true; closeModal(); resolve(true); });
                }
            });
            var observer = function () { if (!document.body.contains(mask) && !decided) { decided = true; resolve(false); } };
            setTimeout(observer, 0);
            var timer = setInterval(function () {
                if (!document.body.contains(mask)) { clearInterval(timer); if (!decided) { decided = true; resolve(false); } }
            }, 120);
        });
    }

    /* ───────── 表单小工具 ───────── */

    function field(label, control, hint) {
        return '<label class="rh-form-row"><span class="rh-form-label">' + esc(label) + '</span>'
            + '<span class="rh-form-control">' + control + (hint ? '<span class="rh-form-hint">' + hint + '</span>' : '') + '</span></label>';
    }

    function input(name, value, options) {
        var opt = options || {};
        return '<input class="rh-input" name="' + name + '" type="' + (opt.type || 'text') + '"'
            + (opt.placeholder ? ' placeholder="' + esc(opt.placeholder) + '"' : '')
            + (opt.step ? ' step="' + opt.step + '"' : '')
            + (opt.min !== undefined ? ' min="' + opt.min + '"' : '')
            + (opt.max !== undefined ? ' max="' + opt.max + '"' : '')
            + (opt.disabled ? ' disabled' : '')
            + (opt.readonly ? ' readonly' : '')
            + ' value="' + esc(value === null || value === undefined ? '' : value) + '" />';
    }

    function textarea(name, value, rows, placeholder) {
        return '<textarea class="rh-input" name="' + name + '" rows="' + (rows || 3) + '"'
            + (placeholder ? ' placeholder="' + esc(placeholder) + '"' : '') + '>'
            + esc(value === null || value === undefined ? '' : value) + '</textarea>';
    }

    function select(name, options, value) {
        return '<select class="rh-input" name="' + name + '">'
            + options.map(function (pair) {
                var val = Array.isArray(pair) ? pair[0] : pair.value;
                var label = Array.isArray(pair) ? pair[1] : pair.label;
                return '<option value="' + attr(val) + '"' + (String(value) === String(val) ? ' selected' : '') + '>' + esc(label) + '</option>';
            }).join('') + '</select>';
    }

    function checkbox(name, checked, label) {
        return '<label class="rh-check"><input type="checkbox" name="' + name + '"' + (checked ? ' checked' : '') + ' /> ' + esc(label) + '</label>';
    }

    function formValue(root, name) {
        var el = root.querySelector('[name="' + name + '"]');
        if (!el) { return ''; }
        return el.type === 'checkbox' ? el.checked : el.value;
    }

    function formNumber(root, name, fallback) {
        var n = Number(formValue(root, name));
        return isFinite(n) ? n : fallback;
    }

    /* ───────── 背景（看板与表格报表共用一份 backgroundDef） ───────── */

    /* backgroundDef 存在报表行上，形状与画布设计器里那份完全一致：
       { mode:'default'|'image'|'none', url, fileId, fit:'cover'|'contain'|'repeat' } */
    var BG_FIT_LABELS = [['cover', '铺满（裁切）'], ['contain', '完整显示'], ['repeat', '平铺']];

    function parseBackground(raw) {
        var bg = { mode: 'default', url: '', fileId: 0, fit: 'cover' };
        if (!raw) { return bg; }
        try {
            var data = typeof raw === 'string' ? JSON.parse(raw) : raw;
            if (!data) { return bg; }
            var mode = String(data.mode || 'default').toLowerCase();
            bg.mode = (mode === 'image' || mode === 'none') ? mode : 'default';
            bg.url = typeof data.url === 'string' ? data.url : '';
            bg.fileId = Number(data.fileId) || 0;
            var fit = String(data.fit || 'cover').toLowerCase();
            bg.fit = fit === 'contain' || fit === 'repeat' ? fit : 'cover';
            if (bg.mode === 'image' && !bg.url) { bg.mode = 'default'; }
        } catch (error) { /* 脏数据按默认背景处理，不让列表页炸掉 */ }
        return bg;
    }

    /* 与 designer.js 的 backgroundCss 同一套规则：运行页/大屏/分享页都按这个铺 */
    function backgroundCssOf(bg) {
        if (!bg || bg.mode === 'none') { return 'background-image:none;'; }
        if (bg.mode !== 'image' || !bg.url) { return ''; }
        var url = "url('" + String(bg.url).replace(/["'()\\\s]/g, function (ch) { return '\\' + ch; }) + "')";
        if (bg.fit === 'repeat') {
            return 'background-image:' + url + ';background-repeat:repeat;background-size:auto;';
        }
        return 'background-image:' + url + ';background-repeat:no-repeat;background-position:center center;'
            + 'background-size:' + (bg.fit === 'contain' ? 'contain' : 'cover') + ';';
    }

    /* 图片上传要走 multipart，RH.api 只会发 JSON，这里单独一份 */
    async function uploadBackgroundFile(file, oldFileId) {
        var form = new FormData();
        form.append('file', file);
        if (oldFileId) { form.append('oldFileId', String(oldFileId)); }
        var res = await fetch('/api/File/UploadReportBackground', {
            method: 'POST',
            headers: authHeaders(),
            body: form
        });
        var json = null;
        try { json = await res.json(); } catch (error) { json = null; }
        if (res.status === 401) {
            toLoginOrThrow('登录状态已失效，正在跳转到后台登录页…');
            throw new Error('登录状态已失效，正在跳转到后台登录页…');
        }
        if (res.status === 403) { throw new Error((json && json.message) || '没有权限上传背景图，请联系管理员授权。'); }
        if (!res.ok) { throw new Error((json && json.message) || ('上传失败（HTTP ' + res.status + '）')); }
        if (!json || json.succeeded === false) { throw new Error((json && json.message) || '上传失败'); }
        return json.data;
    }

    /* 删背景图：只能删 report-bg 业务类型的文件，服务端会校验 */
    async function deleteBackgroundFile(fileId) {
        if (!fileId) { return false; }
        try { return await api('/api/File/DelReportBackground', { id: fileId }); } catch (error) { return false; }
    }

    /* 「背景」按钮：默认渐变 / 上传图片 / 无背景，三选一，保存后换图自动删旧文件 */
    function openBackgroundDialog(row) {
        if (!row) { return; }
        var current = parseBackground(row.backgroundDef);
        var draft = Object.assign({}, current);
        var uploadedFileId = 0;      // 本次弹窗里上传、还没保存的那张
        var saved = false;
        var previewEl = null;
        var hintEl = null;

        function say(text) { if (hintEl) { hintEl.textContent = text || ''; } }

        function paint() {
            if (!previewEl) { return; }
            previewEl.className = 'rh-bg-preview' + (draft.mode === 'default' ? ' is-default' : (draft.mode === 'image' ? ' is-image' : ' is-none'));
            previewEl.setAttribute('style', backgroundCssOf(draft));
        }

        function syncRadios(root) {
            root.querySelectorAll('[name="rh-bg-mode"]').forEach(function (radio) {
                radio.checked = radio.value === draft.mode;
            });
            paint();
        }

        var body = ''
            + '<p class="rh-form-hint">这一页的背景在<b>运行页、大屏、匿名分享页</b>都用同一份；看板画在背景上，表格报表整页铺。</p>'
            + '<div class="rh-bg-preview is-default" data-bg-preview></div>'
            + '<label class="rh-check"><input type="radio" name="rh-bg-mode" value="default" /> 默认背景（浅色渐变 + 细网格）</label>'
            + '<label class="rh-check"><input type="radio" name="rh-bg-mode" value="image" /> 自定义图片</label>'
            + '<label class="rh-check"><input type="radio" name="rh-bg-mode" value="none" /> 无背景（透明）</label>'
            + '<div class="rh-bg-actions">'
            + '<input type="file" accept="image/png,image/jpeg,image/webp,image/gif,image/bmp" data-bg-file hidden />'
            + '<button type="button" class="rh-btn rh-btn-sm" data-bg-pick>上传图片…</button>'
            + '<button type="button" class="rh-btn rh-btn-sm rh-btn-ghost" data-bg-reset>恢复默认背景</button>'
            + '</div>'
            + field('填充方式', select('bgfit', BG_FIT_LABELS, draft.fit))
            + '<p class="rh-form-hint" data-bg-hint></p>';

        var modal = openModal({
            title: '背景 · ' + (row.name || row.code),
            width: '520px',
            body: body,
            footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>取消</button>'
                + '<button type="button" class="rh-btn rh-btn-primary" data-ok>保存背景</button>',
            onMount: function (root) {
                previewEl = root.querySelector('[data-bg-preview]');
                hintEl = root.querySelector('[data-bg-hint]');
                syncRadios(root);

                root.querySelectorAll('[name="rh-bg-mode"]').forEach(function (radio) {
                    radio.addEventListener('change', function () {
                        if (!radio.checked) { return; }
                        draft.mode = radio.value;
                        if (draft.mode === 'image' && !draft.url) { say('还没有图片，先点「上传图片…」。'); }
                        paint();
                    });
                });

                root.querySelector('[name="bgfit"]').addEventListener('change', function (event) {
                    draft.fit = String(event.target.value || 'cover');
                    paint();
                });

                var fileEl = root.querySelector('[data-bg-file]');
                root.querySelector('[data-bg-pick]').addEventListener('click', function () { fileEl.click(); });
                fileEl.addEventListener('change', async function () {
                    var file = fileEl.files && fileEl.files[0];
                    fileEl.value = '';
                    if (!file) { return; }
                    say('上传中…');
                    try {
                        var out = await uploadBackgroundFile(file);
                        var url = out && (out.url || out.Url);
                        if (!url) { throw new Error('服务端没有返回图片地址'); }
                        if (uploadedFileId) { deleteBackgroundFile(uploadedFileId); }
                        uploadedFileId = Number(out.id || out.Id) || 0;
                        draft.url = url;
                        draft.fileId = uploadedFileId;
                        draft.mode = 'image';
                        syncRadios(root);
                        say('已上传。点「保存背景」生效；换图会删掉上一张。');
                    } catch (error) {
                        say('上传失败：' + error.message);
                    }
                });

                root.querySelector('[data-bg-reset]').addEventListener('click', function () {
                    draft.mode = 'default';
                    draft.url = '';
                    draft.fileId = 0;
                    syncRadios(root);
                    say('已改回默认背景。点「保存背景」生效。');
                });

                root.querySelector('[data-ok]').addEventListener('click', async function () {
                    var next = {
                        mode: draft.mode || 'default',
                        url: draft.mode === 'image' ? draft.url : '',
                        fileId: draft.mode === 'image' ? draft.fileId : 0,
                        fit: draft.fit || 'cover'
                    };
                    var payload = Object.assign({}, row, { backgroundDef: JSON.stringify(next) });
                    try {
                        await api('/api/SysReport/Upd', payload);
                    } catch (error) {
                        say('保存失败：' + error.message);
                        return;
                    }
                    saved = true;
                    /* 旧图等到保存成功再删：取消弹窗不能毁掉正在用的背景 */
                    if (current.fileId && current.fileId !== next.fileId) { deleteBackgroundFile(current.fileId); }
                    closeModal();
                    toast('背景已保存。');
                    loadReports();
                });
            }
        });

        /* 取消 / Esc：把本次刚上传、还没保存的那张删掉，别在文件表里留孤儿 */
        var timer = window.setInterval(function () {
            if (document.body.contains(modal)) { return; }
            window.clearInterval(timer);
            if (!saved && uploadedFileId) { deleteBackgroundFile(uploadedFileId); }
        }, 250);
    }

    /* ───────── 下拉数据 ───────── */

    async function ensureDatasets(force) {
        if (RH.state.datasets.length && !force) { return RH.state.datasets; }
        var data = await api('/api/SysReportDataset/List', listBody({ index: 1, size: 200 }, ''));
        RH.state.datasets = (data && data.datas) || [];
        return RH.state.datasets;
    }

    async function ensureConnections(force) {
        if (RH.state.connections && !force) { return RH.state.connections; }
        try {
            var data = await api('/api/SysDbConnection/List', listBody({ index: 1, size: 200 }, ''));
            RH.state.connections = (data && data.datas) || [];
        } catch (error) {
            RH.state.connections = [];
        }
        return RH.state.connections;
    }

    /* ───────── 视图切换 ───────── */

    /* 视图切换：走真实路径（/reports、/datasets…），不再用 `#/xxx` 哈希——
       和打印服务的 `/print`、/design 一致：地址栏里没有 `#`，刷新/收藏/从菜单打开都是同一个地址。
       `/` 也当作报表列表（首次打开就是这么进来的），画布设计器的独立页 /design 与向导 /wizard 优先级最高。 */
    var VIEW_PATHS = { reports: '/reports', datasets: '/datasets', components: '/components', designer: '/designer' };

    function pathOfView(view) {
        return VIEW_PATHS[view] || VIEW_PATHS.reports;
    }

    function currentView() {
        var path = currentRoute().toLowerCase().replace(/\/+$/, '') || '/';
        if (path === '/design') { return 'designer'; }
        if (path === '/wizard') { return 'wizard'; }
        if (path === '/datasets') { return 'datasets'; }
        if (path === '/components') { return 'components'; }
        if (path === '/designer') { return 'designer'; }
        // 老地址兼容：哈希路由时代是 `/#/datasets`，打开后按它定位，随后 boot 会把 `#/…` 抹掉
        var legacy = /^#\/(reports|datasets|components|designer)/i.exec(location.hash || '');
        if (legacy) { return legacy[1].toLowerCase(); }
        return 'reports';
    }

    function setActiveTab(view) {
        if (!navEl) { return; }
        Array.prototype.forEach.call(navEl.querySelectorAll('.rh-tab'), function (btn) {
            btn.classList.toggle('is-on', btn.getAttribute('data-view') === view);
        });
    }

    // 切视图＝整页跳到对应路径（每个视图都是独立 URL，打印服务也是这么切的）。
    // 地址里只保留令牌那半截 `#Token=`（SSO 登录回来时还没被读掉），旧的 `#/reports` 路由哈希丢弃。
    function goToView(view) {
        location.href = pageUrl(pathOfView(view)) + tokenHash();
    }

    function tokenHash() {
        return /^#(?:&)?Token=/i.test(location.hash || '') ? location.hash : '';
    }

    async function show(view) {
        RH.state.view = view;
        // 向导页没有对应页签，高亮「报表与看板」（它就是新建表格报表的入口）
        setActiveTab(view === 'wizard' ? 'reports' : view);
        // 离开设计器时把它的 window 级监听（快捷键 / beforeunload / 拖拽）摘掉：
        // 不摘的话回到列表页按 Delete、Ctrl+Z 仍在动画布。
        if (view !== 'designer' && window.ReportDesigner && window.ReportDesigner.destroy) {
            window.ReportDesigner.destroy();
        }
        if (view === 'designer') {
            var designerParams = new URLSearchParams(location.search);
            var code = designerParams.get('code') || '';
            // ?studio=1 = 组件工作室：不选看板也能进画布，摆好控件后「保存为组件 / 组合」
            var studio = designerParams.get('studio') === '1';
            if (!code && !studio) {
                renderEmptyDesigner();
                requestAnimationFrame(placeExitButton);
                return;
            }
            window.ReportDesigner.mount(mainEl, {
                code: code,
                studio: studio,
                api: api,
                esc: esc,
                toast: toast,
                setStatus: setStatus,
                baseCore: RH.state.baseCore,
                platform: RH.state.platform,
                // 画布设置里的背景上传/删旧图：设计器只负责界面，请求都从这里注入
                upload: uploadBackgroundFile,
                deleteBgFile: deleteBackgroundFile,
                onBack: function () { goToView(studio ? 'components' : 'reports'); }
            });
            requestAnimationFrame(placeExitButton);
            return;
        }
        if (view === 'wizard') {
            // 表格报表的四步向导：数据源 → 列设置 → 预览 → 发布（不让人手写 JSON）
            window.ReportWizard.mount(mainEl, {
                code: new URLSearchParams(location.search).get('code') || '',
                isNew: new URLSearchParams(location.search).get('new') === '1',
                api: api,
                esc: esc,
                toast: toast,
                setStatus: setStatus,
                helpers: RH,
                pageUrl: pageUrl,
                platform: RH.state.platform,
                onDone: function () { location.href = pageUrl('/'); }
            });
            requestAnimationFrame(placeExitButton);
            return;
        }
        if (view === 'components') { await loadComponents(); placeExitButton(); return; }
        if (view === 'datasets') { await loadDatasets(); } else { await loadReports(); }
        placeExitButton();
    }

    function renderEmptyDesigner() {
        setStatus('设计：未选择看板');
        mainEl.innerHTML = '<div class="rh-card"><div class="rh-card-title">报表设计</div>'
            + '<div class="rh-hint" style="margin-top:.4rem">做看板要先选一块看板（或直接带编码打开 <code>/design?code=看板编码</code>）；'
            + '只想做一个能复用的组件，点「新建组件」直接进画布设计，不用绑看板。</div>'
            + '<div class="rh-toolbar" style="margin-top:.8rem">'
            + '<button type="button" class="rh-btn rh-btn-primary" id="rh-empty-studio">新建组件（画布设计）</button>'
            + '<button type="button" class="rh-btn" id="rh-empty-pick">选择一块看板开始设计</button>'
            + '<button type="button" class="rh-btn rh-btn-ghost" id="rh-empty-reports">回到报表列表</button>'
            + '</div></div>';

        document.getElementById('rh-empty-pick').addEventListener('click', async function () {
            var picked = await chooseBoardCode({ title: '选择要设计的看板' });
            if (picked) { location.replace(pageUrl('/design?code=' + encodeURIComponent(picked)) + tokenHash()); }
        });
        document.getElementById('rh-empty-studio').addEventListener('click', function () {
            location.href = pageUrl('/design?studio=1') + tokenHash();
        });
        document.getElementById('rh-empty-reports').addEventListener('click', function () { goToView('reports'); });
    }

    // 画布设计器既可以挂在某块看板上（?code=），也可以只做组件（?studio=1，组件工作室）；
    // 所以选择题里给「选看板」与「新建组件」两个出口。只列 layoutMode === 1（画布看板）：表格报表走四步向导。
    var STUDIO_PICK = '__studio__';

    async function chooseBoardCode(options) {
        var opt = options || {};
        var boards;
        try {
            var data = await api('/api/SysReport/List', { pageIndex: 1, pageSize: 200, all: false });
            boards = ((data && data.datas) || []).filter(function (row) { return Number(row.layoutMode) === 1; });
        } catch (error) {
            toast('加载看板列表失败：' + error.message, true);
            return '';
        }
        if (!boards.length && !opt.allowStudio) {
            var goCreate = await confirmDialog('还没有看板。先回「报表与看板」新建一块看板，再进画布设计器？', '去新建看板');
            if (goCreate) { goToView('reports'); }
            return '';
        }

        var rows = boards.map(function (row) {
            return '<option value="' + attr(row.code) + '">' + esc(row.name) + '（' + esc(row.code) + '）</option>';
        }).join('') || '<option value="">（还没有看板：可以先用组件工作室）</option>';

        return new Promise(function (resolve) {
            var decided = false;
            var finish = function (value) {
                if (decided) { return; }
                decided = true;
                resolve(value);
            };
            var mask = openModal({
                title: opt.title || '选择要设计的看板',
                width: '460px',
                body: '<div class="rh-form"><div class="rh-form-row"><div class="rh-form-label">看板</div>'
                    + '<div class="rh-form-control"><select class="rh-input" id="rh-pick-board">' + rows + '</select>'
                    + '<div class="rh-form-hint">' + esc(opt.hint || '进去后可以拖组件、调属性，最后点「保存画布」。') + '</div></div></div></div>',
                footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>取消</button>'
                    + (opt.allowStudio ? '<button type="button" class="rh-btn" data-pick-studio>不选看板，新建组件</button>' : '')
                    + '<button type="button" class="rh-btn rh-btn-primary" data-pick-go>' + esc(opt.okText || '打开设计器') + '</button>',
                onMount: function (root) {
                    root.querySelector('[data-pick-go]').addEventListener('click', function () {
                        var picked = root.querySelector('#rh-pick-board').value;
                        finish(picked);
                        closeModal();
                    });
                    var studioBtn = root.querySelector('[data-pick-studio]');
                    if (studioBtn) {
                        studioBtn.addEventListener('click', function () {
                            finish(STUDIO_PICK);
                            closeModal();
                        });
                    }
                }
            });
            var timer = setInterval(function () {
                if (!document.body.contains(mask)) {
                    clearInterval(timer);
                    finish('');
                }
            }, 120);
        });
    }

    function runUrl(code) {
        var base = (RH.state.baseCore || '').replace(/\/+$/, '');
        var prefix = RH.state.platform ? '/admin/plat/report/view/' : '/admin/report/view/';
        return base + prefix + encodeURIComponent(code);
    }

    /** 大屏由本服务自己渲染（/screen/），不再回后台开页面；令牌同样走 fragment */
    function screenUrl(code) {
        return '/screen/?code=' + encodeURIComponent(code)
            + '&embed=1#Token=' + encodeURIComponent(RH.state.token || '');
    }

    /**
     * 新标签页打开：用 <a target="_blank"> 点击，而不是 window.open。
     * window.open 带 noopener 时浏览器恒返回 null，之前就是拿返回值判空导致「被拦截」的误报。
     */
    function openInNewTab(url) {
        try {
            var anchor = document.createElement('a');
            anchor.href = url;
            anchor.target = '_blank';
            anchor.rel = 'noopener noreferrer';
            anchor.style.display = 'none';
            document.body.appendChild(anchor);
            anchor.click();
            anchor.remove();
            return true;
        } catch (error) {
            return false;
        }
    }

    /* ───────── 报表列表 ───────── */

    async function loadReports() {
        var page = RH.state.reportPage;
        /* 只有「这一页还没画过」才用整页加载态；查询 / 重置 / 翻页时外壳留着，
           下面只换 tbody 与分页条，输入框不会跟着重画（以前会把工具条整体重建，闪一下还丢焦点）。 */
        if (!mainEl.querySelector('#rh-report-shell')) {
            mainEl.innerHTML = '<div class="rh-empty">正在加载报表…</div>';
        }
        try {
            var data = await api('/api/SysReport/List', listBody(page, page.keyword, {
                category: page.category,
                layoutMode: page.layoutMode
            }));
            page.total = (data && data.totalCount) || 0;
            RH.state.reports = (data && data.datas) || [];
            if (!RH.state.reports.length && page.index > 1 && page.total > 0) {
                page.index = 1;
                return loadReports();
            }
            setStatus('报表 ' + page.total + ' 条');
            renderReports();
        } catch (error) {
            setStatus('加载失败');
            var shell = mainEl.querySelector('#rh-report-shell');
            if (shell) {
                shell.querySelector('[data-rows]').innerHTML =
                    '<tr><td colspan="8" class="bc-print-empty-cell">加载报表失败：' + esc(error.message) + '</td></tr>';
            } else {
                mainEl.innerHTML = '<div class="rh-error">加载报表失败：' + esc(error.message) + '</div>';
            }
        }
    }

    /* 分页条：类名与结构照抄打印服务列表（bc-pager > 共 N 条 + 每页下拉 + 右侧按钮组），
       尺寸由 app.css 的 .bc-pager / .bc-page-size 提供，这里不再自写高度与字号。 */
    function pagerHtml(page) {
        var totalPages = Math.max(1, Math.ceil(page.total / page.size));
        return '<div class="bc-pager bc-print-pager">'
            + '<span class="bc-muted">共 ' + page.total + ' 条</span>'
            + '<label class="bc-page-size bc-print-page-size"><span>每页</span>'
            + '<select class="form-select" data-page-size>'
            + [10, 20, 50, 100].map(function (size) {
                return '<option value="' + size + '"' + (page.size === size ? ' selected' : '') + '>' + size + '</option>';
            }).join('')
            + '</select></label>'
            + '<span class="bc-print-pager-btns">'
            + '<button type="button" class="btn btn-outline-secondary btn-sm" data-page="prev"' + (page.index <= 1 ? ' disabled' : '') + '>上一页</button>'
            + '<span class="bc-muted">' + page.index + ' / ' + totalPages + '</span>'
            + '<button type="button" class="btn btn-outline-secondary btn-sm" data-page="next"' + (page.index >= totalPages ? ' disabled' : '') + '>下一页</button>'
            + '</span>'
            + '</div>';
    }

    function bindPager(root, page, reload) {
        Array.prototype.forEach.call(root.querySelectorAll('[data-page]'), function (button) {
            button.addEventListener('click', function () {
                var totalPages = Math.max(1, Math.ceil(page.total / page.size));
                if (button.getAttribute('data-page') === 'prev') { page.index = Math.max(1, page.index - 1); }
                else { page.index = Math.min(totalPages, page.index + 1); }
                reload();
            });
        });
        var sizeSelect = root.querySelector('[data-page-size]');
        if (sizeSelect) {
            sizeSelect.addEventListener('change', function () {
                page.size = Number(sizeSelect.value) || 20;
                page.index = 1;
                reload();
            });
        }
    }

    /** 表格行：查询 / 翻页只重算这一段，外壳（工具条、表头）不动 */
    function reportRowsHtml() {
        return RH.state.reports.map(function (row) {
            var published = Number(row.menuId || 0) > 0;
            var enabled = row.isEnabled !== false;
            var isBoard = Number(row.layoutMode) === 1;
            // 类型列显示真实布局（表格 / 看板），与工具条筛选下拉同一套文案：
            // 以前只分「报表 / 看板」两种，选「图表」筛出来的行上仍写着「报表」，对不上。
            var layoutLabel = layoutFilterNames[Number(row.layoutMode)] || '表格';
            return '<tr>'
                + '<td><code>' + esc(row.code) + '</code></td>'
                + '<td>' + esc(row.name) + '</td>'
                + '<td><span class="rh-badge' + (isBoard ? ' rh-badge-board' : '') + '">' + esc(layoutLabel) + '</span></td>'
                + '<td>' + text(row.category) + '</td>'
                + '<td>' + text(row.datasetName || (row.datasetId ? row.datasetId : '')) + '</td>'
                + '<td>' + (published ? '<span class="rh-badge rh-badge-on">已发布</span>' : '<span class="rh-badge">未发布</span>')
                + (enabled ? '' : ' <span class="rh-badge rh-badge-off">停用</span>') + '</td>'
                + '<td>' + formatTime(row.updatedTime || row.createdTime) + '</td>'
                + '<td class="bc-col-actions"><div class="bc-row-actions">'
                + '<button type="button" class="btn btn-primary btn-sm" data-design="' + attr(row.id) + '"'
                + ' title="' + (isBoard ? '打开画布设计器' : '打开四步设计向导') + '">'
                + (isBoard ? '设计' : '设计向导') + '</button>'
                + '<button type="button" class="btn btn-outline-secondary btn-sm" data-run="' + attr(row.code) + '" title="在后台打开运行页（带参数查询/导出）">运行</button>'
                + '<button type="button" class="btn btn-outline-secondary btn-sm" data-screen="' + attr(row.code) + '" title="大屏打开：暗色、自动刷新，适合挂到电视/投影">大屏</button>'
                + '<button type="button" class="btn btn-outline-secondary btn-sm" data-bg="' + attr(row.id) + '" title="设置这一页的背景：默认渐变 / 上传图片 / 无背景（换图自动删旧文件）">背景</button>'
                + '<button type="button" class="btn btn-outline-secondary btn-sm" data-share="' + attr(row.id) + '" title="固定分享链接：发给别人直接打开，不需要登录">分享</button>'
                + (published
                    ? '<button type="button" class="btn btn-outline-secondary btn-sm" data-unpublish="' + attr(row.id) + '">取消发布</button>'
                    : '<button type="button" class="btn btn-outline-secondary btn-sm" data-publish="' + attr(row.id) + '">发布菜单</button>')
                + '<button type="button" class="btn btn-outline-danger btn-sm" data-del="' + attr(row.id) + '">删除</button>'
                + '</div></td>'
                + '</tr>';
        }).join('');
    }

    function renderReports() {
        var page = RH.state.reportPage;
        /* 外壳已经在（查询、重置、翻页、增删改之后的重新加载）就只换 tbody 与分页条。 */
        if (mainEl.querySelector('#rh-report-shell')) { refreshReportRows(); return; }

        /* 结构与类名照抄打印服务的「打印模板」列表页（bc-print-page > bc-print-card.bc-print-list-card >
           bc-print-toolbar > bc-table-wrap > table.bc-table > bc-pager）：
           表格高度、按钮尺寸、分页排布全部由后台 app.css / workbench.css 决定，工作台不再自写一套。 */
        mainEl.innerHTML = '<div class="bc-print-page" id="rh-report-shell">'
            + '<section class="bc-print-card bc-print-list-card">'
            + '<div class="bc-print-toolbar bc-toolbar">'
            + '<div class="bc-print-search">'
            + '<input type="text" class="form-control" id="rh-keyword" placeholder="编码 / 名称" value="' + attr(page.keyword) + '" />'
            + '<input type="text" class="form-control" id="rh-category" placeholder="类别" value="' + attr(page.category) + '" />'
            + filterSelect('rh-type', layoutFilterOptions, page.layoutMode, '全部类型')
            + '<button type="button" class="btn btn-primary" id="rh-search">查询</button>'
            + '<button type="button" class="btn btn-outline-secondary" id="rh-clear">重置</button>'
            + '</div>'
            + '<div class="bc-print-tools">'
            + '<button type="button" class="btn btn-outline-secondary" id="rh-new-library" title="组件库：看板设计器里可复用的组件模板，与报表/看板平级">组件库</button>'
            + '<button type="button" class="btn btn-outline-secondary" id="rh-new-report">新建报表</button>'
            + '<button type="button" class="btn btn-success" id="rh-new-board">+ 新建看板</button>'
            + '</div></div>'
            + '<div class="bc-table-wrap bc-print-table-wrap"><table class="table table-sm table-hover bc-table bc-print-table"><thead><tr>'
            + '<th style="width:12%">编码</th><th style="width:16%">名称</th><th style="width:8%">类型</th>'
            + '<th style="width:9%">类别</th><th style="width:14%">数据集</th><th style="width:9%">状态</th>'
            + '<th style="width:12%">更新时间</th><th class="bc-col-actions" style="width:20%">操作</th>'
            + '</tr></thead><tbody data-rows></tbody></table></div>'
            + '<div data-pager></div>'
            + '</section></div>';

        var keyword = document.getElementById('rh-keyword');
        var category = document.getElementById('rh-category');
        var layoutMode = document.getElementById('rh-type');
        /* 三个筛选条件都只在「查询 / 回车 / 切换类型」时一次性写回 state 再拉数据：
           边打字边查会把每次按键都变成一次请求。 */
        function applyFilters() {
            page.keyword = keyword.value.trim();
            page.category = category.value.trim();
            /* 下拉的 value 永远是字符串，而 layoutMode 在 DTO 上是 int?：
               System.Text.Json 默认不把 "2" 绑到 int 上，直接发字符串会 400。空串保留空串（不参与筛选）。 */
            page.layoutMode = layoutMode.value === '' ? '' : Number(layoutMode.value);
            page.index = 1;
            loadReports();
        }
        document.getElementById('rh-search').addEventListener('click', applyFilters);
        [keyword, category].forEach(function (el) {
            el.addEventListener('keydown', function (event) {
                if (event.key === 'Enter') { applyFilters(); }
            });
        });
        layoutMode.addEventListener('change', applyFilters);
        document.getElementById('rh-clear').addEventListener('click', function () {
            page.keyword = '';
            page.category = '';
            page.layoutMode = '';
            page.index = 1;
            /* 外壳现在不重画了，输入框里的旧文字要自己抹掉（以前靠整页重建顺手清掉） */
            keyword.value = '';
            category.value = '';
            layoutMode.value = '';
            loadReports();
        });
        document.getElementById('rh-new-report').addEventListener('click', function () { openWizard(''); });
        document.getElementById('rh-new-board').addEventListener('click', function () { return openBoardForm(); });
        document.getElementById('rh-new-library').addEventListener('click', function () { goToView('components'); });

        placeExitButton();
        refreshReportRows();
    }

    /** 只刷新表格主体与分页条：查询、重置、翻页、增删改后的重新加载全走这里 */
    function refreshReportRows() {
        var page = RH.state.reportPage;
        var shell = mainEl.querySelector('#rh-report-shell');
        if (!shell) { return; }
        var tbody = shell.querySelector('[data-rows]');
        tbody.innerHTML = reportRowsHtml()
            || '<tr><td colspan="8" class="bc-print-empty-cell">还没有报表，点右上「新建报表」或「新建看板」开始。</td></tr>';
        var pagerHost = shell.querySelector('[data-pager]');
        pagerHost.innerHTML = pagerHtml(page);
        bindPager(pagerHost, page, loadReports);
        bindReportRowActions(tbody);
    }

    /** 行内按钮：tbody 每次都是新节点，绑定跟着新节点走（不要绑在 mainEl 上，否则会重复叠加） */
    function bindReportRowActions(root) {
        root.querySelectorAll('[data-design]').forEach(function (btn) {
            btn.addEventListener('click', function () {
                var row = findRow(RH.state.reports, btn.getAttribute('data-design'));
                if (!row) { return; }
                // 看板进画布编辑器；表格报表进四步向导
                // （列是 SQL 跑出来的，用「列设置 + 预览」比拖画布顺手）
                if (Number(row.layoutMode) === 1) {
                    location.href = pageUrl('/design?code=' + encodeURIComponent(row.code));
                } else {
                    openWizard(row.code);
                }
            });
        });
        root.querySelectorAll('[data-run]').forEach(function (btn) {
            btn.addEventListener('click', function () {
                openInNewTab(runUrl(btn.getAttribute('data-run')));
            });
        });
        root.querySelectorAll('[data-screen]').forEach(function (btn) {
            btn.addEventListener('click', function () {
                openInNewTab(screenUrl(btn.getAttribute('data-screen')));
            });
        });
        root.querySelectorAll('[data-share]').forEach(function (btn) {
            btn.addEventListener('click', function () {
                var row = findRow(RH.state.reports, btn.getAttribute('data-share'));
                if (!row) { return; }
                return openShareDialog(row);
            });
        });
        root.querySelectorAll('[data-bg]').forEach(function (btn) {
            btn.addEventListener('click', function () {
                var row = findRow(RH.state.reports, btn.getAttribute('data-bg'));
                if (!row) { return; }
                openBackgroundDialog(row);
            });
        });
        root.querySelectorAll('[data-del]').forEach(function (btn) {
            btn.addEventListener('click', function () { return deleteReport(findRow(RH.state.reports, btn.getAttribute('data-del'))); });
        });
        root.querySelectorAll('[data-publish]').forEach(function (btn) {
            btn.addEventListener('click', function () {
                return openPublishDialog(findRow(RH.state.reports, btn.getAttribute('data-publish')));
            });
        });
        root.querySelectorAll('[data-unpublish]').forEach(function (btn) {
            btn.addEventListener('click', function () { return changePublish(btn.getAttribute('data-unpublish'), false); });
        });
    }

    /* ───────── 新建看板 / 报表向导入口 ───────── */

    // 看板：先起一条 LayoutMode=2 的报表（只填名称/编码/数据集），画布内容在设计器里做
    async function openBoardForm() {
        var datasets;
        try { datasets = await ensureDatasets(); } catch (error) { toast('加载数据集失败：' + error.message, true); return; }
        var datasetOptions = datasets.map(function (item) { return [item.id, item.code + ' · ' + item.name]; });
        if (!datasetOptions.length) {
            toast('还没有数据集：先到「数据集」页新增一个，或点「新建报表」在向导第一步里建。', true);
            return;
        }

        var body = '<div class="rh-form">'
            + field('名称', input('name', '', { placeholder: '例如：销售看板' }), '显示在报表列表与左侧菜单里')
            + field('编码', input('code', '', { placeholder: '英文/数字，最长 20 位' }), '发布到菜单后菜单路径用它，保存后不能改')
            + field('数据集', select('datasetId', datasetOptions, datasetOptions[0][0]), '看板里的表格/图表组件都从它取数')
            + field('分页大小', input('pageSize', 200, { type: 'number', min: 1, max: 5000 }), '看板一次取多少行给表格组件用')
            + '</div>';

        openModal({
            title: '新建看板',
            width: '620px',
            body: body,
            footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>取消</button>'
                + '<button type="button" class="rh-btn rh-btn-primary" data-submit>创建并进画布设计</button>',
            onMount: function (root) {
                root.querySelector('[data-submit]').addEventListener('click', async function () {
                    var code = String(formValue(root, 'code') || '').trim();
                    var name = String(formValue(root, 'name') || '').trim();
                    if (!name) { toast('请填写看板名称。', true); return; }
                    if (!code) { toast('请填写看板编码。', true); return; }
                    try {
                        await api('/api/SysReport/Add', {
                            code: code,
                            name: name,
                            datasetId: Number(formValue(root, 'datasetId')) || 0,
                            layoutMode: 1,
                            pageSize: formNumber(root, 'pageSize', 200),
                            paperSize: 'A4',
                            orientation: 'Portrait',
                            canvasDef: '{"canvas":{"width":1920,"height":1080,"unit":"px","grid":8},"components":[]}',
                            isEnabled: true
                        });
                        closeModal();
                        toast('看板已创建，正在打开画布设计…');
                        location.href = pageUrl('/design?code=' + encodeURIComponent(code));
                    } catch (error) {
                        toast(error.message, true);
                    }
                });
            }
        });
    }

    // 表格报表：四步向导（数据源 → 列设置 → 预览 → 发布），不再让人手写 JSON
    function openWizard(code) {
        var url = '/wizard' + (code ? '?code=' + encodeURIComponent(code) : '?new=1');
        location.href = pageUrl(url);
    }

    /* ───────── 发布到菜单（可选父菜单） ───────── */

    async function openPublishDialog(row) {
        if (!row) { return; }
        var targets;
        try {
            targets = await api('/api/SysReport/MenuTargets', {});
        } catch (error) {
            toast('加载可挂靠菜单失败：' + error.message, true);
            return;
        }

        var options = [['', '（自动：报表管理目录）']].concat((targets || []).map(function (item) {
            var indent = Number(item.depth) > 0 ? '　└ ' : '';
            var kind = Number(item.type) === 1 ? '页签' : '目录';
            return [item.id, indent + (item.name || item.code) + '（' + kind + ' · ' + (item.code || '') + '）'];
        }));

        var body = '<div class="rh-form">'
            + field('报表', '<div class="rh-form-static">' + esc(row.name) + ' <code>' + esc(row.code) + '</code></div>')
            + field('挂到哪个菜单', select('parentMenuId', options, ''), '选一级目录（推荐：系统管理 / 报表管理）或某个页签同级；不选默认挂「报表管理」目录')
            + field('菜单名称', input('menuName', row.name || row.code, { maxlength: 20 }), '左侧菜单显示的名字，最长 20 字')
            + field('图标', input('icon', 'fa-solid fa-chart-line', { maxlength: 50 }), 'FontAwesome 图标类名，可留空用默认')
            + '</div>';

        openModal({
            title: '发布到菜单',
            width: '620px',
            body: body,
            footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>取消</button>'
                + '<button type="button" class="rh-btn rh-btn-primary" data-submit>发布</button>',
            onMount: function (root) {
                root.querySelector('[data-submit]').addEventListener('click', async function () {
                    var parent = String(formValue(root, 'parentMenuId') || '').trim();
                    try {
                        var result = await api('/api/SysReport/Publish', {
                            id: Number(row.id),
                            parentMenuId: parent ? Number(parent) : null,
                            menuName: String(formValue(root, 'menuName') || '').trim() || null,
                            icon: String(formValue(root, 'icon') || '').trim() || null
                        });
                        var ok = result && result.ok === true;
                        toast((result && result.message) || (ok ? '已发布到菜单。' : '发布失败。'), !ok);
                        if (ok) { closeModal(); await loadReports(); }
                    } catch (error) {
                        toast(error.message, true);
                    }
                });
            }
        });
    }

    function findRow(rows, id) {
        var key = String(id);
        for (var i = 0; i < rows.length; i++) { if (String(rows[i].id) === key) { return rows[i]; } }
        return null;
    }

    async function changePublish(id, publish) {
        try {
            var result = await api(publish ? '/api/SysReport/Publish' : '/api/SysReport/Unpublish', { id: Number(id) });
            var ok = result && result.ok === true;
            toast((result && result.message) || (ok ? '操作成功。' : '操作失败。'), !ok);
            if (ok) { await loadReports(); }
        } catch (error) {
            toast(error.message, true);
        }
    }

    /* ───────── 分享链接（匿名可看，固定地址） ───────── */

    /** 分享弹窗：一个报表一条固定地址（/s/{token}），与后台「报表管理 → 分享」写的是同一张表 */
    async function openShareDialog(row) {
        var reportId = Number(row.id);
        if (!reportId) { toast('报表主键为空，无法生成分享链接。', true); return; }
        var share;
        try {
            share = await api('/api/SysReportShare/Ensure', { reportId: reportId });
        } catch (error) {
            toast('生成分享链接失败：' + error.message, true);
            return;
        }
        if (!share) { toast('生成分享链接失败：接口没有返回数据。', true); return; }
        renderShareDialog(reportId, share);
    }

    function renderShareDialog(reportId, share) {
        // 每次重新 openModal：openModal 会先关掉上一个，服务端返回的新状态直接整块重画，不用做局部更新
        return openModal({
            title: '分享链接 · ' + esc(share.reportName || ''),
            width: '720px',
            body: '<div class="rh-share">'
                + '<div class="rh-hint" style="line-height:1.7">固定地址：拿到链接的人直接打开就能看，<b>不需要登录，也不需要授权</b>。'
                + '点「重置地址」换一个新的，旧链接立即失效。</div>'
                + '<div class="rh-share-row">'
                + '<input type="text" class="form-control" id="rh-share-url" readonly value="' + attr(share.url || '') + '" />'
                + '<button type="button" class="rh-btn rh-btn-ghost" id="rh-share-copy">复制</button>'
                + '<button type="button" class="rh-btn rh-btn-ghost" id="rh-share-open">打开</button>'
                + '</div>'
                + '<div class="rh-share-meta">状态：<b>' + (share.enabled ? '可访问' : '已停用') + '</b>'
                + ' · 访问次数：<b>' + Number(share.accessCount || 0) + '</b>'
                + ' · 最近访问：' + (share.lastAccessTime ? esc(formatTime(share.lastAccessTime)) : '—') + '</div>'
                + '<div class="rh-hint rh-share-warn" style="line-height:1.7">匿名访问按报表绑定的数据集全量取数，'
                + '<b>不套用行级 / 列级权限规则</b>；看板里组件引用的数据集同理。含敏感数据的报表请先停用。</div>'
                + '</div>',
            footer: '<button type="button" class="rh-btn rh-btn-ghost" data-share-toggle>' + (share.enabled ? '停用链接' : '启用链接') + '</button>'
                + '<button type="button" class="rh-btn rh-btn-danger" data-share-reset>重置地址</button>'
                + '<button type="button" class="rh-btn rh-btn-primary" data-modal-close>关闭</button>',
            onMount: function (root) {
                var urlInput = root.querySelector('#rh-share-url');
                root.querySelector('#rh-share-copy').addEventListener('click', function () { copyShareUrl(urlInput); });
                root.querySelector('#rh-share-open').addEventListener('click', function () { openInNewTab(share.url); });
                root.querySelector('[data-share-toggle]').addEventListener('click', function () {
                    return shareSetEnabled(reportId, !share.enabled);
                });
                root.querySelector('[data-share-reset]').addEventListener('click', function () { return shareReset(reportId); });
            }
        });
    }

    async function shareSetEnabled(reportId, enabled) {
        try {
            var next = await api('/api/SysReportShare/SetEnabled', { reportId: reportId, enabled: enabled });
            if (!next) { toast('操作失败：接口没有返回数据。', true); return; }
            toast(enabled ? '分享链接已启用。' : '分享链接已停用，链接现在打不开了。');
            renderShareDialog(reportId, next);
        } catch (error) {
            toast('操作失败：' + error.message, true);
        }
    }

    async function shareReset(reportId) {
        var ok = await confirmDialog('重置后旧链接立即失效，已经发出去的地址就打不开了。确定换新地址吗？', '重置', true);
        if (!ok) { return; }
        try {
            var next = await api('/api/SysReportShare/Reset', { reportId: reportId });
            if (!next) { toast('重置失败：接口没有返回数据。', true); return; }
            toast('已换新地址，旧链接立即失效。');
            renderShareDialog(reportId, next);
        } catch (error) {
            toast('重置失败：' + error.message, true);
        }
    }

    function copyShareUrl(input) {
        if (!input || !input.value) { return; }
        var done = function () { toast('链接已复制。'); };
        var fallback = function () {
            // 剪贴板 API 在内嵌 iframe / 非安全上下文会被拒；退回「选中 + execCommand」，再不行提示手动复制
            try {
                input.removeAttribute('readonly');
                input.select();
                var ok = document.execCommand('copy');
                input.setAttribute('readonly', 'readonly');
                if (ok) { done(); return; }
            } catch (error) { /* 落到下面的提示 */ }
            input.select();
            toast('已选中链接，请按 Ctrl+C 复制。', true);
        };
        if (navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(input.value).then(done, fallback);
        } else {
            fallback();
        }
    }

    /* presetLayout：新建时的默认布局（不传就按 2 画布；看板/表格之外没有第三种布局了） */
    async function openReportForm(row, presetLayout) {
        var editing = !!row;
        var datasets;
        try { datasets = await ensureDatasets(); } catch (error) { toast('加载数据集失败：' + error.message, true); return; }
        var data = row || {
            code: '', name: '', category: '', datasetId: datasets.length ? datasets[0].id : '',
            layoutMode: presetLayout === undefined ? 2 : presetLayout, pageSize: 50, paperSize: 'A4', orientation: 'Portrait', paramDef: '', remark: '', isEnabled: true
        };
        var datasetOptions = datasets.map(function (item) { return [item.id, item.code + ' · ' + item.name]; });
        if (!datasetOptions.length) { datasetOptions = [['', '（还没有数据集，请先到「数据集」新增）']]; }

        var body = '<div class="rh-form">'
            + field('编码', input('code', data.code, { placeholder: '英文/数字，最长 20 位', readonly: editing, disabled: editing }), editing ? '编码保存后不能改（发布到菜单的路径用它）' : '编码用于发布后的菜单路径，最长 20 位')
            + field('名称', input('name', data.name, { placeholder: '显示在列表与菜单里' }))
            + field('类别', input('category', data.category, { placeholder: '可选，例如：销售/运营' }))
            + field('数据集', select('datasetId', datasetOptions, data.datasetId))
            + field('默认布局', select('layoutMode', layoutOptions, data.layoutMode), '看板布局由「设计」维护；改成表格布局后画布内容会被搁置（切回看板还在）')
            + field('分页大小', input('pageSize', data.pageSize, { type: 'number', min: 1, max: 500 }))
            + field('纸张', '<div class="rh-row2">' + input('paperSize', data.paperSize, { placeholder: 'A4' })
                + select('orientation', orientationOptions, data.orientation) + '</div>')
            + field('参数定义', textarea('paramDef', data.paramDef, 4, '[{"name":"beginDate","label":"注册日期","type":3,"endName":"endDate","quickRange":"last7"}]'),
                'JSON 数组：type 0文本 1整数 2小数 3日期 4日期时间 5单选 6多选 7布尔；endName 表示成对的日期区间')
            + field('备注', input('remark', data.remark, { placeholder: '可选' }))
            + field('启用', checkbox('isEnabled', data.isEnabled !== false, '启用（停用后运行页会提示报表已停用）'))
            + '</div>';

        var mask = openModal({
            title: editing ? ('编辑报表 · ' + esc(data.code)) : '新建报表',
            width: '680px',
            body: body,
            footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>取消</button>'
                + '<button type="button" class="rh-btn rh-btn-primary" data-submit>保存</button>',
            onMount: function (root) { root.querySelector('[data-submit]').addEventListener('click', submit); }
        });

        async function submit() {
            var code = String(formValue(mask, 'code') || '').trim();
            var name = String(formValue(mask, 'name') || '').trim();
            if (!code) { toast('请填写报表编码。', true); return; }
            if (name.length === 0) { toast('请填写报表名称。', true); return; }
            var payload = {
                code: code,
                name: name,
                category: String(formValue(mask, 'category') || '').trim(),
                datasetId: Number(formValue(mask, 'datasetId')) || 0,
                layoutMode: Number(formValue(mask, 'layoutMode')) || 0,
                pageSize: formNumber(mask, 'pageSize', 50),
                paperSize: String(formValue(mask, 'paperSize') || 'A4').trim() || 'A4',
                orientation: String(formValue(mask, 'orientation') || 'Portrait'),
                paramDef: String(formValue(mask, 'paramDef') || '').trim() || null,
                remark: String(formValue(mask, 'remark') || '').trim(),
                isEnabled: formValue(mask, 'isEnabled') === true
            };
            try {
                if (editing) {
                    payload.id = data.id;
                    await api('/api/SysReport/Upd', payload);
                    toast('报表已保存。');
                } else {
                    await api('/api/SysReport/Add', payload);
                    toast('报表已创建。');
                }
                closeModal();
                await loadReports();
                if (!editing && layoutNames[payload.layoutMode] === '画布') {
                    RH.state.datasets = [];
                }
            } catch (error) {
                toast(error.message, true);
            }
        }
    }

    async function duplicateReport(row) {
        if (!row) { return; }
        var baseCode = String(row.code || 'report').slice(0, 13);
        var newCode = baseCode + '_c' + String(Date.now()).slice(-4);
        var payload = {
            code: newCode.slice(0, 20),
            name: String(row.name || row.code) + ' 副本',
            category: row.category || '',
            datasetId: row.datasetId,
            layoutMode: row.layoutMode,
            columnDef: row.columnDef || null,
            chartDef: row.chartDef || null,
            canvasDef: row.canvasDef || null,
            paramDef: row.paramDef || null,
            pageSize: row.pageSize || 50,
            paperSize: row.paperSize || 'A4',
            orientation: row.orientation || 'Portrait',
            remark: row.remark || '',
            isEnabled: row.isEnabled !== false
        };
        try {
            await api('/api/SysReport/Add', payload);
            toast('已复制为「' + payload.name + '」。');
            await loadReports();
        } catch (error) {
            toast('复制失败：' + error.message, true);
        }
    }

    async function deleteReport(row) {
        if (!row) { return; }
        var ok = await confirmDialog('确定删除报表「' + esc(row.name || row.code) + '」？<br>'
            + '<span class="rh-hint">已发布到菜单的会一并下线；收藏与订阅也会一起清掉，删除后不可恢复。</span>', '删除', true);
        if (!ok) { return; }
        try {
            await api('/api/SysReport/Dels', { ids: [Number(row.id)] });
            toast('已删除。');
            await loadReports();
        } catch (error) {
            toast('删除失败：' + error.message, true);
        }
    }

    /* ───────── 数据集 ───────── */

    async function loadDatasets() {
        var page = RH.state.datasetPage;
        /* 同报表列表：外壳画过之后不再重画，查询 / 重置 / 翻页只换 tbody 与分页条 */
        if (!mainEl.querySelector('#rh-dataset-shell')) {
            mainEl.innerHTML = '<div class="rh-empty">正在加载数据集…</div>';
        }
        try {
            var data = await api('/api/SysReportDataset/List', listBody(page, page.keyword, { datasetType: page.datasetType }));
            page.total = (data && data.totalCount) || 0;
            RH.state.datasets = (data && data.datas) || [];
            setStatus('数据集 ' + page.total + ' 条');
            renderDatasets();
        } catch (error) {
            setStatus('加载失败');
            var shell = mainEl.querySelector('#rh-dataset-shell');
            if (shell) {
                shell.querySelector('[data-rows]').innerHTML =
                    '<tr><td colspan="9" class="bc-print-empty-cell">加载数据集失败：' + esc(error.message) + '</td></tr>';
            } else {
                mainEl.innerHTML = '<div class="rh-error">加载数据集失败：' + esc(error.message) + '</div>';
            }
        }
    }

    /** 表格行：查询 / 翻页只重算这一段 */
    function datasetRowsHtml() {
        return RH.state.datasets.map(function (row) {
            var enabled = row.isEnabled !== false;
            return '<tr>'
                + '<td><code>' + esc(row.code) + '</code></td>'
                + '<td>' + esc(row.name) + '</td>'
                + '<td>' + esc(datasetTypeNames[row.datasetType] || row.datasetType) + '</td>'
                + '<td>' + text(row.dataSourceName || (row.dataSourceId ? row.dataSourceId : (Number(row.datasetType) === 0 ? '本地库' : ''))) + '</td>'
                + '<td>' + esc(row.rowLimit) + '</td>'
                + '<td>' + esc(row.timeoutSeconds) + ' 秒</td>'
                + '<td>' + (Number(row.cacheSeconds) > 0 ? esc(row.cacheSeconds) + ' 秒' : '不缓存') + '</td>'
                + '<td>' + (enabled ? '<span class="rh-badge rh-badge-on">启用</span>' : '<span class="rh-badge rh-badge-off">停用</span>') + '</td>'
                + '<td class="bc-col-actions"><div class="bc-row-actions">'
                + '<button type="button" class="btn btn-primary btn-sm" data-test="' + attr(row.id) + '">试运行</button>'
                + '<button type="button" class="btn btn-outline-secondary btn-sm" data-edit="' + attr(row.id) + '">编辑</button>'
                + '<button type="button" class="btn btn-outline-danger btn-sm" data-del="' + attr(row.id) + '">删除</button>'
                + '</div></td>'
                + '</tr>';
        }).join('');
    }

    function renderDatasets() {
        var page = RH.state.datasetPage;
        if (mainEl.querySelector('#rh-dataset-shell')) { refreshDatasetRows(); return; }

        mainEl.innerHTML = '<div class="bc-print-page" id="rh-dataset-shell">'
            + '<section class="bc-print-card bc-print-list-card">'
            + '<div class="bc-print-toolbar bc-toolbar">'
            + '<div class="bc-print-search">'
            + '<input type="text" class="form-control" id="rh-ds-keyword" placeholder="编码 / 名称" value="' + attr(page.keyword) + '" />'
            + filterSelect('rh-ds-type', datasetTypeShortOptions, page.datasetType, '全部类型')
            + '<button type="button" class="btn btn-primary" id="rh-ds-search">查询</button>'
            + '<button type="button" class="btn btn-outline-secondary" id="rh-ds-clear">重置</button>'
            + '</div>'
            + '<div class="bc-print-tools">'
            + '<button type="button" class="btn btn-success" id="rh-ds-new">+ 新建数据集</button>'
            + '</div></div>'
            + '<div class="bc-table-wrap bc-print-table-wrap"><table class="table table-sm table-hover bc-table bc-print-table"><thead><tr>'
            + '<th style="width:12%">编码</th><th style="width:15%">名称</th><th style="width:11%">类型</th>'
            + '<th style="width:14%">数据库连接</th><th style="width:8%">行数上限</th><th style="width:7%">超时</th>'
            + '<th style="width:7%">缓存</th><th style="width:8%">状态</th><th class="bc-col-actions" style="width:18%">操作</th>'
            + '</tr></thead><tbody data-rows></tbody></table></div>'
            + '<div data-pager></div>'
            + '</section></div>';

        var keyword = document.getElementById('rh-ds-keyword');
        var datasetType = document.getElementById('rh-ds-type');
        function applyFilters() {
            page.keyword = keyword.value.trim();
            // datasetType 在 DTO 上是 int?，下拉取到的 "0" 直接发会绑定失败（JsonNumberHandling 没开），转成数字
            page.datasetType = datasetType.value === '' ? '' : Number(datasetType.value);
            page.index = 1;
            loadDatasets();
        }
        document.getElementById('rh-ds-search').addEventListener('click', applyFilters);
        keyword.addEventListener('keydown', function (event) {
            if (event.key === 'Enter') { applyFilters(); }
        });
        datasetType.addEventListener('change', applyFilters);
        document.getElementById('rh-ds-clear').addEventListener('click', function () {
            page.keyword = ''; page.datasetType = ''; page.index = 1;
            /* 外壳不重画，输入框与下拉要自己清（以前靠整页重建清掉） */
            keyword.value = '';
            datasetType.value = '';
            loadDatasets();
        });
        document.getElementById('rh-ds-new').addEventListener('click', function () { return openDatasetForm(null); });

        placeExitButton();
        refreshDatasetRows();
    }

    /** 只刷新表格主体与分页条 */
    function refreshDatasetRows() {
        var page = RH.state.datasetPage;
        var shell = mainEl.querySelector('#rh-dataset-shell');
        if (!shell) { return; }
        var tbody = shell.querySelector('[data-rows]');
        tbody.innerHTML = datasetRowsHtml()
            || '<tr><td colspan="9" class="bc-print-empty-cell">还没有数据集，点右上「新建数据集」开始。</td></tr>';
        var pagerHost = shell.querySelector('[data-pager]');
        pagerHost.innerHTML = pagerHtml(page);
        bindPager(pagerHost, page, loadDatasets);
        bindDatasetRowActions(tbody);
    }

    /** 数据集行内按钮：绑到新 tbody 上，避免重复叠加 */
    function bindDatasetRowActions(root) {
        root.querySelectorAll('[data-test]').forEach(function (btn) {
            btn.addEventListener('click', function () { return testDataset(findRow(RH.state.datasets, btn.getAttribute('data-test'))); });
        });
        root.querySelectorAll('[data-edit]').forEach(function (btn) {
            btn.addEventListener('click', function () { return openDatasetForm(findRow(RH.state.datasets, btn.getAttribute('data-edit'))); });
        });
        root.querySelectorAll('[data-del]').forEach(function (btn) {
            btn.addEventListener('click', function () { return deleteDataset(findRow(RH.state.datasets, btn.getAttribute('data-del'))); });
        });
    }

    /* ───────── 数据集新增/编辑向导（三步：基础 → 验证 → 参数与其他） ─────────
       用户口径（2026-11-17）：新增数据集不要手写 JSON，得像报表向导那样先验证 SQL、
       验证通过再配参数与其他项。所以这里不再把所有字段堆在一个弹窗里：
       第一步填来源，第二步用 /api/SysReportDataset/Preview 跑一次抽样验证，第三步才配参数。 */

    var datasetWizardStepTitles = ['基础', '验证', '参数与其他'];
    var paramTypeOptions = [[0, '文本'], [1, '整数'], [2, '小数'], [3, '日期'], [4, '日期时间'], [5, '单选'], [6, '多选'], [7, '布尔']];
    var httpMethodOptions = [['GET', 'GET'], ['POST', 'POST']];
    var httpAuthOptions = [[0, '无'], [1, 'Bearer 令牌'], [2, 'Basic 账号密码'], [3, '自定义请求头']];

    /* 系统参数由服务层注入（见 ReportRunner.BuildSqlParameters），不当作报表参数让人填 */
    var systemParamNames = ['tenantid', 'tenantcode', 'userid', 'account', 'now'];

    /** 参数定义 JSON → 向导里的参数行（坏 JSON 不炸，按空处理） */
    function parseDatasetParamRows(text) {
        var list = [];
        try { list = JSON.parse(text || '[]') || []; } catch (error) { list = []; }
        if (!Array.isArray(list)) { return []; }
        return list.map(function (def) {
            var options = Array.isArray(def.options) ? def.options : [];
            return {
                name: String(def.name || '').trim(),
                label: String(def.label || '').trim(),
                type: Number(def.type) || 0,
                required: !!def.required,
                defaultValue: def.defaultValue === null || def.defaultValue === undefined ? '' : String(def.defaultValue),
                options: options.map(function (item) {
                    var value = item && item.value !== undefined ? item.value : '';
                    var label = item && item.label ? item.label : value;
                    return value === label ? String(value) : (value + '=' + label);
                }).join(', ')
            };
        }).filter(function (row) { return row.name; });
    }

    /** 接口配置 JSON → 对象（坏 JSON 不炸） */
    function parseApiConfigObject(text) {
        try {
            var parsed = JSON.parse(text || '{}');
            return parsed && typeof parsed === 'object' && !Array.isArray(parsed) ? parsed : {};
        } catch (error) {
            return {};
        }
    }

    /** 请求头 / 字段映射：对象/数组 → 向导里的行 */
    function apiHeaderRows(config) {
        var rows = [];
        var headers = config.headers || {};
        Object.keys(headers).forEach(function (name) { rows.push({ name: name, value: String(headers[name]) }); });
        return rows;
    }

    function apiFieldRows(config) {
        return (Array.isArray(config.fields) ? config.fields : []).map(function (field) {
            return {
                source: String(field.source || ''),
                target: String(field.target || ''),
                label: String(field.label || '')
            };
        });
    }

    async function openDatasetForm(row) {
        var editing = !!row;
        var connections = await ensureConnections(editing);
        var data = row || {
            code: '', name: '', datasetType: 0, dataSourceId: '', sqlText: '', apiConfig: '',
            rowLimit: 1000, timeoutSeconds: 30, cacheSeconds: 0, paramDef: '', remark: '', isEnabled: true
        };
        var connectionOptions = [['', '（本地库，不用选）']].concat(connections.map(function (item) {
            return [item.id, item.code + ' · ' + item.name];
        }));

        var savedConfig = parseApiConfigObject(data.apiConfig || '');
        var wiz = {
            step: 1,
            previewed: false,
            verifiedKey: '',
            preview: null,
            tests: [],                 // 第二步的测试参数：{ name, type, value }
            params: parseDatasetParamRows(editing ? data.paramDef : '')
        };

        var form = {
            code: data.code || '',
            name: data.name || '',
            datasetType: Number(data.datasetType) || 0,
            dataSourceId: data.dataSourceId ? String(data.dataSourceId) : '',
            sqlText: data.sqlText || '',
            url: savedConfig.url || '',
            method: (savedConfig.method || 'GET').toUpperCase(),
            dataPath: savedConfig.dataPath || '',
            body: savedConfig.body || '',
            authType: Number(savedConfig.authType) || 0,
            authHeaderName: savedConfig.authHeaderName || '',
            secret: '',
            headers: apiHeaderRows(savedConfig),
            fields: apiFieldRows(savedConfig),
            rowLimit: data.rowLimit || 1000,
            timeoutSeconds: data.timeoutSeconds || 30,
            cacheSeconds: data.cacheSeconds || 0,
            remark: data.remark || '',
            isEnabled: data.isEnabled !== false
        };

        // 编辑已有数据集时：来源没改就不用重新验证（改个名字不该被拦）；
        // 一旦改了来源字段，readStepOne 会把 previewed 复位，必须重新验证
        if (editing) {
            wiz.previewed = true;
            wiz.verifiedKey = formKey();
        }

        // 编辑已有数据集时，参数默认值直接当测试值用，验证会顺带跑通一遍真实参数
        if (editing && wiz.params.length) {
            wiz.tests = wiz.params.map(function (item) {
                return { name: item.name, type: item.type, value: item.defaultValue || '' };
            });
        }

        openModal({
            title: editing ? ('编辑数据集 · ' + data.code) : '新建数据集',
            width: '960px',
            body: '<div class="rh-form rh-form-wide" data-dataset-wizard></div>',
            footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>取消</button>',
            onMount: function (mountRoot) { renderWizard(mountRoot); }
        });

        /* ── 头部步骤条 ── */
        function stepsHtml() {
            return datasetWizardStepTitles.map(function (title, index) {
                var no = index + 1;
                var cls = 'rh-step' + (wiz.step === no ? ' is-on' : '') + (wiz.step > no ? ' is-done' : '');
                return '<div class="' + cls + '" data-goto-step="' + no + '">'
                    + '<span class="rh-step-no">' + (wiz.step > no ? '✓' : no) + '</span>'
                    + '<span class="rh-step-title">' + esc(title) + '</span></div>';
            }).join('');
        }

        function footHtml() {
            var back = wiz.step > 1 ? '<button type="button" class="rh-btn rh-btn-ghost" data-prev>上一步</button>' : '';
            var next = wiz.step < 3
                ? '<button type="button" class="rh-btn rh-btn-primary" data-next' + (wiz.step === 2 && !wiz.previewed ? ' disabled' : '') + '>下一步</button>'
                : '<button type="button" class="rh-btn rh-btn-primary" data-save>保存</button>';
            var tip = wiz.step === 2 && !wiz.previewed ? '<span class="rh-hint" style="margin-right:auto">验证通过才能进下一步</span>' : '';
            return '<div class="rh-wizard-foot" style="align-items:center">' + tip + back + next + '</div>';
        }

        /* ── 第一步：来源 ── */
        function headerRowsHtml() {
            var rows = form.headers.length ? form.headers : [{ name: '', value: '' }];
            return rows.map(function (item) {
                return '<tr data-header-row>'
                    + '<td><input class="rh-input" data-hk="name" value="' + attr(item.name) + '" placeholder="Authorization" /></td>'
                    + '<td><input class="rh-input" data-hk="value" value="' + attr(item.value) + '" placeholder="Bearer xxx" /></td>'
                    + '<td><button type="button" class="rh-btn rh-btn-sm rh-btn-danger" data-del-header>删除</button></td>'
                    + '</tr>';
            }).join('');
        }

        function fieldRowsHtml() {
            var rows = form.fields.length ? form.fields : [];
            return rows.map(function (item) {
                return '<tr data-field-row>'
                    + '<td><input class="rh-input" data-fk="source" value="' + attr(item.source) + '" placeholder="data.items" /></td>'
                    + '<td><input class="rh-input" data-fk="target" value="' + attr(item.target) + '" placeholder="amount" /></td>'
                    + '<td><input class="rh-input" data-fk="label" value="' + attr(item.label) + '" placeholder="金额" /></td>'
                    + '<td><button type="button" class="rh-btn rh-btn-sm rh-btn-danger" data-del-field>删除</button></td>'
                    + '</tr>';
            }).join('') || '<tr><td colspan="4" class="rh-empty">不配映射时按接口返回的字段直接生成列。</td></tr>';
        }

        function httpFieldsHtml() {
            return field('请求地址', input('url', form.url, { placeholder: 'https://api.example.com/orders?date={{beginDate}}' }),
                    '支持 <code>{{参数名}}</code> 占位；只允许 http / https 公网地址')
                + '<div class="rh-row2">'
                + field('请求方法', select('method', httpMethodOptions, form.method))
                + field('返回数据路径', input('dataPath', form.dataPath, { placeholder: 'data.rows；留空表示根节点就是数组' }))
                + '</div>'
                + '<div class="rh-form-row" style="align-items:flex-start"><span class="rh-form-label">请求头</span><span class="rh-form-control">'
                + '<div class="rh-table-wrap rh-table-compact"><table class="rh-table"><thead><tr>'
                + '<th style="width:38%">名称</th><th>值</th><th style="width:5rem"></th></tr></thead>'
                + '<tbody data-header-rows>' + headerRowsHtml() + '</tbody></table></div>'
                + '<button type="button" class="rh-btn rh-btn-sm" data-add-header style="margin-top:.35rem">+ 添加请求头</button>'
                + '</span></div>'
                + field('请求体', textarea('body', form.body, 5, 'POST 用，常见是 JSON；支持 {{参数}} 占位'), 'GET 可留空')
                + '<div class="rh-row2">'
                + field('认证方式', select('authType', httpAuthOptions, form.authType))
                + field('认证头名称', input('authHeaderName', form.authHeaderName, { placeholder: '自定义请求头时必填，如 X-Api-Key' }))
                + '</div>'
                + field('接口凭据', input('apiSecretInput', '', {
                    type: 'password',
                    placeholder: editing ? '已配置的密钥：留空表示沿用' : 'Bearer 令牌 / Basic 密码 / 自定义头的值，加密落库'
                }))
                + '<div class="rh-form-row" style="align-items:flex-start"><span class="rh-form-label">字段映射</span><span class="rh-form-control">'
                + '<div class="rh-table-wrap rh-table-compact"><table class="rh-table"><thead><tr>'
                + '<th>返回字段</th><th>报表字段</th><th>显示名</th><th style="width:5rem"></th></tr></thead>'
                + '<tbody data-field-rows>' + fieldRowsHtml() + '</tbody></table></div>'
                + '<button type="button" class="rh-btn rh-btn-sm" data-add-field style="margin-top:.35rem">+ 添加映射</button>'
                + '</span></div>';
        }

        function stepOneHtml() {
            return '<div class="rh-row2">'
                + field('编码', input('code', form.code, { placeholder: '英文/数字，最长 20 位', readonly: editing, disabled: editing }),
                    editing ? '编码保存后不能改' : '最长 20 位')
                + field('名称', input('name', form.name, { placeholder: '最长 20 位' }))
                + '</div>'
                + field('数据来源', select('datasetType', datasetTypeOptions, form.datasetType))
                + (form.datasetType === 1
                    ? field('数据库连接', select('dataSourceId', connectionOptions, form.dataSourceId), '取后台「系统管理 → 数据库连接」里已配好的连接')
                    : '')
                + (form.datasetType === 2
                    ? httpFieldsHtml()
                    : field('SQL 查询', textarea('sqlText', form.sqlText, 10, 'select ... 只允许单条 SELECT / WITH；参数写 @beginDate 这种'),
                        '系统参数可直接用 <code>@tenantId</code>、<code>@tenantCode</code>、<code>@userId</code>、<code>@account</code>、<code>@now</code>'));
        }

        /* ── 第二步：验证 ── */
        function collectPlaceholders() {
            var names = [];
            function push(name) {
                if (!name) { return; }
                if (systemParamNames.indexOf(String(name).toLowerCase()) >= 0) { return; }
                if (names.indexOf(name) < 0) { names.push(name); }
            }
            var match;
            if (form.datasetType === 2) {
                var text = (form.url || '') + '\n' + (form.body || '');
                var moustache = /\{\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*\}\}/g;
                while ((match = moustache.exec(text))) { push(match[1]); }
            } else {
                var atRe = /(^|[^@\w])@([A-Za-z_][A-Za-z0-9_]*)/g;
                while ((match = atRe.exec(form.sqlText || ''))) { push(match[2]); }
            }
            return names;
        }

        function testRows() {
            return collectPlaceholders().map(function (name) {
                var saved = null;
                for (var i = 0; i < wiz.tests.length; i++) {
                    if (String(wiz.tests[i].name).toLowerCase() === name.toLowerCase()) { saved = wiz.tests[i]; break; }
                }
                return { name: name, type: saved ? Number(saved.type) || 0 : 0, value: saved ? saved.value : '' };
            });
        }

        function testRowsHtml() {
            var rows = testRows();
            if (!rows.length) { return ''; }
            var body = rows.map(function (item) {
                return '<tr data-test-row>'
                    + '<td><code>' + esc(item.name) + '</code></td>'
                    + '<td>' + rowSelect('type', paramTypeOptions, item.type) + '</td>'
                    + '<td><input class="rh-input" data-tk="value" value="' + attr(item.value) + '" placeholder="验证用的测试值" /></td>'
                    + '</tr>';
            }).join('');
            return '<div class="rh-hint" style="margin:.5rem 0 .3rem">SQL / 接口里用到的参数（系统参数自动注入，不用填）：填一个测试值，验证时一起提交。</div>'
                + '<div class="rh-table-wrap rh-table-compact"><table class="rh-table"><thead><tr>'
                + '<th style="width:28%">参数</th><th style="width:26%">类型</th><th>测试值</th></tr></thead>'
                + '<tbody data-test-rows>' + body + '</tbody></table></div>';
        }

        function stepTwoHtml() {
            var isHttp = form.datasetType === 2;
            return '<div class="rh-hint" style="margin-bottom:.4rem">先点「' + (isHttp ? '验证接口' : '验证 SQL')
                + '」确认能取到数据（最多 20 行样本，不影响保存），验证通过才能进下一步配参数。</div>'
                + testRowsHtml()
                + '<div class="rh-toolbar" style="gap:.5rem;align-items:center;margin:.6rem 0">'
                + '<button type="button" class="rh-btn rh-btn-primary" data-verify>' + (isHttp ? '验证接口' : '验证 SQL') + '</button>'
                + (wiz.previewed ? '<span class="rh-badge rh-badge-on">已验证</span>' : '<span class="rh-hint">还没验证</span>')
                + '</div>'
                + '<div data-preview>' + previewHtml() + '</div>';
        }

        function previewHtml() {
            if (!wiz.preview) { return '<div class="rh-empty">点上面的按钮验证…</div>'; }
            return '<div class="rh-test-result" data-preview-body><div></div></div>';
        }

        /* ── 第三步：参数与其他 ── */
        function rowSelect(key, options, value) {
            return '<select class="rh-input" data-k="' + key + '">'
                + options.map(function (pair) {
                    return '<option value="' + attr(pair[0]) + '"' + (String(value) === String(pair[0]) ? ' selected' : '') + '>'
                        + esc(pair[1]) + '</option>';
                }).join('') + '</select>';
        }

        function paramRowsHtml() {
            var rows = wiz.params.map(function (item) {
                return '<tr data-param-row>'
                    + '<td><input class="rh-input" data-k="name" value="' + attr(item.name) + '" placeholder="beginDate" /></td>'
                    + '<td><input class="rh-input" data-k="label" value="' + attr(item.label) + '" placeholder="开始日期" /></td>'
                    + '<td>' + rowSelect('type', paramTypeOptions, item.type) + '</td>'
                    + '<td style="text-align:center"><input type="checkbox" class="form-check-input" data-k="required"' + (item.required ? ' checked' : '') + ' /></td>'
                    + '<td><input class="rh-input" data-k="defaultValue" value="' + attr(item.defaultValue) + '" placeholder="可空" /></td>'
                    + '<td><input class="rh-input" data-k="options" value="' + attr(item.options) + '" placeholder="值=显示，逗号分隔" /></td>'
                    + '<td><button type="button" class="rh-btn rh-btn-sm rh-btn-danger" data-del-param>删除</button></td>'
                    + '</tr>';
            }).join('');
            return '<div class="rh-hint" style="margin:.2rem 0 .3rem">报表参数与 SQL 的 <code>@参数</code> 一一对应；'
                + '单选 / 多选填「选项」，写成 <code>值=显示</code>、逗号分隔。</div>'
                + '<div class="rh-table-wrap rh-table-compact"><table class="rh-table"><thead><tr>'
                + '<th>参数名</th><th>显示名</th><th style="width:7rem">类型</th><th style="width:4rem">必填</th>'
                + '<th>默认值</th><th>选项</th><th style="width:5rem"></th></tr></thead>'
                + '<tbody data-param-rows>' + (rows || '<tr><td colspan="7" class="rh-empty">还没有参数（SQL 里没有 @参数 时不需要）。</td></tr>') + '</tbody></table></div>'
                + '<button type="button" class="rh-btn rh-btn-sm" data-add-param style="margin-top:.35rem">+ 添加参数</button>';
        }

        function stepThreeHtml() {
            return paramRowsHtml()
                + '<div class="rh-row2" style="margin-top:.7rem">'
                + field('行数上限', input('rowLimit', form.rowLimit, { type: 'number', min: 1, max: 50000 }))
                + field('超时（秒）', input('timeoutSeconds', form.timeoutSeconds, { type: 'number', min: 1, max: 600 }))
                + '</div>'
                + field('缓存（秒）', input('cacheSeconds', form.cacheSeconds, { type: 'number', min: 0, max: 86400 }), '0 表示不缓存')
                + field('备注', input('remark', form.remark))
                + field('启用', checkbox('isEnabled', form.isEnabled, '启用'));
        }

        /* ── 读取表单 ── */
        function readStepOne(mountRoot) {
            form.code = String(formValue(mountRoot, 'code') || '').trim();
            form.name = String(formValue(mountRoot, 'name') || '').trim();
            form.datasetType = Number(formValue(mountRoot, 'datasetType')) || 0;
            form.dataSourceId = String(formValue(mountRoot, 'dataSourceId') || '');
            form.sqlText = String(formValue(mountRoot, 'sqlText') || '').trim();
            form.url = String(formValue(mountRoot, 'url') || '').trim();
            form.method = String(formValue(mountRoot, 'method') || 'GET').toUpperCase();
            form.dataPath = String(formValue(mountRoot, 'dataPath') || '').trim();
            form.body = String(formValue(mountRoot, 'body') || '');
            form.authType = Number(formValue(mountRoot, 'authType')) || 0;
            form.authHeaderName = String(formValue(mountRoot, 'authHeaderName') || '').trim();
            form.secret = String(formValue(mountRoot, 'apiSecretInput') || '').trim();

            var headers = [];
            mountRoot.querySelectorAll('[data-header-row]').forEach(function (tr) {
                var name = String(tr.querySelector('[data-hk="name"]').value || '').trim();
                var value = String(tr.querySelector('[data-hk="value"]').value || '');
                if (name) { headers.push({ name: name, value: value }); }
            });
            form.headers = headers;

            var fields = [];
            mountRoot.querySelectorAll('[data-field-row]').forEach(function (tr) {
                var source = String(tr.querySelector('[data-fk="source"]').value || '').trim();
                var target = String(tr.querySelector('[data-fk="target"]').value || '').trim();
                var label = String(tr.querySelector('[data-fk="label"]').value || '').trim();
                if (source || target) { fields.push({ source: source, target: target, label: label }); }
            });
            form.fields = fields;

            // 来源改了就作废上一次验证结果，避免「改了 SQL 还能直接进下一步」
            if (wiz.verifiedKey && formKey() !== wiz.verifiedKey) {
                wiz.previewed = false;
                wiz.preview = null;
            }
        }

        function readStepThree(mountRoot) {
            form.rowLimit = formNumber(mountRoot, 'rowLimit', 1000);
            form.timeoutSeconds = formNumber(mountRoot, 'timeoutSeconds', 30);
            form.cacheSeconds = formNumber(mountRoot, 'cacheSeconds', 0);
            form.remark = String(formValue(mountRoot, 'remark') || '').trim();
            form.isEnabled = formValue(mountRoot, 'isEnabled') === true;
            wiz.params = readParamRows(mountRoot);
        }

        function readParamRows(mountRoot) {
            var rows = [];
            mountRoot.querySelectorAll('[data-param-row]').forEach(function (tr) {
                function get(key) {
                    var el = tr.querySelector('[data-k="' + key + '"]');
                    if (!el) { return ''; }
                    return el.type === 'checkbox' ? el.checked : el.value;
                }
                var name = String(get('name') || '').trim();
                if (!name) { return; }
                rows.push({
                    name: name,
                    label: String(get('label') || '').trim(),
                    type: Number(get('type')) || 0,
                    required: get('required') === true,
                    defaultValue: String(get('defaultValue') || '').trim(),
                    options: String(get('options') || '').trim()
                });
            });
            return rows;
        }

        function readTestRows(mountRoot) {
            var rows = [];
            mountRoot.querySelectorAll('[data-test-row]').forEach(function (tr) {
                var code = tr.querySelector('td code');
                var name = code ? String(code.textContent || '').trim() : '';
                if (!name) { return; }
                rows.push({
                    name: name,
                    type: Number(tr.querySelector('[data-k="type"]').value) || 0,
                    value: String(tr.querySelector('[data-tk="value"]').value || '')
                });
            });
            return rows;
        }

        /* ── 校验与保存 ── */
        function validateBasics() {
            if (!form.code) { toast('请填写数据集编码。', true); return false; }
            if (form.code.length > 20) { toast('数据集编码最长 20 位。', true); return false; }
            if (!form.name) { toast('请填写数据集名称。', true); return false; }
            if (form.name.length > 20) { toast('数据集名称最长 20 位。', true); return false; }
            if (form.datasetType === 1 && !form.dataSourceId) { toast('外部库必须选一个「数据库连接」。', true); return false; }
            if (form.datasetType !== 2 && !form.sqlText) { toast('请填写 SQL 查询。', true); return false; }
            if (form.datasetType === 2) {
                if (!form.url) { toast('请填写请求地址。', true); return false; }
                if (!/^https?:\/\//i.test(form.url)) { toast('请求地址必须以 http:// 或 https:// 开头。', true); return false; }
                if (form.authType === 3 && !form.authHeaderName) { toast('认证方式选「自定义请求头」时要填认证头名称。', true); return false; }
            }
            return true;
        }

        function formKey() {
            return [form.datasetType, form.sqlText, form.url, form.method, form.body, form.dataPath,
                form.authType, form.authHeaderName, JSON.stringify(form.headers)].join('\u0001');
        }

        function buildHttpConfig() {
            var config = Object.assign({}, savedConfig);
            var headers = {};
            form.headers.forEach(function (item) { if (item.name) { headers[item.name] = item.value; } });
            config.url = form.url;
            config.method = form.method;
            config.headers = headers;
            config.dataPath = form.dataPath || null;
            config.body = form.method === 'POST' && form.body ? form.body : null;
            config.authType = form.authType;
            config.authHeaderName = form.authType === 3 ? form.authHeaderName : null;
            var fields = form.fields.filter(function (item) { return item.source || item.target; }).map(function (item) {
                return { source: item.source, target: item.target || item.source, label: item.label || null };
            });
            config.fields = fields;
            return config;
        }

        function buildParamDefJson() {
            var rows = wiz.params.filter(function (item) { return item.name; });
            if (!rows.length) { return null; }
            return JSON.stringify(rows.map(function (item) {
                var options = String(item.options || '').split(/[,，]/).map(function (chunk) {
                    var text = String(chunk || '').trim();
                    if (!text) { return null; }
                    var parts = text.split('=');
                    var value = String(parts[0] || '').trim();
                    var label = parts.length > 1 ? String(parts.slice(1).join('=') || '').trim() : value;
                    return value ? { value: value, label: label || value } : null;
                }).filter(function (item2) { return !!item2; });
                return {
                    name: item.name,
                    label: item.label || item.name,
                    type: item.type,
                    required: !!item.required,
                    defaultValue: item.defaultValue || null,
                    options: options
                };
            }));
        }

        /* ── 渲染 + 事件 ── */
        function renderWizard(mountRoot) {
            var host = mountRoot.querySelector('[data-dataset-wizard]');
            if (!host) { return; }
            var body = wiz.step === 1 ? stepOneHtml() : wiz.step === 2 ? stepTwoHtml() : stepThreeHtml();
            host.innerHTML = '<div class="rh-steps">' + stepsHtml() + '</div>'
                + '<div class="rh-step-body">' + body + '</div>'
                + footHtml();
            bindStep(mountRoot);
            if (wiz.step === 2 && wiz.preview) { renderPreview(mountRoot); }
        }

        function renderPreview(mountRoot) {
            var host = mountRoot.querySelector('[data-preview]');
            if (!host) { return; }
            host.innerHTML = '<div class="rh-test-result" data-preview-result></div>';
            renderTestResult(mountRoot.querySelector('[data-preview-result]'), wiz.preview);
        }

        function bindStep(mountRoot) {
            // 步骤条：只能回看已走过的步骤
            mountRoot.querySelectorAll('[data-goto-step]').forEach(function (node) {
                node.addEventListener('click', function () {
                    var target = Number(node.getAttribute('data-goto-step'));
                    if (target >= wiz.step) { return; }
                    captureStep(mountRoot);
                    wiz.step = target;
                    renderWizard(mountRoot);
                });
            });

            var typeSelect = mountRoot.querySelector('[name="datasetType"]');
            if (typeSelect) {
                typeSelect.addEventListener('change', function () {
                    readStepOne(mountRoot);
                    wiz.previewed = false;
                    wiz.preview = null;
                    renderWizard(mountRoot);
                });
            }

            var addHeader = mountRoot.querySelector('[data-add-header]');
            if (addHeader) {
                addHeader.addEventListener('click', function () {
                    readStepOne(mountRoot);
                    form.headers.push({ name: '', value: '' });
                    renderWizard(mountRoot);
                });
            }
            mountRoot.querySelectorAll('[data-del-header]').forEach(function (btn) {
                btn.addEventListener('click', function () {
                    var tr = btn.closest('[data-header-row]');
                    readStepOne(mountRoot);
                    // 按 DOM 行重建（readStepOne 会过滤空名行，索引对不上，只能重读剩下的行）
                    var rows = [];
                    mountRoot.querySelectorAll('[data-header-row]').forEach(function (rowNode) {
                        if (rowNode === tr) { return; }
                        rows.push({
                            name: String(rowNode.querySelector('[data-hk="name"]').value || '').trim(),
                            value: String(rowNode.querySelector('[data-hk="value"]').value || '')
                        });
                    });
                    form.headers = rows;
                    renderWizard(mountRoot);
                });
            });

            var addField = mountRoot.querySelector('[data-add-field]');
            if (addField) {
                addField.addEventListener('click', function () {
                    readStepOne(mountRoot);
                    form.fields.push({ source: '', target: '', label: '' });
                    renderWizard(mountRoot);
                });
            }
            mountRoot.querySelectorAll('[data-del-field]').forEach(function (btn) {
                btn.addEventListener('click', function () {
                    var tr = btn.closest('[data-field-row]');
                    var rows = [];
                    mountRoot.querySelectorAll('[data-field-row]').forEach(function (rowNode) {
                        if (rowNode === tr) { return; }
                        rows.push({
                            source: String(rowNode.querySelector('[data-fk="source"]').value || '').trim(),
                            target: String(rowNode.querySelector('[data-fk="target"]').value || '').trim(),
                            label: String(rowNode.querySelector('[data-fk="label"]').value || '').trim()
                        });
                    });
                    readStepOne(mountRoot);
                    form.fields = rows;
                    renderWizard(mountRoot);
                });
            });

            var addParam = mountRoot.querySelector('[data-add-param]');
            if (addParam) {
                addParam.addEventListener('click', function () {
                    readStepThree(mountRoot);
                    wiz.params.push({ name: '', label: '', type: 0, required: false, defaultValue: '', options: '' });
                    renderWizard(mountRoot);
                });
            }
            mountRoot.querySelectorAll('[data-del-param]').forEach(function (btn) {
                btn.addEventListener('click', function () {
                    var tr = btn.closest('[data-param-row]');
                    readStepThree(mountRoot);
                    var rows = [];
                    mountRoot.querySelectorAll('[data-param-row]').forEach(function (rowNode) {
                        if (rowNode === tr) { return; }
                        function get(key) {
                            var el = rowNode.querySelector('[data-k="' + key + '"]');
                            return el ? (el.type === 'checkbox' ? el.checked : el.value) : '';
                        }
                        rows.push({
                            name: String(get('name') || '').trim(),
                            label: String(get('label') || '').trim(),
                            type: Number(get('type')) || 0,
                            required: get('required') === true,
                            defaultValue: String(get('defaultValue') || '').trim(),
                            options: String(get('options') || '').trim()
                        });
                    });
                    wiz.params = rows.filter(function (item) { return item.name; });
                    renderWizard(mountRoot);
                });
            });

            var verifyBtn = mountRoot.querySelector('[data-verify]');
            if (verifyBtn) { verifyBtn.addEventListener('click', function () { return verify(mountRoot); }); }

            var prev = mountRoot.querySelector('[data-prev]');
            if (prev) {
                prev.addEventListener('click', function () {
                    captureStep(mountRoot);
                    wiz.step = Math.max(1, wiz.step - 1);
                    renderWizard(mountRoot);
                });
            }

            var next = mountRoot.querySelector('[data-next]');
            if (next) {
                next.addEventListener('click', function () {
                    if (next.disabled) { return; }
                    captureStep(mountRoot);
                    // 第 1 步先校验必填（编码/名称/来源），否则一路点到第 3 步才发现填错
                    if (wiz.step === 1 && !validateBasics()) { return; }
                    wiz.step = Math.min(3, wiz.step + 1);
                    renderWizard(mountRoot);
                });
            }

            var save = mountRoot.querySelector('[data-save]');
            if (save) { save.addEventListener('click', function () { return submit(mountRoot, save); }); }
        }

        function captureStep(mountRoot) {
            if (wiz.step === 1) { readStepOne(mountRoot); }
            if (wiz.step === 3) { readStepThree(mountRoot); }
        }

        function hasStepOneFields(mountRoot) {
            return !!(mountRoot && mountRoot.querySelector('[name="datasetType"]'));
        }

        /* ── 验证（调草稿预览接口） ── */
        async function verify(mountRoot) {
            // 只有第 1 步的表单在页面上时才回读：第 2 步已经卸载了这些输入，
            // 无条件 readStepOne 会把 code/sqlText 读成空字符串，validateBasics 直接拦下
            if (hasStepOneFields(mountRoot)) { readStepOne(mountRoot); }
            if (!validateBasics()) { return; }

            var tests = readTestRows(mountRoot);
            wiz.tests = tests;
            var params = {};
            tests.forEach(function (item) { if (item.value !== '') { params[item.name] = item.value; } });

            var previewParamDef = tests.length
                ? JSON.stringify(tests.map(function (item) {
                    return { name: item.name, label: item.name, type: item.type, required: false, options: [] };
                }))
                : null;

            var payload = {
                datasetType: form.datasetType,
                dataSourceId: form.datasetType === 1 ? Number(form.dataSourceId) : null,
                sqlText: form.datasetType === 2 ? null : form.sqlText,
                apiConfig: form.datasetType === 2 ? JSON.stringify(buildHttpConfig()) : null,
                apiSecretInput: form.datasetType === 2 && form.secret ? form.secret : null,
                paramDef: previewParamDef,
                params: params,
                rowLimit: 20,
                timeoutSeconds: 30
            };

            var button = mountRoot.querySelector('[data-verify]');
            if (button) { button.disabled = true; }
            var host = mountRoot.querySelector('[data-preview]');
            if (host) { host.innerHTML = '<div class="rh-empty">正在验证…</div>'; }
            try {
                var result = await api('/api/SysReportDataset/Preview', payload);
                wiz.preview = result;
                wiz.previewed = !!result && result.ok !== false;
                wiz.verifiedKey = formKey();
                if (wiz.previewed) {
                    // 验证通过的测试参数直接带进第三步，省得用户再手输一遍
                    tests.forEach(function (item) {
                        var exists = wiz.params.some(function (param) {
                            return String(param.name).toLowerCase() === String(item.name).toLowerCase();
                        });
                        if (!exists) {
                            wiz.params.push({
                                name: item.name,
                                label: item.name,
                                type: item.type,
                                required: false,
                                defaultValue: item.value,
                                options: ''
                            });
                        }
                    });
                }
                renderWizard(mountRoot);
            } catch (error) {
                wiz.previewed = false;
                wiz.preview = null;
                if (host) { host.innerHTML = '<div class="rh-error">验证失败：' + esc(error.message) + '</div>'; }
            } finally {
                if (button) { button.disabled = false; }
                if (wiz.previewed) { toast('验证通过。'); }
            }
        }

        /* ── 保存 ── */
        async function submit(mountRoot, button) {
            if (button) { button.disabled = true; }
            try {
                // 第 3 步没有第 1 步的输入框，别再回读（会把 code/sqlText 覆盖成空）
                if (hasStepOneFields(mountRoot)) { readStepOne(mountRoot); }
                readStepThree(mountRoot);
                if (!validateBasics()) { return; }
                if (wiz.verifiedKey !== formKey()) {
                    wiz.previewed = false;
                }
                var payload = {
                    code: form.code,
                    name: form.name,
                    datasetType: form.datasetType,
                    dataSourceId: form.datasetType === 1 ? form.dataSourceId : null,
                    sqlText: form.datasetType === 2 ? null : form.sqlText,
                    apiConfig: form.datasetType === 2 ? JSON.stringify(buildHttpConfig()) : null,
                    paramDef: buildParamDefJson(),
                    rowLimit: form.rowLimit,
                    timeoutSeconds: form.timeoutSeconds,
                    cacheSeconds: form.cacheSeconds,
                    remark: form.remark,
                    isEnabled: form.isEnabled
                };
                if (form.datasetType === 2 && form.secret) { payload.apiSecretInput = form.secret; }
                if (editing) {
                    payload.id = data.id;
                    await api('/api/SysReportDataset/Upd', payload);
                    toast('数据集已保存。');
                } else {
                    await api('/api/SysReportDataset/Add', payload);
                    toast('数据集已创建。');
                }
                closeModal();
                RH.state.datasets = [];
                RH.state.datasetCache = null;
                await loadDatasets();
            } catch (error) {
                toast(error.message, true);
            } finally {
                if (button) { button.disabled = false; }
            }
        }
    }

    async function deleteDataset(row) {
        if (!row) { return; }
        var ok = await confirmDialog('确定删除数据集「' + esc(row.name || row.code) + '」？<br>'
            + '<span class="rh-hint">有报表在用它时接口会拒绝删除（先改报表的数据集再删）。</span>', '删除', true);
        if (!ok) { return; }
        try {
            await api('/api/SysReportDataset/Dels', { ids: [Number(row.id)] });
            toast('已删除。');
            RH.state.datasetCache = null;
            await loadDatasets();
        } catch (error) {
            toast('删除失败：' + error.message, true);
        }
    }

    async function testDataset(row) {
        if (!row) { return; }
        var params = [];
        try { params = JSON.parse(row.paramDef || '[]') || []; } catch (error) { params = []; }
        var body = '<div class="rh-hint" style="margin-bottom:.6rem">对已保存的数据集执行一次查询（最多 50 行）。'
            + '参数留空表示不过滤。</div>';
        if (params.length) {
            body += '<div class="rh-form">'
                + params.map(function (def) {
                    var label = def.label || def.name;
                    var type = String(def.type);
                    var control = type === '3' ? '<input class="rh-input" type="date" name="p_' + attr(def.name) + '" value="' + attr(def.defaultValue || '') + '" />'
                        : type === '4' ? '<input class="rh-input" type="datetime-local" name="p_' + attr(def.name) + '" value="' + attr(def.defaultValue || '') + '" />'
                        : input('p_' + def.name, def.defaultValue, { placeholder: '留空表示不过滤' });
                    return field(label, control);
                }).join('')
                + '</div>';
        }
        var mask = openModal({
            title: '试运行 · ' + esc(row.code),
            width: '900px',
            body: body + '<div data-result class="rh-test-result"><div class="rh-empty">点「执行」开始查询…</div></div>',
            footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>关闭</button>'
                + '<button type="button" class="rh-btn rh-btn-primary" data-run-test>执行</button>',
            onMount: function (root) { root.querySelector('[data-run-test]').addEventListener('click', runTest); }
        });

        async function runTest() {
            var button = mask.querySelector('[data-run-test]');
            var resultEl = mask.querySelector('[data-result]');
            var values = {};
            params.forEach(function (def) {
                var value = formValue(mask, 'p_' + def.name);
                if (value !== '' && value !== null && value !== undefined) { values[def.name] = value; }
            });
            button.disabled = true;
            resultEl.innerHTML = '<div class="rh-empty">正在执行…</div>';
            try {
                var result = await api('/api/SysReportDataset/Test', {
                    datasetId: Number(row.id), all: false, pageIndex: 1, pageSize: 50, params: values
                });
                renderTestResult(resultEl, result);
            } catch (error) {
                resultEl.innerHTML = '<div class="rh-error">试运行失败：' + esc(error.message) + '</div>';
            } finally {
                button.disabled = false;
            }
        }
    }

    function renderTestResult(container, result) {
        if (!result) { container.innerHTML = '<div class="rh-error">没有返回结果。</div>'; return; }
        if (result.ok === false) { container.innerHTML = '<div class="rh-error">' + esc(result.message || '执行失败') + '</div>'; return; }
        var columns = result.columns || [];
        var rows = result.rows || [];
        var head = '<tr>' + columns.map(function (col) { return '<th>' + esc(col.label || col.field) + '</th>'; }).join('') + '</tr>';
        var bodyRows = rows.slice(0, 50).map(function (cells) {
            return '<tr>' + cells.map(function (cell) { return '<td>' + (cell === null || cell === undefined ? '<span class="rh-muted">null</span>' : esc(cell)) + '</td>'; }).join('') + '</tr>';
        }).join('');
        container.innerHTML = '<div class="rh-hint" style="margin:.5rem 0">共 ' + esc(result.total) + ' 行 · 耗时 ' + esc(result.elapsedMs) + ' ms'
            + (result.truncated ? ' · 已按行数上限截断' : '') + '</div>'
            + (columns.length
                ? '<div class="rh-table-wrap rh-table-compact"><table class="rh-table"><thead>' + head + '</thead><tbody>'
                + (bodyRows || '<tr><td colspan="' + columns.length + '" class="rh-empty">查询没有返回数据</td></tr>')
                + '</tbody></table></div>'
                : '<div class="rh-empty">没有列信息</div>');
    }

    /* ───────── 组件库（看板可复用模板） ───────── */

    async function loadComponents() {
        mainEl.innerHTML = '<div class="rh-empty">正在加载组件…</div>';
        try {
            var data = await api('/api/SysReportComponent/List', { pageIndex: 1, pageSize: 200, all: false });
            var items = (data && data.datas) || [];
            setStatus('组件 ' + items.length + ' 个');
            renderComponents(items);
        } catch (error) {
            mainEl.innerHTML = '<div class="rh-error">加载组件失败：' + esc(error.message) + '</div>';
            setStatus('加载失败');
        }
    }

    // 组合组件（类型 6）在列表里显示成「组合 · N 个控件」，N 取自 props.items
    function componentTypeText(item) {
        var type = Number(item && item.componentType);
        if (type === 6) {
            var count = 0;
            try {
                var props = JSON.parse((item && item.props) || '{}');
                if (props && Array.isArray(props.items)) { count = props.items.length; }
            } catch (error) {
                count = 0;
            }
            return count > 0 ? ('组合 · ' + count + ' 个控件') : '组合';
        }
        return componentTypeNames[type] || (item && item.componentType);
    }

    function renderComponents(items) {
        var rows = items.map(function (item) {
            return '<tr>'
                + '<td><code>' + esc(item.code) + '</code></td>'
                + '<td>' + esc(item.name) + '</td>'
                + '<td>' + esc(componentTypeText(item)) + '</td>'
                + '<td>' + (item.width || '—') + ' × ' + (item.height || '—') + '</td>'
                + '<td>' + text(item.remark) + '</td>'
                + '<td>' + formatTime(item.updatedTime || item.createdTime) + '</td>'
                + '<td><div class="rh-actions">'
                + '<button type="button" class="rh-btn rh-btn-sm" data-use="' + attr(item.code) + '">在看板里使用</button>'
                + '<button type="button" class="rh-btn rh-btn-sm rh-btn-danger" data-del="' + attr(item.id) + '">删除</button>'
                + '</div></td>'
                + '</tr>';
        }).join('');

        mainEl.innerHTML = '<div class="rh-card">'
            + '<div class="rh-card-head"><div><div class="rh-card-title">组件库</div>'
            + '<div class="rh-card-desc">点「新建组件」直接进画布设计（不用先选看板）：把文本/表格/图表/图片摆好，'
            + '点右上「保存为组件」就存到这里；选中多个再点同一个按钮，就按它们现在的相对位置存成一套「组合」，'
            + '放回画布时会拆成原来的控件（位置、属性都还能改）。做看板时，设计器左侧「我的组件」里点一下就能放上来。</div></div>'
            + '<div class="rh-toolbar">'
            + '<button type="button" class="rh-btn rh-btn-primary" id="rh-new-component">新建组件（画布设计）</button>'
            + '<button type="button" class="rh-btn" id="rh-goto-design">在某个看板里设计</button>'
            + '</div></div>'
            + '<div class="rh-table-wrap"><table class="rh-table"><thead><tr>'
            + '<th>编码</th><th>名称</th><th>类型</th><th>默认尺寸</th><th>备注</th><th>更新时间</th><th>操作</th>'
            + '</tr></thead><tbody>'
            + (rows || '<tr><td colspan="7" class="rh-empty">还没有组件：点右上「新建组件（画布设计）」进去摆一个，再点「保存为组件」。</td></tr>')
            + '</tbody></table></div>'
            + '</div>';

        document.getElementById('rh-new-component').addEventListener('click', function () {
            location.href = pageUrl('/design?studio=1') + tokenHash();
        });
        document.getElementById('rh-goto-design').addEventListener('click', async function () {
            var picked = await chooseBoardCode({ title: '在某个看板里设计' });
            if (picked) { location.href = pageUrl('/design?code=' + encodeURIComponent(picked)) + tokenHash(); }
        });
        placeExitButton();
        mainEl.querySelectorAll('[data-use]').forEach(function (btn) {
            btn.addEventListener('click', function () { return useComponentInBoard(btn.getAttribute('data-use')); });
        });
        mainEl.querySelectorAll('[data-del]').forEach(function (btn) {
            btn.addEventListener('click', async function () {
                var yes = await confirmDialog('确定删除这个组件？已画在画布上的看板不受影响（画布存的是展开后的快照）。', '删除', true);
                if (!yes) { return; }
                try {
                    await api('/api/SysReportComponent/Dels', { ids: [Number(btn.getAttribute('data-del'))] });
                    toast('组件已删除。');
                    await loadComponents();
                } catch (error) {
                    toast(error.message, true);
                }
            });
        });
    }

    // 组件库 → 选一块看板，把组件放上去（设计器按 ?component= 自动落一个）
    async function useComponentInBoard(code) {
        if (!code) { return; }
        var picked = await chooseBoardCode({
            title: '选择要放入的看板',
            okText: '打开设计器',
            hint: '组件会放在画布中央，进去后可以继续拖动、改属性，最后点「保存画布」。'
        });
        if (!picked) { return; }
        location.href = pageUrl('/design?code=' + encodeURIComponent(picked) + '&component=' + encodeURIComponent(code));
    }

    /* ───────── 当前用户（页头身份区） ───────── */
    // 报表服务没有自己的会话：身份只能拿浏览器里的令牌回 BaseCore 取（代理白名单放了 /api/UiProfile）。
    // 口径与打印服务 print-shell.js 的 formatIdentity 对齐：租户「用户名 · 租户」，平台「用户名 · 平台 · 全部租户」。
    function identityText(info) {
        info = info || {};
        var userName = info.nickName || info.userName || info.account || '当前用户';
        var role = info.userTypeText || (info.isPlatformUser ? '平台管理员' : '租户用户');
        var tenant = info.isPlatformUser
            ? (info.tenantName || '平台')
            : (info.tenantName && info.tenantName !== info.tenantId
                ? info.tenantName + (info.tenantId ? ' · ' + info.tenantId : '')
                : (info.tenantId || ''));
        return {
            name: String(userName),
            sub: tenant ? role + ' · ' + tenant : role,
            avatar: String(userName).slice(0, 1),
            title: [info.account, info.tenantId, role].filter(Boolean).join(' · ')
        };
    }

    function renderIdentity(info) {
        var box = document.getElementById('rh-user');
        if (!box) { return; }
        if (!info) { box.hidden = true; return; }
        var view = identityText(info);
        document.getElementById('rh-user-name').textContent = view.name;
        document.getElementById('rh-user-tenant').textContent = view.sub;
        document.getElementById('rh-user-avatar').textContent = view.avatar;
        box.title = view.title;
        box.hidden = false;
    }

    async function loadIdentity() {
        if (!RH.state.token) { renderIdentity(null); return; }
        try {
            // 顺手记下身份：退出登录时要靠它判断该回平台登录页还是租户登录页（2026-11-28）
            var info = await api('/api/UiProfile/Load', {});
            RH.state.identity = info || null;
            renderIdentity(info);
        } catch (error) {
            // 令牌失效/接口不可达都不该把整页挡住：身份区退回隐藏，页面照常用（接口会各自报错）
            renderIdentity(null);
        }
    }

    function bindLogout() {
        var button = document.getElementById('rh-logout');
        if (!button) { return; }
        button.addEventListener('click', async function () {
            var yes = await confirmDialog('退出登录？报表、数据集接口会立刻失效，后台会话也会一起退出（需要重新登录）。', '退出', true);
            if (!yes) { return; }
            try {
                // 会话在 BaseCore（Redis），必须让它删掉登录缓存；令牌已经失效时按退出成功处理
                await api('/api/auth/logout', {});
            } catch (error) {
                // 忽略：本地令牌照样要清
            }
            try { sessionStorage.removeItem('rh.token'); } catch (error) { /* 隐私模式 */ }
            RH.state.token = '';
            renderIdentity(null);
            setStatus('已退出');
            // 统一会话在 BaseCore：只清本地令牌的话，后台那张 Cookie 还在，从后台点「设计」又会自动直进。
            // 所以退出后回后台的 GET /admin/logout —— 它退掉统一会话，再停在统一登录页（带 ?app=reporthost，
            // 重新登录后还是回到报表服务）。baseCore 由 /api/host-info 下发，同源时是空串 = 走站内相对路径，
            // 这样不管用户是从域名、局域网地址还是独立端口进来的，都回同一个入口（2026-11-28）。
            var base = (RH.state.baseCore || '').replace(/\/+$/, '');
            // &plat=1（2026-11-28 修「平台管理员退出后落到租户登录页」）：上面那次 logout 已经把统一会话删了，
            // 后台 /admin/logout 拿不到身份，默认只会去租户登录页；平台身份只有这里还知道，显式带过去。
            var plat = RH.state.identity && RH.state.identity.isPlatformUser ? '&plat=1' : '';
            window.location.href = base + '/admin/logout?app=reporthost' + plat;
        });
    }

    /* ───────── 启动 ───────── */

    // 页签跳到哪里：报表/数据集/组件库是同一张页面的不同路径（/reports、/datasets…），
    // 画布设计（/design）与向导（/wizard）是独立页面。两者都走真实路径，地址栏里没有 `#`。
    function tabTarget(view) {
        if (view === 'designer') {
            var code = new URLSearchParams(location.search).get('code') || '';
            return '/design' + (code ? '?code=' + encodeURIComponent(code) : '');
        }
        return pathOfView(view);
    }

    function bindNav() {
        if (!navEl) { return; }
        Array.prototype.forEach.call(navEl.querySelectorAll('.rh-tab'), function (btn) {
            btn.addEventListener('click', async function () {
                var view = btn.getAttribute('data-view');
                if (view === RH.state.view) { return; }
                // 「画布设计」页签：带 ?code= 直接进；没有 code 就先问是进某块看板，还是只做组件（组件工作室）
                if (view === 'designer' && !new URLSearchParams(location.search).get('code')) {
                    var picked = await chooseBoardCode({ title: '画布设计 · 选择看板', allowStudio: true });
                    if (picked === STUDIO_PICK) { location.href = pageUrl('/design?studio=1') + tokenHash(); }
                    else if (picked) { location.href = pageUrl('/design?code=' + encodeURIComponent(picked)) + tokenHash(); }
                    return;
                }
                location.href = pageUrl(tabTarget(view));
            });
        });
        var refresh = document.getElementById('rh-refresh');
        if (refresh) {
            refresh.addEventListener('click', function () {
                if (RH.state.view === 'designer') { location.reload(); }
                else { show(currentView()); }
            });
        }
    }

    async function loadHostInfo() {
        try {
            var res = await fetch(APP_ROOT + 'api/host-info');
            if (!res.ok) { return; }
            var info = await res.json();
            if (info && info.baseCoreBaseUrl) {
                RH.state.baseCore = String(info.baseCoreBaseUrl).replace(/\/+$/, '');
            }
        } catch (error) {
            // 取不到就用同源（同机部署时 /admin 也可达的另一端口无法猜，运行按钮会给出提示）
        }
    }

    /* 列表/表格沿用后台网格那一套 CSS（Bootstrap + BaseCore.Admin 的 app.css + workbench.css）：
       打印服务就是这么跨站引的，类名也照抄（bc-table / bc-pager / bc-print-*），
       这样工作台里的表格高度、按钮、分页与打印服务逐像素一致，不用在这里再写一份补丁样式。
       样式表跨域 <link> 不需要 CORS，取到后台地址后注入并等加载完再画第一屏，避免闪一下无样式。 */
    var BASE_STYLES = [
        '/_content/BootstrapBlazor/css/bootstrap.blazor.bundle.min.css',
        '/_content/BaseCore.Admin/app.css',
        '/_content/BaseCore.Admin/workbench.css'
    ];
    var stylesPromise = null;

    function ensureBaseStyles() {
        if (stylesPromise) { return stylesPromise; }
        var base = adminBaseUrl();
        if (!hasAdminBase()) { stylesPromise = Promise.resolve(); return stylesPromise; }
        stylesPromise = Promise.all(BASE_STYLES.map(function (path) {
            return new Promise(function (resolve) {
                var link = document.createElement('link');
                link.rel = 'stylesheet';
                link.href = base + path;
                link.onload = resolve;
                link.onerror = resolve;
                document.head.appendChild(link);
            });
        }));
        return stylesPromise;
    }

    // 没有令牌时的三种形态：
    // ① 被后台 iframe 承载 → 不跳登录页，等后台 postMessage 投令牌（ExtApp 承载页就是这样）；
    // ② 浏览器直接打开 → 回后台登录页（`?app=reporthost`，登录成功后由 SSO 桥带令牌回来）；
    //    独立端口看 baseCore 配置、子应用形态用同源相对地址（见 hasAdminBase）；
    // ③ 独立端口又没配 BaseCoreBaseUrl / BrowserBaseUrl → 推导不出后台地址，只能给一句手工提示。
    async function handleMissingToken() {
        setStatus('未登录');
        renderIdentity(null);
        if (isEmbedded()) {
            mainEl.innerHTML = '<div class="rh-card"><div class="rh-card-title">正在获取后台登录授权…</div>'
                + '<div class="rh-hint" style="margin-top:.4rem">嵌入在后台页面里时不跳登录页，后台会把登录令牌投递过来；'
                + '若长时间没有反应，请从后台「报表管理」列表重新打开。</div></div>';
            listenTokenFromParent();
            return;
        }

        var login = adminLoginUrl();
        if (login) {
            mainEl.innerHTML = '<div class="rh-card"><div class="rh-card-title">正在跳转到后台登录…</div>'
                + '<div class="rh-hint" style="margin-top:.4rem">未检测到访问令牌，已跳转到后台登录页；登录后会带令牌自动回到报表工作台。'
                + '<a href="' + attr(login) + '">如果没有自动跳转，点这里</a>。</div></div>';
            location.replace(login);
            return;
        }

        mainEl.innerHTML = '<div class="rh-card"><div class="rh-card-title">缺少访问令牌</div>'
            + '<div class="rh-hint" style="margin-top:.4rem">请从后台「报表管理」列表点「设计」进入（会带上令牌），'
            + '或在地址末尾追加 <code>#Token=你的令牌</code>。</div></div>';
    }

    async function boot() {
        RH.state.token = bootstrapToken();
        bindLogout();
        bindExit();
        // 后台地址要最先拿到：登录页、返回列表、运行页都要拼它，无令牌时也靠它决定往哪跳
        await loadHostInfo();
        if (!RH.state.token) {
            await handleMissingToken();
            return;
        }
        RH.state.platform = detectPlatform(RH.state.token);
        bindNav();
        // 后台网格那套样式（bootstrap + app.css + workbench.css）先到位，列表第一屏就是对齐打印服务的样子
        await ensureBaseStyles();
        await loadIdentity();
        var view = currentView();
        // 根地址（直接打开 http://ip:5499/ 或 /index.html）规范成 /reports：
        // 打印服务是 /print，工作台每个视图也各有真实路径，地址栏里不再出现 `#/reports`。
        var currentPath = currentRoute().toLowerCase();
        if (currentPath === '/' || currentPath === '/index.html') {
            history.replaceState(null, '', APP_BASE + pathOfView(view) + location.search + tokenHash());
        } else if (/^#\/(reports|datasets|components|designer)/i.test(location.hash || '')) {
            // 老地址（哈希路由时代）打开也能落到正确视图，顺手把 `#/…` 从地址栏去掉
            history.replaceState(null, '', location.pathname + location.search + tokenHash());
        }
        if (view === 'designer' || view === 'wizard') { await show(view); return; }
        if (view !== 'reports' && view !== 'datasets' && view !== 'components') { view = 'reports'; }
        await show(view);
        // 后台「新建看板」直接带 ?new=board 进来：列表加载完就弹新建看板的框
        if (new URLSearchParams(location.search).get('new') === 'board' && view === 'reports') {
            var clean = new URL(location.href);
            clean.searchParams.delete('new');
            history.replaceState(null, '', clean.pathname + clean.search + clean.hash);
            openBoardForm();
        }
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', boot);
    } else {
        boot();
    }
})();
