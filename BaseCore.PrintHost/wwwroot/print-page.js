/*!
 * print-page.js — 打印模板列表 / 预览打印 / 待打印任务（/print 页面控制器）
 * ---------------------------------------------------------------------------
 * 页面由 Blazor 静态 SSR 出骨架（Components/Pages/Print.razor），交互全在这里：
 *   · 模板列表：查询、分页、预览打印、设计、导出、删除、导入
 *   · 打印：先弹窗填模板参数 → 渲染 .rtpf → 预览弹窗 → window.print()
 *   · 待打印任务：外部系统调 /api/PrintJob/Invoke 生成，这里轮询认领并弹预览
 */
(function () {
    'use strict';

    if (!document.getElementById('printApp')) {
        return;
    }

    var el = function (id) { return document.getElementById(id); };

    // 预览模式：后台「预览打印」按钮开的是 /print?code=…&preview=1，要求「不要列表，单独一个界面」。
    // 这里给 <html> 打个标记，print.css 据此隐藏列表卡片/查询条/分页，只留一条窄横幅；
    // 同时 init 里不再拉模板列表、也不再轮询接单任务——那都属于列表页的职责。
    var startQuery = new URLSearchParams(window.location.search || '');
    var PREVIEW_ONLY = startQuery.get('preview') === '1';
    if (PREVIEW_ONLY) {
        document.documentElement.setAttribute('data-print-preview', '1');
    }

    /**
     * 预览模式的收尾：本页是后台用 window.open 打开的，能关就直接关；
     * 手动输地址打开的标签页 window.close() 会静默失败，等一帧兜底跳回列表页。
     */
    function closePreviewPage() {
        window.close();
        setTimeout(function () {
            window.location.href = '/print';
        }, 120);
    }

    var state = {
        pageIndex: 1,
        pageSize: 15,
        keyword: '',
        category: '',
        templateType: '',
        // true = 这一轮参数弹窗走「CPCL 自测」：生成指令后上传文件管理，不弹预览、不打印
        cpclMode: false,
        total: 0,
        totalPages: 1,
        items: [],
        info: { pollSeconds: 5, pendingBatchSize: 20, previewEnabled: true },
        payload: null,
        payloadData: null,
        // 当前预览的模板编码：CPCL 留档文件名要用它（认领任务/直连预览都可能没有 state.payload）
        previewCode: '',
        pendingTask: null,
        polling: false,
        timer: null,
        lastRender: null,
        // 预览台的缩放（与设计器同一套口径）：mode = width 适应宽度（默认）/ fit 适应整页 / actual 100% / custom 指定比例
        // 默认「适应宽度」：整页缩放在 A4 上只有 ~55%、字看不清；打印才按真实毫米出图
        previewZoom: 1,
        previewZoomMode: 'width',
        // 打印日志弹窗自己的分页状态：与模板列表的 pageIndex 互不相干，
        // 混用会导致关掉日志弹窗后列表跳到别的页
        logs: { pageIndex: 1, pageSize: 15, total: 0, totalPages: 1, items: [], templateCode: '', action: '' }
    };

    /* ------------------------------------------------------------------ 小工具 */

    function toast(message, isError) {
        var wrap = el('printToastWrap');
        if (!wrap || !message) {
            return;
        }
        var node = document.createElement('div');
        node.className = 'bc-print-toast' + (isError ? ' is-error' : '');
        node.textContent = message;
        wrap.appendChild(node);
        setTimeout(function () {
            node.remove();
        }, isError ? 4200 : 2200);
    }

    function escapeHtml(value) {
        return window.RtpfEngine.escapeHtml(value);
    }

    function text(value, fallback) {
        return value === null || value === undefined || value === '' ? (fallback === undefined ? '—' : fallback) : String(value);
    }

    function formatTime(value) {
        if (!value) {
            return '—';
        }
        var date = new Date(value);
        if (isNaN(date.getTime())) {
            return String(value).replace('T', ' ').slice(0, 19);
        }
        var pad = function (n) { return n < 10 ? '0' + n : '' + n; };
        return date.getFullYear() + '-' + pad(date.getMonth() + 1) + '-' + pad(date.getDate()) +
            ' ' + pad(date.getHours()) + ':' + pad(date.getMinutes());
    }

    function apiGet(url) {
        return fetch(url, {
            method: 'GET',
            credentials: 'same-origin',
            headers: { 'Accept': 'application/json' }
        }).then(readJson);
    }

    function apiPost(url, body) {
        return fetch(url, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' },
            body: JSON.stringify(body || {})
        }).then(readJson);
    }

    function readJson(response) {
        return response.text().then(function (raw) {
            var data = null;
            try {
                data = raw ? JSON.parse(raw) : null;
            } catch (e) {
                data = null;
            }
            if (response.status === 401) {
                if (window.PrintHostSession) {
                    window.PrintHostSession.unauthorized('正在获取后台登录授权，请稍候…');
                }
                throw new Error('登录状态已失效，请刷新页面重新登录。');
            }
            if (!response.ok || (data && data.ok === false)) {
                throw new Error((data && (data.message || data.error)) || ('请求失败（HTTP ' + response.status + '）'));
            }
            return data || {};
        });
    }

    function openMask(id) {
        var mask = el(id);
        if (mask) {
            mask.classList.add('show');
        }
    }

    function closeMask(id) {
        var mask = el(id);
        if (mask) {
            mask.classList.remove('show');
        }
    }

    function isOpen(id) {
        var mask = el(id);
        return !!mask && mask.classList.contains('show');
    }

    function anyModalOpen() {
        return ['printParamsMask', 'printPreviewMask', 'printTaskMask', 'printLogMask'].some(isOpen);
    }

    /* ------------------------------------------------------------------ 打印日志 */

    // 动作键名与后端 SysPrintLogAction 常量一致；后端列表会带中文 actionText，
    // 这张表只用于「后端没给 actionText」（老数据 / 别的来源）时兜底显示
    var LOG_ACTION_TEXT = {
        invoke: '接口调用',
        claim: '认领任务',
        print: '打印',
        preview: '预览',
        cancel: '取消',
        fail: '失败'
    };

    /** 当前这次预览/打印对应的模板编码与任务号：认领的任务优先，其次是从列表打开的模板 */
    function activeTemplateCode() {
        if (state.pendingTask && state.pendingTask.templateCode) {
            return state.pendingTask.templateCode;
        }
        return (state.payload && state.payload.code) || '';
    }

    function activeTaskNo() {
        return (state.pendingTask && state.pendingTask.taskNo) || '';
    }

    function currentCopies() {
        var input = el('printCopies');
        var copies = input ? parseInt(input.value, 10) : 1;
        if (!isFinite(copies) || copies < 1) {
            copies = 1;
        }
        return Math.min(99, copies);
    }

    /**
     * 打印 / 预览动作回填日志。
     * 为什么不用 apiPost：它在 401 时会触发登录态续期提示，而日志只是旁路审计信息，
     * 不该因为一次后台写入把用户从预览页拽走。失败一律 console.warn，不打扰用户。
     */
    function writeLog(action, message) {
        var body = {
            templateCode: activeTemplateCode(),
            taskNo: activeTaskNo(),
            action: action,
            copies: currentCopies(),
            params: state.payloadData && typeof state.payloadData === 'object' ? state.payloadData : {},
            success: true,
            message: message || ''
        };
        try {
            fetch('/api/print/logs/write', {
                method: 'POST',
                credentials: 'same-origin',
                headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' },
                body: JSON.stringify(body)
            }).then(function (response) {
                if (!response.ok) {
                    console.warn('[print] 写打印日志失败：HTTP ' + response.status);
                }
            }).catch(function (error) {
                console.warn('[print] 写打印日志失败：', error);
            });
        } catch (error) {
            console.warn('[print] 写打印日志失败：', error);
        }
    }

    function renderLogRows() {
        var tbody = el('printLogTbody');
        if (!tbody) {
            return;
        }
        if (!state.logs.items.length) {
            tbody.innerHTML = '<tr><td colspan="9" class="bc-print-empty-cell">没有符合条件的打印日志。</td></tr>';
            return;
        }

        var html = '';
        state.logs.items.forEach(function (item) {
            var action = item.actionText || LOG_ACTION_TEXT[item.action] || text(item.action, '—');
            var message = text(item.message, '');
            // 浏览器里直接预览/打印时没有走「接口调用 → 认领」链路，也就没有任务号，显示 — 比空白清楚
            var taskNo = text(item.taskNo, '').trim();
            var templateCode = text(item.templateCode, '').trim();
            var copies = item.copies === null || item.copies === undefined || item.copies === ''
                ? '—'
                : text(item.copies, '—');
            html += '<tr>' +
                '<td>' + formatTime(item.createdTime) + '</td>' +
                '<td><code>' + escapeHtml(taskNo || '—') + '</code></td>' +
                '<td><code>' + escapeHtml(templateCode || '—') + '</code></td>' +
                '<td title="' + escapeHtml(text(item.templateTitle, '')) + '">' + escapeHtml(text(item.templateTitle, '')) + '</td>' +
                '<td>' + escapeHtml(action) + '</td>' +
                '<td>' + escapeHtml(copies) + '</td>' +
                '<td>' + escapeHtml(text(item.userName, '')) + '</td>' +
                '<td>' + escapeHtml(text(item.source, '')) + '</td>' +
                '<td title="' + escapeHtml(message) + '">' + escapeHtml(message) + '</td>' +
                '</tr>';
        });
        tbody.innerHTML = html;
    }

    function renderLogPager() {
        if (el('printLogTotalText')) {
            el('printLogTotalText').textContent = '共 ' + state.logs.total + ' 条';
        }
        if (el('printLogPageInfo')) {
            el('printLogPageInfo').textContent = state.logs.pageIndex + ' / ' + state.logs.totalPages;
        }
        if (el('printLogPrevBtn')) {
            el('printLogPrevBtn').disabled = state.logs.pageIndex <= 1;
        }
        if (el('printLogNextBtn')) {
            el('printLogNextBtn').disabled = state.logs.pageIndex >= state.logs.totalPages;
        }
    }

    function loadLogs() {
        var tbody = el('printLogTbody');
        if (!tbody) {
            return Promise.resolve();
        }
        tbody.innerHTML = '<tr><td colspan="9" class="bc-print-empty-cell">正在加载…</td></tr>';

        var query = '?templateCode=' + encodeURIComponent(state.logs.templateCode) +
            '&action=' + encodeURIComponent(state.logs.action) +
            '&pageIndex=' + state.logs.pageIndex +
            '&pageSize=' + state.logs.pageSize;

        return apiGet('/api/print/logs' + query).then(function (result) {
            var page = result.page || {};
            state.logs.items = page.datas || page.items || [];
            state.logs.total = page.totalCount || page.total || state.logs.items.length;
            state.logs.totalPages = Math.max(1, Math.ceil(state.logs.total / state.logs.pageSize));
            if (state.logs.pageIndex > state.logs.totalPages) {
                state.logs.pageIndex = state.logs.totalPages;
                return loadLogs();
            }
            renderLogRows();
            renderLogPager();
        }).catch(function (error) {
            tbody.innerHTML = '<tr><td colspan="9" class="bc-print-empty-cell">' + escapeHtml(error.message) + '</td></tr>';
        });
    }

    /* ------------------------------------------------------------------ 列表 */

    function renderCategoryOptions(items) {
        var select = el('printCategory');
        if (!select) {
            return;
        }
        var current = select.value;
        var categories = {};
        (items || []).forEach(function (item) {
            if (item && item.category) {
                categories[item.category] = true;
            }
        });

        var html = '<option value="">全部分类</option>';
        Object.keys(categories).sort().forEach(function (name) {
            html += '<option value="' + escapeHtml(name) + '">' + escapeHtml(name) + '</option>';
        });
        select.innerHTML = html;
        select.value = current;
    }

    function paramsCount(item) {
        if (!item) {
            return '—';
        }
        var raw = item.paramsDef;
        if (raw) {
            try {
                var parsed = typeof raw === 'string' ? JSON.parse(raw) : raw;
                if (Array.isArray(parsed)) {
                    return parsed.length + ' 个';
                }
            } catch (e) {
                return '—';
            }
        }
        if (Array.isArray(item.params)) {
            return item.params.length + ' 个';
        }
        return '—';
    }

    // 模板类型：0 = 网页打印（HTML/CSS 渲染后交浏览器打印），1 = 蓝牙打印（CPCL 指令直发标签机）
    // 列表里的类型列与查询条 #printType 的下拉口径必须一致，别在这里另写文案
    function typeTag(value) {
        return Number(value) === 1
            ? '<span class="bc-print-tag is-bluetooth">蓝牙打印</span>'
            : '<span class="bc-print-tag is-web">网页打印</span>';
    }

    function renderRows() {
        var tbody = el('printTbody');
        if (!tbody) {
            return;
        }
        if (!state.items.length) {
            tbody.innerHTML = '<tr><td colspan="8" class="bc-print-empty-cell">还没有打印模板，点右上角「+ 新建模板」开始设计。</td></tr>';
            return;
        }

        var html = '';
        state.items.forEach(function (item) {
            var code = text(item.code, '');
            var title = text(item.name || item.title, code);
            html += '<tr>' +
                '<td><code>' + escapeHtml(code) + '</code></td>' +
                '<td>' + escapeHtml(title) + '</td>' +
                '<td>' + (item.category ? '<span class="bc-print-tag">' + escapeHtml(item.category) + '</span>' : '—') + '</td>' +
                '<td>' + typeTag(item.templateType) + '</td>' +
                '<td>' + paramsCount(item) + '</td>' +
                '<td>v' + text(item.version, 1) + '</td>' +
                '<td>' + formatTime(item.updatedTime || item.createdTime) + '</td>' +
                /* 操作列同时挂后台网格的 .bc-col-actions：app.css 用它做右侧 sticky、表头灰底、
                   行悬停同步与 .16rem/.78rem 的按钮尺寸（见 app.css .bc-table-wrap .bc-table td.bc-col-actions） */
                '<td class="bc-col-actions bc-print-col-actions">' +
                '<button type="button" class="btn btn-primary btn-sm" data-act="preview" data-code="' + escapeHtml(code) + '">预览打印</button>' +
                '<button type="button" class="btn btn-outline-secondary btn-sm" data-act="design" data-code="' + escapeHtml(code) + '">设计</button>' +
                '<button type="button" class="btn btn-outline-secondary btn-sm" data-act="export" data-code="' + escapeHtml(code) + '">导出</button>' +
                // 只有蓝牙模板才有 CPCL 指令；网页打印模板给这颗按钮只会让人误点
                (Number(item.templateType) === 1
                    ? '<button type="button" class="btn btn-outline-secondary btn-sm" data-act="cpcl" data-code="' + escapeHtml(code) + '">CPCL 自测</button>'
                    : '') +
                '<button type="button" class="btn btn-outline-secondary btn-sm" data-act="copy" data-code="' + escapeHtml(code) + '" data-tenant="' + escapeHtml(item.tenantId || '') + '">复制</button>' +
                '<button type="button" class="btn btn-outline-danger btn-sm" data-act="delete" data-code="' + escapeHtml(code) + '" data-id="' + escapeHtml(item.id) + '">删除</button>' +
                '</td>' +
                '</tr>';
        });
        tbody.innerHTML = html;
    }

    function renderPager() {
        state.totalPages = Math.max(1, Math.ceil(state.total / state.pageSize));
        el('printTotalText').textContent = '共 ' + state.total + ' 条';
        el('printPageInfo').textContent = state.pageIndex + ' / ' + state.totalPages;
        el('printPrevBtn').disabled = state.pageIndex <= 1;
        el('printNextBtn').disabled = state.pageIndex >= state.totalPages;
    }

    function loadTemplates() {
        var query = '?keyword=' + encodeURIComponent(state.keyword) +
            '&category=' + encodeURIComponent(state.category) +
            '&pageIndex=' + state.pageIndex +
            '&pageSize=' + state.pageSize;
        // 空串不能拼到 int? 参数上（模型绑定会当成非法值），只在选了类型时带上
        if (state.templateType !== '') {
            query += '&templateType=' + encodeURIComponent(state.templateType);
        }

        el('printTbody').innerHTML = '<tr><td colspan="8" class="bc-print-empty-cell">正在加载…</td></tr>';

        return apiGet('/api/print/templates' + query).then(function (result) {
            var page = result.page || {};
            state.items = page.datas || page.items || [];
            state.total = page.totalCount || page.total || state.items.length;
            if (state.pageIndex > Math.ceil(state.total / state.pageSize) && state.total > 0) {
                state.pageIndex = Math.max(1, Math.ceil(state.total / state.pageSize));
                return loadTemplates();
            }
            renderRows();
            renderPager();
            renderCategoryOptions(state.items);
        }).catch(function (error) {
            el('printTbody').innerHTML = '<tr><td colspan="7" class="bc-print-empty-cell">' + escapeHtml(error.message) + '</td></tr>';
            toast(error.message, true);
        });
    }

    /* ------------------------------------------------------------------ 参数弹窗 */

    function parseParamsDef(payload) {
        var list = payload && payload.paramsDef;
        if (typeof list === 'string' && list) {
            try {
                list = JSON.parse(list);
            } catch (e) {
                list = [];
            }
        }
        if (!Array.isArray(list) || list.length === 0) {
            // 老模板 / 设计器没填参数定义时，退回到正文里的 params
            try {
                var doc = JSON.parse(payload.content || '{}');
                list = Array.isArray(doc.params) ? doc.params : [];
            } catch (e) {
                list = [];
            }
        }
        return (list || []).map(function (p, index) {
            return {
                name: (p && p.name) || ('p' + (index + 1)),
                label: (p && (p.label || p.name)) || ('参数' + (index + 1)),
                type: (p && p.type) || 'text',
                defaultValue: p && p.defaultValue !== undefined ? p.defaultValue : (p && p.default !== undefined ? p.default : ''),
                required: !!(p && p.required)
            };
        });
    }

    function buildParamsForm(params) {
        var form = el('printParamsForm');
        if (!params.length) {
            form.innerHTML = '<p class="bc-design-tip full">这个模板没有定义参数，直接生成预览即可。</p>';
            return;
        }

        var html = '';
        params.forEach(function (p) {
            var value = p.defaultValue === undefined || p.defaultValue === null ? '' : String(p.defaultValue);
            var required = p.required ? '<span class="required">*</span>' : '';
            var full = p.type === 'array' || p.type === 'json' || p.type === 'textarea' ? ' full' : '';
            html += '<label class="bc-print-field' + full + '">' +
                '<span>' + escapeHtml(p.label) + required + '</span>';

            if (p.type === 'boolean') {
                html += '<span class="bc-print-check"><input type="checkbox" data-param="' + escapeHtml(p.name) + '" data-type="boolean"' +
                    (value === 'true' ? ' checked' : '') + ' /><span>勾选为是</span></span>';
            } else if (p.type === 'array' || p.type === 'json' || p.type === 'textarea') {
                html += '<textarea class="form-control" rows="3" data-param="' + escapeHtml(p.name) + '" data-type="' + escapeHtml(p.type) +
                    '" placeholder="JSON 数组或对象，如 [{&quot;name&quot;:&quot;A&quot;,&quot;qty&quot;:1}]">' + escapeHtml(value) + '</textarea>';
            } else if (p.type === 'number') {
                html += '<input type="number" class="form-control" data-param="' + escapeHtml(p.name) + '" data-type="number" value="' + escapeHtml(value) + '" />';
            } else if (p.type === 'date') {
                html += '<input type="date" class="form-control" data-param="' + escapeHtml(p.name) + '" data-type="date" value="' + escapeHtml(value.slice(0, 10)) + '" />';
            } else if (p.type === 'select') {
                html += '<input type="text" class="form-control" data-param="' + escapeHtml(p.name) + '" data-type="text" value="' + escapeHtml(value) + '" />';
            } else {
                html += '<input type="text" class="form-control" data-param="' + escapeHtml(p.name) + '" data-type="text" value="' + escapeHtml(value) + '" />';
            }

            html += '</label>';
        });
        form.innerHTML = html;
    }

    function collectParams(params) {
        var data = {};
        var form = el('printParamsForm');
        params.forEach(function (p) {
            var node = form.querySelector('[data-param="' + p.name + '"]');
            var raw = '';
            if (node) {
                if (node.type === 'checkbox') {
                    raw = node.checked;
                } else {
                    raw = node.value;
                }
            }

            if (p.type === 'boolean') {
                data[p.name] = !!raw;
            } else if (p.type === 'number') {
                var n = parseFloat(raw);
                if (!isFinite(n)) {
                    n = 0;
                }
                data[p.name] = n;
            } else if (p.type === 'array' || p.type === 'json') {
                if (!raw) {
                    data[p.name] = [];
                } else {
                    try {
                        data[p.name] = JSON.parse(raw);
                    } catch (e) {
                        throw new Error('参数「' + p.label + '」不是合法的 JSON。');
                    }
                }
            } else if (p.type === 'textarea') {
                // 多行自由文本（如「巡检结论」「备注」）就是一段普通文字，不要当 JSON 解析，
                // 否则随便写一句话就报「不是合法的 JSON」，用户根本没法预览。
                data[p.name] = raw;
            } else {
                data[p.name] = raw;
            }

            if (p.required) {
                var value = data[p.name];
                var empty = value === null || value === undefined || value === '' ||
                    (Array.isArray(value) && value.length === 0);
                if (empty) {
                    throw new Error('请填写参数「' + p.label + '」。');
                }
            }
        });
        return data;
    }

    /**
     * 生成 CPCL 前把模板参数定义里的默认值补进来。
     * 预览/留档经常是「没填参数直接看结果」，这时 data 里没有键，cpcl.js 只能把 {TT} 原样发出去，
     * 看起来像「参数没替换」。这里只补空值，用户填过的值优先。
     */
    function withParamDefaults(doc, data) {
        var out = {};
        var source = data && typeof data === 'object' ? data : {};
        Object.keys(source).forEach(function (key) { out[key] = source[key]; });
        var list = doc && Array.isArray(doc.params) ? doc.params : [];
        list.forEach(function (param) {
            var name = param && param.name;
            if (!name) {
                return;
            }
            var value = out[name];
            if (value === undefined || value === null || value === '') {
                var fallback = param.defaultValue !== undefined ? param.defaultValue : param.default;
                if (fallback !== undefined && fallback !== null && fallback !== '') {
                    out[name] = fallback;
                }
            }
        });
        return out;
    }

    /* ------------------------------------------------------------------ 预览与打印 */

    /**
     * 预览模式的弹窗关闭：本页只服务一次打印，关掉参数/预览弹窗就等于「这次不打了」，
     * 所以直接把页面关掉（window.open 开的标签页能关；手输地址打开的兜底跳回列表页），
     * 否则用户会停在一个空白列表页上，还要自己再关一次浏览器标签。
     */
    function closeFlowMask(maskId) {
        if (PREVIEW_ONLY) {
            closePreviewPage();
            return;
        }
        closeMask(maskId);
    }

    /**
     * 渲染模板并决定要不要弹预览界面。
     * 「打印预览」开关（sys.printPreview）关闭时不留预览界面，渲染完直接调起浏览器打印对话框。
     */
    function renderAndMaybePrint(payload, data, subtitle) {
        if (state.info.previewEnabled === false) {
            renderPreview(payload, data, subtitle, true);
            doPrint();
            return;
        }

        renderPreview(payload, data, subtitle);
    }

    /**
     * 预览缩放：默认「适应整页」，另给「适应宽度 / 100% / ± 步进」，看不清字就自己放大看细节。
     * 比例只按**一张纸**算，多页与放大后都靠预览台滚动（stage 本身 overflow:auto）。
     * 早先按 baseH * pages.length 算总高：3 页的 A4 算出来只有 0.18，被下限夹到 0.2，
     * 纸面缩成巴掌大、字全糊在一起，用户根本看不出预览效果到底对不对。
     * mode: 'fit' 适应整页 / 'width' 适应宽度 / 'actual' 100% / 'custom'（value 为指定比例）
     */
    /** 滚动条实际占的宽度（插一个探针量一次就缓存下来） */
    var scrollbarW = -1;
    function scrollbarWidth(host) {
        if (scrollbarW >= 0) {
            return scrollbarW;
        }
        var probe = document.createElement('div');
        probe.style.cssText = 'position:absolute;top:-999px;left:-999px;width:60px;height:60px;'
            + 'overflow:scroll;visibility:hidden;pointer-events:none';
        host.appendChild(probe);
        scrollbarW = probe.offsetWidth - probe.clientWidth;
        probe.remove();
        return scrollbarW;
    }

    function applyPreviewZoom(mode, value) {
        var stage = el('printPreviewStage');
        if (!stage || !state.lastRender) {
            return;
        }
        var pages = stage.querySelectorAll('.rtpf-page');
        if (!pages.length) {
            return;
        }
        var baseW = (state.lastRender.width || 0) * 96 / 25.4;
        var baseH = (state.lastRender.height || 0) * 96 / 25.4;
        if (baseW <= 0 || baseH <= 0) {
            return;
        }
        // 不能用 clientWidth/clientHeight：它们会随「当前有没有滚动条」变，于是同一个「适应宽度」按钮
        // 第一次按满宽算出 112%、纸面撑出纵向滚动条之后第二次就按窄 15px 的宽度算出 110%。
        // 量不含滚动条的固定内容盒（offset - border - padding），需要滚动的那一轴再显式扣掉滚动条。
        var style = window.getComputedStyle(stage);
        var px = function (raw) { return parseFloat(raw) || 0; };
        var availW = stage.offsetWidth - px(style.borderLeftWidth) - px(style.borderRightWidth)
            - px(style.paddingLeft) - px(style.paddingRight) - 1;
        var availH = stage.offsetHeight - px(style.borderTopWidth) - px(style.borderBottomWidth)
            - px(style.paddingTop) - px(style.paddingBottom) - 1;
        if (availW <= 0 || availH <= 0) {
            return;
        }
        var zoom;
        if (mode === 'fit') {
            zoom = Math.min(availW / baseW, availH / baseH);
        } else if (mode === 'width') {
            // 适应宽度 = 横向铺满。A4 纵向必然溢出、会出现纵向滚动条占十几像素：先按满宽试算，
            // 一旦确认纵向会溢出就先把滚动条宽度扣掉，铺满后就不会再滚出横向滚动条。
            var full = availW / baseW;
            zoom = baseH * full > availH ? (availW - scrollbarWidth(stage)) / baseW : full;
        } else if (mode === 'actual') {
            zoom = 1;
        } else {
            mode = 'custom';
            zoom = value;
        }
        if (!isFinite(zoom) || zoom <= 0) {
            zoom = 1;
        }
        state.previewZoomMode = mode;
        // 自动档向下取整到整数百分比：四舍五入向上进 1% 就会宽出 1~2px、多一条滚动条（+1e-6 抵浮点尾巴）
        state.previewZoom = Math.floor(Math.max(0.2, Math.min(4, zoom)) * 100 + 1e-6) / 100;
        for (var i = 0; i < pages.length; i++) {
            pages[i].style.zoom = state.previewZoom;
        }
        stage.setAttribute('data-zoom', String(state.previewZoom));
        // 放大到超出可视宽度时改成左对齐：flex 的 align-items:center 会把超宽纸面顶进负向溢出区，
        // overflow:auto 滚不到左边（浏览器不给负 scrollLeft），表现为「左半页看不见」。
        stage.classList.toggle('is-overflow-x', baseW * state.previewZoom > availW + 1);
        var readout = el('printPreviewZoomText');
        if (readout) {
            var label = mode === 'fit' ? '适应整页' : mode === 'width' ? '适应宽度' : mode === 'actual' ? '100%' : '';
            readout.textContent = (label ? label + ' · ' : '') + Math.round(state.previewZoom * 100) + '%';
        }
    }

    /** 重新渲染/窗口尺寸变化后按当前模式重算（用户手动放过大的比例保持不变，未知模式按默认「适应宽度」） */
    function fitPreviewZoom() {
        if (state.previewZoomMode === 'custom') {
            applyPreviewZoom('custom', state.previewZoom);
            return;
        }
        var mode = state.previewZoomMode === 'fit' ? 'fit' : state.previewZoomMode === 'actual' ? 'actual' : 'width';
        applyPreviewZoom(mode);
    }

    function renderPreview(payload, data, subtitle, suppressMask) {
        var container = el('printPreviewStage');
        container.innerHTML = '';

        var doc;
        try {
            doc = JSON.parse(payload.content || '{}');
        } catch (e) {
            throw new Error('模板正文不是合法的 .rtpf 内容：' + e.message);
        }

        var result = window.RtpfEngine.renderInto(container, doc, data);
        if (!result) {
            throw new Error('模板渲染失败。');
        }

        state.lastRender = result;
        // 记住这次预览用的参数：打印日志要把 params 一起回填，否则审计时看不到「打的什么内容」
        state.payloadData = data;
        // 蓝牙打印要用「解析后的 .rtpf」和「本次参数」重新生成 CPCL，这里一并留住
        state.previewDoc = doc;
        state.previewType = payload.templateType === 1 ? 1 : 0;
        state.previewCode = payload.code || '';
        el('printPreviewTitle').textContent = '打印预览 · ' + text(payload.title || payload.name, payload.code);
        el('printPreviewSub').textContent = subtitle || ('模板 ' + payload.code + (payload.version ? (' · v' + payload.version) : ''));
        el('printPreviewHint').textContent = '共 ' + result.pages.length + ' 页 · 纸张 ' +
            result.width + '×' + result.height + 'mm' + (state.previewType === 1 ? ' · 蓝牙打印（CPCL）' : '');
        // 蓝牙模板才需要「发到蓝牙打印机」；网页打印模板留着那颗按钮只会让人误点
        var blueBtn = el('printPreviewBluetooth');
        if (blueBtn) {
            blueBtn.hidden = state.previewType !== 1;
        }
        // 同一份 CPCL 指令可以单独「留档」到文件管理：用户核对指令是否正确，不必真的连打印机
        var cpclBtn = el('printPreviewCpcl');
        if (cpclBtn) {
            cpclBtn.hidden = state.previewType !== 1;
        }
        // 关掉「打印预览」时直接把预览界面省掉（suppressMask），但渲染与日志照旧
        if (!suppressMask) {
            // 每次打开都回到「适应宽度」：上一条模板放过大的比例（可能 400%）套到新模板上会直接糊掉，
            // 而「适应整页」在 A4 多页时只有 ~55%，字看不清
            state.previewZoomMode = 'width';
            state.previewZoom = 1;
            openMask('printPreviewMask');
            // 弹窗淡入（.bc-modal 有 0.2s 动画）与布局要一两帧后才量得到真实可视区，
            // 所以连排两帧再算「适应」比例；窗口尺寸变化时 bind() 里会再算一次
            requestAnimationFrame(function () {
                fitPreviewZoom();
                requestAnimationFrame(fitPreviewZoom);
            });
        }
        // 打开预览即视为一次「预览」动作（认领任务流程会带 taskNo，从列表直接预览时 taskNo 为空）
        writeLog(suppressMask ? 'print' : 'preview',
            (suppressMask ? '直接打印（已关闭预览）：' : '打开预览：') + text(payload.title || payload.name, payload.code));
    }

    function doPrint() {
        if (!state.lastRender || !state.lastRender.pages.length) {
            toast('没有可打印的内容。', true);
            return;
        }

        var copies = parseInt(el('printCopies').value, 10);
        if (!isFinite(copies) || copies < 1) {
            copies = 1;
        }
        copies = Math.min(99, copies);

        var root = el('printPrintRoot');
        if (!root) {
            root = document.createElement('div');
            root.id = 'printPrintRoot';
            document.body.appendChild(root);
        }
        root.innerHTML = '';

        // 份数：多份就重复整份页面（浏览器不认 @page 之外的份数设置）
        for (var copy = 0; copy < copies; copy++) {
            state.lastRender.pages.forEach(function (page) {
                var clone = page.cloneNode(true);
                // 预览台为了「一张纸铺满可视区」给 .rtpf-page 写了内联 zoom（见 fitPreviewZoom），
                // 克隆必须把它清掉：否则打印/存 PDF 时整页内容按预览比例缩小、堆在纸张左上角，
                // 看起来就是「PDF 只有巴掌大一块内容」。纸张尺寸本身由下面注入的 @page 决定。
                clone.style.zoom = '';
                clone.style.transform = '';
                root.appendChild(clone);
            });
        }

        var style = el('printPageStyle');
        if (!style) {
            style = document.createElement('style');
            style.id = 'printPageStyle';
            document.head.appendChild(style);
        }
        style.textContent = '@page { size: ' + state.lastRender.width + 'mm ' + state.lastRender.height + 'mm; margin: 0; }';

        var cleanup = function () {
            window.removeEventListener('afterprint', cleanup);
            root.innerHTML = '';
        };
        window.addEventListener('afterprint', cleanup);

        window.print();
        setTimeout(cleanup, 1500);
        // 浏览器不回报「用户到底点没点确定」，print() 返回即视为已提交打印；
        // 审计只关心「谁在什么时候打了哪张模板几份」，所以这里只记动作不记纸张结果
        writeLog('print', '浏览器打印 ' + copies + ' 份');
    }

    /**
     * 蓝牙打印：把当前预览的模板转成 CPCL 指令，按 Web Bluetooth 发给已配对的标签机。
     * 必须由点击直接触发（浏览器要求 requestDevice 挂在用户手势上），所以只在预览弹窗里以按钮形式提供。
     */
    function doBluetoothPrint() {
        var button = el('printPreviewBluetooth');
        if (!state.previewDoc) {
            toast('没有可打印的模板。', true);
            return;
        }
        if (!window.RtpfCpcl || !window.BtPrinter) {
            toast('蓝牙打印脚本未加载，请刷新页面重试。', true);
            return;
        }
        if (!window.BtPrinter.available()) {
            toast('当前浏览器不支持 Web Bluetooth，请改用 Chrome / Edge（并在 https 或本机地址下打开）。', true);
            return;
        }

        var copies = parseInt(el('printCopies').value, 10);
        if (!isFinite(copies) || copies < 1) {
            copies = 1;
        }
        copies = Math.min(99, copies);

        var original = button ? button.textContent : '';
        if (button) {
            button.disabled = true;
            button.textContent = '正在生成…';
        }

        var job = null;
        var cpclData = withParamDefaults(state.previewDoc, state.payloadData || {});
        Promise.resolve()
            .then(function () {
                // CPCL 生成是纯计算（canvas 栅格化），同步跑会卡住按钮文案，所以放进微任务后先让 UI 刷一次
                return new Promise(function (resolve) {
                    setTimeout(function () {
                        resolve(window.RtpfCpcl.build(state.previewDoc, cpclData, { copies: copies }));
                    }, 0);
                });
            })
            .then(function (built) {
                job = built;
                if (!job || !job.bytes || !job.bytes.length) {
                    throw new Error('没有生成任何 CPCL 内容。');
                }
                // 降级警告（图片跨域、条码类型不认识等）不拦发送，但要让人知道打出来会缺什么
                if (job.warnings && job.warnings.length) {
                    toast('已生成 CPCL，有 ' + job.warnings.length + ' 处降级：' + job.warnings[0], true);
                }
                // 这次要发给标签机的指令 = 「打印接口」返回的 CPCL：先留档一份到文件管理，失败不影响打印
                archiveCpcl(state.previewCode, job, cpclData, false).catch(function () { /* 留档失败不拦发送 */ });
                if (button) {
                    button.textContent = '连接打印机…';
                }
                return window.BtPrinter.connect();
            })
            .then(function (info) {
                var name = (info && info.name) || window.BtPrinter.deviceName() || '蓝牙打印机';
                toast('已连接 ' + name + '，开始发送 ' + job.bytes.length + ' 字节…');
                return window.BtPrinter.send(job.bytes, function (sent, total) {
                    if (button && total > 0) {
                        button.textContent = '发送中 ' + Math.round(sent / total * 100) + '%';
                    }
                });
            })
            .then(function () {
                toast('已发送到蓝牙打印机（' + job.bytes.length + ' 字节）。');
                writeLog('print', '蓝牙打印（CPCL）' + copies + ' 份 · ' + job.bytes.length + ' 字节');
            })
            .catch(function (error) {
                toast((error && error.message) || '蓝牙打印失败。', true);
            })
            .then(function () {
                if (button) {
                    button.disabled = false;
                    button.textContent = original || '蓝牙打印';
                }
            });
    }

    /**
     * 把这次真正要发给蓝牙打印机的 CPCL 指令留档到文件管理。
     * 内容只可能是指令文本（服务端还会拒掉模板 JSON 与空内容），openFile=true 时直接打开给用户核对。
     */
    function archiveCpcl(code, job, data, openFile) {
        return apiPost('/api/print/cpcl/test', {
            code: code || '',
            params: data || {},
            content: job.text,
            copies: 1,
            dpi: job.dpi,
            warnings: JSON.stringify(job.warnings || [])
        }).then(function (result) {
            var file = result.file || {};
            writeLog('cpcl', 'CPCL 指令留档：' + text(file.fileName, ''));
            if (openFile && file.url) {
                window.open(file.url, '_blank');
            }
            return file;
        });
    }

    /**
     * CPCL 自测：把模板转成 CPCL 指令，POST 给打印服务留档（BaseCore 落文件管理），
     * 然后直接打开文件，用户可以逐条核对指令是否正确。只对蓝牙模板（templateType=1）提供。
     */
    function generateCpclTest(payload, data) {
        if (!window.RtpfCpcl) {
            toast('CPCL 生成脚本未加载，请刷新页面重试。', true);
            return;
        }

        var doc;
        try {
            doc = JSON.parse(payload.content || '{}');
        } catch (e) {
            toast('模板正文不是合法的 .rtpf 内容：' + e.message, true);
            return;
        }

        state.cpclMode = false;
        try { closeMask('printParamsMask'); } catch (e) { /* 无参数时本来就没开弹窗 */ }
        toast('正在生成 CPCL 指令…');
        var cpclData = withParamDefaults(doc, data || {});

        Promise.resolve()
            .then(function () {
                // 与蓝牙打印一样放进下一轮事件循环：栅格化是同步计算，先让提示文案刷出来
                return new Promise(function (resolve) {
                    setTimeout(function () {
                        resolve(window.RtpfCpcl.build(doc, cpclData, { copies: 1 }));
                    }, 0);
                });
            })
            .then(function (job) {
                if (!job || !job.text) {
                    throw new Error('没有生成任何 CPCL 内容。');
                }
                if (job.warnings && job.warnings.length) {
                    toast('已生成 CPCL，有 ' + job.warnings.length + ' 处降级：' + job.warnings[0], true);
                }
                return archiveCpcl(payload.code, job, cpclData, true).then(function (file) {
                    toast('CPCL 已上传文件管理：' + text(file.fileName, ''));
                });
            })
            .catch(function (error) {
                toast((error && error.message) || 'CPCL 自测失败。', true);
            });
    }

    /* ------------------------------------------------------------------ 待打印任务 */

    function completeTask(task, success, message) {
        if (!task) {
            return Promise.resolve();
        }
        return apiPost('/api/print/tasks/complete', {
            id: task.id,
            success: !!success,
            message: message || ''
        }).catch(function () { /* 回执失败不影响用户已经打出来的纸 */ });
    }

    function showTaskPreview(task) {
        state.pendingTask = task;
        // 任务上的份数要回填到预览弹窗：以前这里固定 1 份，外部按 3 份投过来的任务只会打 1 份
        var taskCopies = parseInt(task.copies, 10);
        el('printCopies').value = isFinite(taskCopies) && taskCopies > 0 ? Math.min(99, taskCopies) : 1;
        var data = {};
        try {
            data = task.params ? (typeof task.params === 'string' ? JSON.parse(task.params) : task.params) : {};
        } catch (e) {
            toast('任务参数不是合法 JSON，按空参数预览。', true);
            data = {};
        }

        renderPreview({
            code: task.templateCode,
            title: task.templateTitle || task.templateCode,
            content: task.content || task.templateContent || '',
            version: ''
        }, data, '任务号 ' + text(task.taskNo, '') + ' · 来源 ' + text(task.source, 'API'));
    }

    function claimAndPreview(taskId) {
        return apiPost('/api/print/tasks/claim', { id: taskId }).then(function (result) {
            if (!result.task) {
                toast('这个任务已经被其它终端认领了。', true);
                return;
            }
            var task = result.task;
            // 认领回执只带任务行，模板正文要再取一次
            return apiPost('/api/print/templates/payload', { code: task.templateCode }).then(function (payloadResult) {
                var template = payloadResult.template || {};
                task.content = template.content || '';
                task.templateTitle = template.title || template.name || task.templateCode;
                showTaskPreview(task);
            });
        }).catch(function (error) {
            toast(error.message, true);
        });
    }

    function pollPending() {
        if (state.polling || !el('printAutoPoll') || !el('printAutoPoll').checked) {
            return;
        }
        if (anyModalOpen() || !document.hasFocus()) {
            return;
        }

        state.polling = true;
        apiGet('/api/print/tasks/pending?take=' + state.info.pendingBatchSize).then(function (result) {
            var tasks = result.tasks || [];
            if (!tasks.length) {
                return;
            }
            toast('收到 ' + tasks.length + ' 个待打印任务。');
            return claimAndPreview(tasks[0].id);
        }).catch(function () {
            /* 轮询失败静默（多数是登录态过期，下一次操作会提示） */
        }).then(function () {
            state.polling = false;
        });
    }

    function loadTaskList() {
        var tbody = el('printTaskTbody');
        tbody.innerHTML = '<tr><td colspan="7" class="bc-print-empty-cell">正在加载…</td></tr>';

        return apiGet('/api/print/tasks?status=0&pageIndex=1&pageSize=50').then(function (result) {
            var page = result.page || {};
            var tasks = page.datas || page.items || [];
            if (!tasks.length) {
                tbody.innerHTML = '<tr><td colspan="7" class="bc-print-empty-cell">没有待打印任务。外部系统调用 <code>/api/PrintJob/Invoke</code> 后这里会出现。</td></tr>';
                return;
            }

            var html = '';
            tasks.forEach(function (task) {
                var summary = text(task.params, '');
                if (summary.length > 60) {
                    summary = summary.slice(0, 60) + '…';
                }
                html += '<tr>' +
                    '<td><code>' + escapeHtml(text(task.taskNo, '')) + '</code></td>' +
                    '<td>' + escapeHtml(text(task.templateTitle || task.templateCode, '')) + '</td>' +
                    '<td title="' + escapeHtml(text(task.params, '')) + '">' + escapeHtml(summary || '—') + '</td>' +
                    '<td>' + escapeHtml(text(task.source, 'API')) + '</td>' +
                    '<td>' + escapeHtml(String(task.copies || 1)) + '</td>' +
                    '<td>' + formatTime(task.createdTime) + '</td>' +
                    '<td class="bc-col-actions bc-print-col-actions"><button type="button" class="btn btn-primary btn-sm" data-task="' + escapeHtml(task.id) + '">认领打印</button></td>' +
                    '</tr>';
            });
            tbody.innerHTML = html;
        }).catch(function (error) {
            tbody.innerHTML = '<tr><td colspan="6" class="bc-print-empty-cell">' + escapeHtml(error.message) + '</td></tr>';
        });
    }

    /* ------------------------------------------------------------------ 事件绑定 */

    /**
     * 打开某个模板的预览流程：取模板正文 → 生成参数表单 → 弹参数弹窗 → 「生成预览」渲染。
     * 列表里的「预览打印」按钮与后台直达链接（/print?code=…&preview=1&embed=1）共用这一条链路；
     * 模板没有参数时直接渲染预览，不让用户对着一个空弹窗再点一次。
     */
    function openPreviewFor(code, button, asCpcl) {
        if (!code) {
            return Promise.resolve();
        }
        if (button) {
            button.disabled = true;
        }
        // 从列表直接预览时必须清掉上一次认领的任务：否则日志里的 taskNo / 模板编码会串到旧任务上
        state.pendingTask = null;
        // 「CPCL 自测」只是借用参数弹窗与模板取数链路，提交后不渲染预览、不调起打印
        state.cpclMode = !!asCpcl;
        // loadInfo 里带着「打印预览」开关：关掉时不留预览界面，取到正文直接打
        return loadInfo().then(function () {
            return apiPost('/api/print/templates/payload', { code: code });
        }).then(function (result) {
            var payload = result.template || {};
            state.payload = payload;
            var params = parseParamsDef(payload);
            buildParamsForm(params);
            el('printParamsTitle').textContent = (state.cpclMode ? 'CPCL 自测 · ' : '填写打印参数 · ') +
                text(payload.title || payload.name, code);
            el('printParamsSub').textContent = state.cpclMode
                ? ('模板 ' + code + (params.length ? ' 需要 ' + params.length + ' 个参数，' : ' 没有定义参数，') +
                    '生成 CPCL 指令后上传到文件管理，可在文件管理里打开核对。')
                : (params.length
                    ? ('模板 ' + code + ' 需要 ' + params.length + ' 个参数，填好后生成预览。')
                    : ('模板 ' + code + ' 没有定义参数，直接生成预览。'));
            if (!params.length) {
                if (state.cpclMode) {
                    generateCpclTest(payload, {});
                    return;
                }
                renderAndMaybePrint(payload, {}, text(payload.title || payload.name, code));
                return;
            }
            openMask('printParamsMask');
        }).catch(function (error) {
            toast(error.message, true);
        }).then(function () {
            if (button) {
                button.disabled = false;
            }
        });
    }

    function bind() {
        // 预览弹窗开着时窗口尺寸变了要重算「适应」比例（只对可见的预览做，列表页没有 stage 内容）
        window.addEventListener('resize', function () {
            var mask = el('printPreviewMask');
            if (mask && mask.classList.contains('show')) {
                fitPreviewZoom();
            }
        });

        var keyword = el('printKeyword');
        if (keyword) {
            keyword.addEventListener('keydown', function (event) {
                if (event.key === 'Enter') {
                    state.keyword = keyword.value.trim();
                    state.pageIndex = 1;
                    loadTemplates();
                }
            });
        }

        el('printQueryBtn').addEventListener('click', function () {
            state.keyword = el('printKeyword').value.trim();
            state.category = el('printCategory').value;
            state.templateType = el('printType').value;
            state.pageIndex = 1;
            loadTemplates();
        });

        el('printResetBtn').addEventListener('click', function () {
            el('printKeyword').value = '';
            el('printCategory').value = '';
            el('printType').value = '';
            state.keyword = '';
            state.category = '';
            state.templateType = '';
            state.pageIndex = 1;
            loadTemplates();
        });

        el('printType').addEventListener('change', function () {
            state.templateType = el('printType').value;
            state.pageIndex = 1;
            loadTemplates();
        });

        el('printCategory').addEventListener('change', function () {
            state.category = el('printCategory').value;
            state.pageIndex = 1;
            loadTemplates();
        });

        el('printPageSize').addEventListener('change', function () {
            state.pageSize = parseInt(el('printPageSize').value, 10) || 15;
            state.pageIndex = 1;
            loadTemplates();
        });

        el('printPrevBtn').addEventListener('click', function () {
            if (state.pageIndex > 1) {
                state.pageIndex--;
                loadTemplates();
            }
        });

        el('printNextBtn').addEventListener('click', function () {
            if (state.pageIndex < state.totalPages) {
                state.pageIndex++;
                loadTemplates();
            }
        });

        el('printTbody').addEventListener('click', function (event) {
            var button = event.target.closest('button[data-act]');
            if (!button) {
                return;
            }
            var code = button.getAttribute('data-code');
            var action = button.getAttribute('data-act');

            if (action === 'design') {
                window.location.href = '/design?code=' + encodeURIComponent(code);
                return;
            }

            if (action === 'export') {
                window.location.href = '/api/print/templates/export?code=' + encodeURIComponent(code);
                return;
            }

            if (action === 'cpcl') {
                // 蓝牙模板：走与预览相同的取数/参数流程，提交后只生成并上传 CPCL，不打印
                openPreviewFor(code, button, true);
                return;
            }

            if (action === 'copy') {                // 服务端克隆元数据 + 正文并另存一份 .rtpf；新编码由服务端生成（源编码 + 4 位随机）
                // 带上行所属租户：平台管理员在「全部租户」视图下复制时，服务端才不会按 Code 命中别的租户的同名模板
                var copyTenant = button.getAttribute('data-tenant') || '';
                apiPost('/api/print/templates/copy', copyTenant ? { code: code, tenantId: copyTenant } : { code: code }).then(function (result) {
                    var data = result.data || {};
                    var newCode = data.code || '';
                    toast(newCode ? '模板已复制：' + newCode : '模板已复制。');
                    loadTemplates();
                }).catch(function (error) {
                    toast(error.message, true);
                });
                return;
            }

            if (action === 'delete') {
                if (!window.confirm('删除模板「' + code + '」？删除后不可恢复。')) {
                    return;
                }
                apiPost('/api/print/templates/delete', { ids: [button.getAttribute('data-id')] }).then(function () {
                    toast('删除成功。');
                    loadTemplates();
                }).catch(function (error) {
                    toast(error.message, true);
                });
                return;
            }

            // 预览打印：先取模板 → 弹参数 → 渲染
            openPreviewFor(code, button);
        });

        // 参数弹窗（预览模式下关掉弹窗就等于放弃这次打印 → 连页面一起关，见 closeFlowMask）
        el('printParamsClose').addEventListener('click', function () { closeFlowMask('printParamsMask'); });
        el('printParamsCancel').addEventListener('click', function () { closeFlowMask('printParamsMask'); });
        el('printParamsOk').addEventListener('click', function () {
            var params = parseParamsDef(state.payload);
            var data;
            try {
                data = collectParams(params);
            } catch (error) {
                toast(error.message, true);
                return;
            }
            state.payloadData = data;
            try {
                closeMask('printParamsMask');
                if (state.cpclMode) {
                    generateCpclTest(state.payload, data);
                    return;
                }
                renderAndMaybePrint(state.payload, data);
            } catch (error) {
                toast(error.message, true);
            }
        });

        // 预览弹窗
        el('printPreviewClose').addEventListener('click', function () { closeFlowMask('printPreviewMask'); });
        el('printPreviewCancel').addEventListener('click', function () { closeFlowMask('printPreviewMask'); });
        el('printPreviewPrint').addEventListener('click', doPrint);
        // 预览缩放：多页 A4 按整页算只有 ~55%，字看不清就自己放大；打印仍按真实毫米出纸
        [['printPreviewZoomOut', function () { applyPreviewZoom('custom', state.previewZoom - 0.1); }],
            ['printPreviewZoomIn', function () { applyPreviewZoom('custom', state.previewZoom + 0.1); }],
            ['printPreviewZoomFit', function () { applyPreviewZoom('fit'); }],
            ['printPreviewZoomWidth', function () { applyPreviewZoom('width'); }],
            ['printPreviewZoomActual', function () { applyPreviewZoom('actual'); }]
        ].forEach(function (pair) {
            var button = el(pair[0]);
            if (button) {
                button.addEventListener('click', pair[1]);
            }
        });
        // 蓝牙打印按钮只在蓝牙模板（templateType=1）时显示，渲染预览时由 renderPreview 控制 hidden
        var blueBtn = el('printPreviewBluetooth');
        if (blueBtn) {
            blueBtn.hidden = true;
            blueBtn.addEventListener('click', doBluetoothPrint);
        }

        // 留档 CPCL：不连打印机，直接把「这次打印会发出去的指令」生成并上传文件管理，然后打开给用户看
        var cpclBtn = el('printPreviewCpcl');
        if (cpclBtn) {
            cpclBtn.hidden = true;
            cpclBtn.addEventListener('click', function () {
                if (!state.previewDoc || !window.RtpfCpcl) {
                    toast('没有可生成的 CPCL 指令。', true);
                    return;
                }
                var button = cpclBtn;
                var original = button.textContent;
                var copies = parseInt(el('printCopies').value, 10);
                if (!isFinite(copies) || copies < 1) {
                    copies = 1;
                }
                copies = Math.min(99, copies);
                button.disabled = true;
                button.textContent = '正在生成…';
                toast('正在生成 CPCL 指令…');
                var cpclData = withParamDefaults(state.previewDoc, state.payloadData || {});
                Promise.resolve()
                    .then(function () {
                        return new Promise(function (resolve) {
                            setTimeout(function () {
                                resolve(window.RtpfCpcl.build(state.previewDoc, cpclData, { copies: 1 }));
                            }, 0);
                        });
                    })
                    .then(function (job) {
                        if (!job || !job.text) {
                            throw new Error('没有生成任何 CPCL 内容。');
                        }
                        return archiveCpcl(state.previewCode, job, cpclData, true);
                    })
                    .then(function (file) {
                        toast('CPCL 已上传文件管理：' + text(file.fileName, ''));
                    })
                    .catch(function (error) {
                        toast((error && error.message) || 'CPCL 留档失败。', true);
                    })
                    .then(function () {
                        button.disabled = false;
                        button.textContent = original;
                    });
            });
        }
        el('printPreviewDone').addEventListener('click', function () {
            var task = state.pendingTask;
            state.pendingTask = null;
            closeMask('printPreviewMask');
            var receipt = task
                ? completeTask(task, true, '已在浏览器完成打印').then(function () {
                    toast('已回执：任务 ' + text(task.taskNo, '') + ' 打印完成。');
                })
                : Promise.resolve();
            // 预览模式打完就结束：列表页那套「继续留在本页」的语义在这里没有意义
            receipt.then(function () {
                if (PREVIEW_ONLY) {
                    closePreviewPage();
                }
            });
        });

        // 预览模式横幅上的「关闭页面」
        var previewExit = el('printPreviewModeExit');
        if (previewExit) {
            previewExit.addEventListener('click', closePreviewPage);
        }

        // 待打印任务
        el('printTasksBtn').addEventListener('click', function () {
            openMask('printTaskMask');
            loadTaskList();
        });
        el('printTaskClose').addEventListener('click', function () { closeMask('printTaskMask'); });
        el('printTaskCancel').addEventListener('click', function () { closeMask('printTaskMask'); });
        el('printTaskRefresh').addEventListener('click', loadTaskList);
        el('printTaskTbody').addEventListener('click', function (event) {
            var button = event.target.closest('button[data-task]');
            if (!button) {
                return;
            }
            closeMask('printTaskMask');
            claimAndPreview(button.getAttribute('data-task'));
        });

        // 打印日志（只读审计）
        el('printLogsBtn').addEventListener('click', function () {
            openMask('printLogMask');
            loadLogs();
        });
        el('printLogClose').addEventListener('click', function () { closeMask('printLogMask'); });
        el('printLogCancel').addEventListener('click', function () { closeMask('printLogMask'); });
        el('printLogQueryBtn').addEventListener('click', function () {
            state.logs.templateCode = el('printLogTemplateCode').value.trim();
            state.logs.action = el('printLogAction').value;
            state.logs.pageIndex = 1;
            loadLogs();
        });
        el('printLogTemplateCode').addEventListener('keydown', function (event) {
            if (event.key === 'Enter') {
                el('printLogQueryBtn').click();
            }
        });
        el('printLogPrevBtn').addEventListener('click', function () {
            if (state.logs.pageIndex > 1) {
                state.logs.pageIndex--;
                loadLogs();
            }
        });
        el('printLogNextBtn').addEventListener('click', function () {
            if (state.logs.pageIndex < state.logs.totalPages) {
                state.logs.pageIndex++;
                loadLogs();
            }
        });

        // 导入 .rtpf
        el('printImportBtn').addEventListener('click', function () { el('printImportFile').click(); });
        el('printImportFile').addEventListener('change', function () {
            var file = el('printImportFile').files && el('printImportFile').files[0];
            if (!file) {
                return;
            }
            var reader = new FileReader();
            reader.onload = function () {
                var doc;
                try {
                    doc = JSON.parse(String(reader.result));
                } catch (e) {
                    toast('选择的文件不是合法的 .rtpf（JSON）内容。', true);
                    return;
                }
                var normalized = window.RtpfEngine.normalize(doc);
                apiPost('/api/print/templates/save', {
                    code: normalized.name,
                    name: normalized.name,
                    category: '',
                    paramsDef: JSON.stringify(normalized.params || []),
                    content: JSON.stringify(normalized)
                }).then(function () {
                    toast('导入成功。');
                    loadTemplates();
                }).catch(function (error) {
                    toast(error.message, true);
                });
            };
            reader.readAsText(file, 'utf-8');
            el('printImportFile').value = '';
        });

        // 「退出登录」绑在外壳脚本 print-shell.js 里：/print 与 /design 共用同一颗按钮，
        // 以前只在本文件绑，进到设计器页面后那颗按钮就没人管了。

        // Esc 关闭最上层弹窗（预览模式下等同放弃本次打印 → 关页面）
        document.addEventListener('keydown', function (event) {
            if (event.key !== 'Escape') {
                return;
            }
            ['printPreviewMask', 'printParamsMask', 'printTaskMask', 'printLogMask'].forEach(function (id) {
                if (isOpen(id)) {
                    closeFlowMask(id);
                }
            });
        });
    }

    /**
     * 读一次外壳参数（当前身份 / 轮询间隔 / 打印预览开关），结果缓存进 state.info。
     * 预览模式也要读：模板没有参数时 /api/print/info 决定「渲染完是弹预览还是直接打」。
     */
    var infoPromise = null;
    function loadInfo() {
        if (infoPromise) {
            return infoPromise;
        }

        infoPromise = apiGet('/api/print/info').then(function (info) {
            state.info.pollSeconds = info.pollSeconds || 5;
            state.info.pendingBatchSize = info.pendingBatchSize || 20;
            // 字段缺省/读取失败一律按开启处理：宁可多弹一次预览，也不要静默直接打印
            state.info.previewEnabled = info.previewEnabled !== false;
            var userText = el('printUserText');
            if (userText) {
                if (window.bcPrintShell && window.bcPrintShell.renderIdentity) {
                    // 与设计器页共用同一份文案口径，避免两边写法漂移
                    window.bcPrintShell.renderIdentity(info);
                } else {
                    userText.textContent = (info.userName || '当前用户') +
                        (info.tenantId ? ' · ' + info.tenantId : '');
                }
            }
            return info;
        }).catch(function (error) {
            var userText = el('printUserText');
            if (userText) {
                userText.textContent = error.message;
            }
            throw error;
        });

        return infoPromise;
    }

    function startPolling() {
        if (state.timer) {
            clearInterval(state.timer);
        }
        var seconds = Math.max(2, state.info.pollSeconds || 5);
        state.timer = setInterval(pollPending, seconds * 1000);
    }

    function init() {
        bind();

        if (PREVIEW_ONLY) {
            // 列表、查询、分页、接单轮询全部跳过：预览模式只需要「参数 → 预览 → 打印」
            var bannerText = el('printPreviewBannerText');
            var presetCode = (startQuery.get('code') || '').trim();
            if (bannerText) {
                bannerText.textContent = presetCode ? ('预览打印 · ' + presetCode) : '预览打印';
            }
            // 仍然要读外壳参数：里面的 previewEnabled 决定要不要弹预览界面；读失败不影响手动点打印
            loadInfo().catch(function () { /* 已在 loadInfo 里提示 */ });
        } else {
            loadInfo().then(function () {
                startPolling();
            }).catch(function () { /* 提示已在 loadInfo 里做过 */ });

            loadTemplates();
        }

        // 后台「预览打印」入口直接开页：/print?code=…&ticket=…&preview=1&embed=1。
        // 带票据时先等 ticket.js 兑换（成功后它会 reload 一次，票据从地址上消失），
        // 所以这里只处理「已经没有票据」的那一次加载，避免在会话建立之前就把请求打出去。
        var query = new URLSearchParams(window.location.search || '');
        var directCode = (query.get('code') || '').trim();
        var carryingTicket = !!(query.get('ticket') || query.get('token')) ||
            /(?:^#|&)(?:Ticket|ticket|token)=/.test(window.location.hash || '');
        if (directCode && !carryingTicket) {
            // 先等开关到位再决定「弹预览还是不弹直接打」，避免抢在 info 之前渲染
            loadInfo().catch(function () { /* 读不到就按默认开启继续 */ })
                .then(function () { openPreviewFor(directCode); });
        }
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();
