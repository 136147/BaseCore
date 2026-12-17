/*
    报表大屏渲染（工作台独立页面 /screen/?code=…）。
    ------------------------------------------------------------------
    为什么在大屏这边用纯 JS 重写一遍：大屏要由报表服务（BaseCore.ReportHost）自己提供，
    而报表服务是静态站点 + 接口代理，没有 Blazor 宿主，所以画布/图表两种模型
    在这里按后台同一个视觉口径（app.css 里的 .bc-screen-* / .bc-canvas-* / .bc-report-*）
    重新渲染一次。数据仍然走本服务的 /api 代理，鉴权用地址里的令牌。
*/
(function () {
    'use strict';

    // 本脚本在 <挂载根>/screen/ 下，挂载根 = 自身地址去掉文件名再上一级：
    // 站点根部署是 http://host:5499/，IIS 子应用下是 http://host:8888/report/。
    // api/host-info 不能写死站点根绝对路径，否则子应用下会打到根站点（BaseCore）去 404。
    var APP_ROOT = (function () {
        var script = document.currentScript;
        if (script && script.src) { return script.src.replace(/[^/]*$/, '').replace(/[^/]*\/$/, ''); }
        return location.origin + '/';
    })();

    var REFRESH_SECONDS = 60;
    var MAX_TABLE_ROWS = 200;
    var CHART_COLORS = ['#2563eb', '#0ea5e9', '#10b981', '#f59e0b', '#ef4444', '#8b5cf6', '#14b8a6', '#f97316'];

    /* 挂载路径 + 后台地址（与 app.js 同一口径，2026-11-28）：
       子应用形态（IIS /report）下 /api/host-info 给的 baseCoreBaseUrl 是空串 —— 主应用就在同源站点根，
       写死 scheme+host 反而会在反向代理/https 下变成混合内容。空串时 `'' + '/admin/login'` 就是正确地址，
       所以判断「能不能回后台」要看「有绝对地址」或「本页挂在子路径下」，不能只看 state.baseCore 是否为空。 */
    var MOUNT_PATH = (function () {
        try { return new URL(APP_ROOT).pathname.replace(/\/+$/, ''); } catch (error) { return ''; }
    })();

    function hasAdminBase() {
        return !!state.baseCore || !!MOUNT_PATH;
    }

    function adminLoginUrl() {
        return hasAdminBase() ? state.baseCore + '/admin/login?app=reporthost' : '';
    }

    var state = {
        baseCore: '',
        token: '',
        // 分享模式：/s/{token} 转过来时带的令牌（匿名可看），有它就不走 JWT、也不认 code
        share: '',
        code: '',
        report: null,
        result: null,
        itemResults: {},
        chart: null,
        canvas: null,
        error: '',
        running: false,
        lastRefresh: '',
        timer: 0,
        clock: 0
    };

    /* ------------------------------------------------------------------ 小工具 */

    function byId(id) {
        return document.getElementById(id);
    }

    function escapeHtml(value) {
        return String(value === null || value === undefined ? '' : value)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function el(tag, className, text) {
        var node = document.createElement(tag);
        if (className) {
            node.className = className;
        }

        if (text !== undefined && text !== null) {
            node.textContent = String(text);
        }

        return node;
    }

    /** 数字统一按「整数去掉小数位、其余最多两位」显示（和后台 FormatNumber 的口径一致） */
    function formatNumber(value) {
        var number = toNumber(value);
        if (number === null) {
            return value === null || value === undefined ? '' : String(value);
        }

        if (Math.abs(number % 1) < 0.0001) {
            return String(Math.round(number));
        }

        return String(Math.round(number * 100) / 100);
    }

    function toNumber(value) {
        if (value === null || value === undefined || value === '') {
            return null;
        }

        if (typeof value === 'boolean') {
            return value ? 1 : 0;
        }

        var number = typeof value === 'number' ? value : Number(String(value).trim());
        return isFinite(number) ? number : null;
    }

    function isIsoDate(text) {
        return typeof text === 'string' && text.length > 10 && text.charAt(4) === '-' && !isNaN(Date.parse(text));
    }

    /** 单元格文本：和 View.razor 的 CellText 一致（日期只留 yyyy-MM-dd，布尔给「是/否」） */
    function cellText(value, column) {
        if (value === null || value === undefined) {
            return '';
        }

        if (typeof value === 'boolean') {
            return value ? '是' : '否';
        }

        if (typeof value === 'object') {
            return JSON.stringify(value);
        }

        var text = String(value);
        var format = column && column.format ? String(column.format) : '';

        if (format && !isNaN(Number(text)) && /[0#.,]/.test(format)) {
            return formatNumber(text);
        }

        if (isIsoDate(text)) {
            return text.slice(0, 10);
        }

        if (typeof value === 'number' || (format === '' && /^-?\d+(\.\d+)?$/.test(text))) {
            return typeof value === 'number' ? formatNumber(value) : text;
        }

        return text;
    }

    function columnIndex(columns, field) {
        if (!columns || !field) {
            return -1;
        }

        var i;
        for (i = 0; i < columns.length; i++) {
            if (String(columns[i].field || '').toLowerCase() === String(field).toLowerCase()) {
                return i;
            }
        }

        for (i = 0; i < columns.length; i++) {
            if (String(columns[i].label || '').toLowerCase() === String(field).toLowerCase()) {
                return i;
            }
        }

        return -1;
    }

    function columnLabel(column) {
        return column && column.label ? column.label : (column && column.field ? column.field : '');
    }

    function parseJson(text) {
        if (!text) {
            return null;
        }

        try {
            return JSON.parse(text);
        } catch (e) {
            return null;
        }
    }

    /* ------------------------------------------------------------------ 令牌 */

    function readToken() {
        var token = '';
        var search = location.search || '';
        var hash = location.hash || '';

        var queryMatch = /(?:^|[?&])token=([^&]+)/i.exec(search);
        if (queryMatch) {
            token = decodeURIComponent(queryMatch[1]);
        }

        var hashMatch = /[#&]Token=([^&]+)/i.exec(hash);
        if (hashMatch) {
            token = decodeURIComponent(hashMatch[1]);
        }

        if (token) {
            try {
                sessionStorage.setItem('rh.token', token);
            } catch (e) {
                /* 隐私模式下写不进去就算了，地址栏里的令牌还在 */
            }
        } else {
            try {
                token = sessionStorage.getItem('rh.token') || '';
            } catch (e) {
                token = '';
            }
        }

        // 令牌不留在地址栏（截图/转发时不会带出去），也避免刷新后 #Token 粘在地址上
        if (queryMatch || hashMatch) {
            var clean = search;
            if (queryMatch) {
                clean = search.replace(/([?&])token=[^&]*/i, '$1').replace(/[?&]$/, '').replace(/\?&/, '?');
                if (clean === '?') {
                    clean = '';
                }
            }

            try {
                history.replaceState(null, '', location.pathname + clean + (hashMatch ? '' : hash));
            } catch (e) {
                /* 无痕模式等场景忽略 */
            }
        }

        return token;
    }

    /* ------------------------------------------------------------------ 接口 */

    /* 会话还活着吗？（与 app.js 的 sessionAlive 同一口径）
       后台「没令牌」回 401、「令牌过期/伪造」回 403，而「有令牌但没权限」也是 403；
       拿令牌问一次自己的资料，取不到才判定会话失效。网络错按"还活着"处理，别把人踢去登录页。 */
    var sessionAlivePromise = null;
    function sessionAlive() {
        if (!state.token) { return Promise.resolve(false); }
        if (sessionAlivePromise) { return sessionAlivePromise; }

        sessionAlivePromise = fetch('/api/UiProfile/Load', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', 'Authorization': 'Bearer ' + state.token },
            body: '{}'
        }).then(function (response) {
            return response.ok;
        }).catch(function () {
            return true;
        });

        return sessionAlivePromise;
    }

    // 会话失效：清掉本地令牌，能算出后台登录地址就整页送过去（子应用形态是相对地址），返回给调用方抛的文案
    function toLoginOrThrow(message) {
        state.token = '';
        try { sessionStorage.removeItem('rh.token'); } catch (error) { /* 隐私模式 */ }

        var login = adminLoginUrl();
        if (!login) {
            return message;
        }

        location.replace(login);
        return '登录状态已失效，正在跳转到后台登录页…';
    }

    function api(path, body) {
        var headers = { 'Content-Type': 'application/json' };
        // 分享链接走匿名接口（/api/ReportShare/*）：不带 Authorization，令牌在请求体里
        if (state.token && !state.share) {
            headers['Authorization'] = 'Bearer ' + state.token;
        }

        return fetch(path, {
            method: 'POST',
            headers: headers,
            body: JSON.stringify(body || {})
        }).then(function (response) {
            if (response.status === 401 || response.status === 403) {
                /* 401 = 没带令牌；403 = 令牌过期/伪造（Furion 走 Forbid）或权限不足。
                   两者不能只看状态码：拿令牌问一次自己的资料，取不到才算会话失效，回后台登录页；
                   取得到说明是权限不够，照原样报"没有权限"。 */
                if (state.share) {
                    throw new Error('分享链接不可用：可能已停用或被重置，请联系报表作者重新获取链接。');
                }

                return sessionAlive().then(function (alive) {
                    if (alive) {
                        throw new Error('没有权限：当前账号没有这项报表权限，请联系管理员授权。');
                    }

                    throw new Error(toLoginOrThrow('登录状态已失效：请从后台报表列表重新打开大屏。'));
                });
            }

            if (!response.ok) {
                throw new Error('接口返回 ' + response.status);
            }

            return response.json();
        }).then(function (json) {
            if (json && json.succeeded === false) {
                throw new Error(json.message || '接口调用失败');
            }

            return json ? json.data : null;
        });
    }

    /** 分享令牌：/s/{token} 转到 /screen/index.html?share={token} */
    function readShare() {
        return new URLSearchParams(location.search).get('share') || '';
    }

    /* ------------------------------------------------------------------ 样式注入 */

    function injectStyles(baseCore) {
        var sheets = [
            baseCore + '/_content/BootstrapBlazor/css/bootstrap.blazor.bundle.min.css',
            baseCore + '/_content/BaseCore.Admin/app.css'
        ];

        sheets.forEach(function (href) {
            var link = document.createElement('link');
            link.rel = 'stylesheet';
            link.href = href;
            document.head.appendChild(link);
        });
    }

    /* ------------------------------------------------------------------ 取数 */

    function loadHostInfo() {
        return fetch(APP_ROOT + 'api/host-info').then(function (response) {
            return response.ok ? response.json() : null;
        }).then(function (info) {
            state.baseCore = info && info.baseCoreBaseUrl ? String(info.baseCoreBaseUrl).replace(/\/+$/, '') : '';
        }).catch(function () {
            state.baseCore = '';
        });
    }

    function loadReport() {
        return api('/api/SysReport/GetByCode', { code: state.code }).then(function (report) {
            state.report = report;
        });
    }

    function loadItemResults() {
        state.itemResults = {};
        var canvas = state.canvas;
        var components = canvas && canvas.components ? canvas.components : [];
        var codes = [];
        components.forEach(function (item) {
            var code = item && item.props ? item.props.datasetCode : null;
            if (code && String(code).trim() && codes.indexOf(String(code).trim()) < 0) {
                codes.push(String(code).trim());
            }
        });

        if (!codes.length) {
            return Promise.resolve();
        }

        return api('/api/SysReportDataset/List', { pageIndex: 1, pageSize: 200, all: false }).then(function (page) {
            var datasets = page && page.datas ? page.datas : [];
            return codes.reduce(function (chain, code) {
                return chain.then(function () {
                    var dataset = null;
                    for (var i = 0; i < datasets.length; i++) {
                        if (String(datasets[i].code || '').toLowerCase() === code.toLowerCase()) {
                            dataset = datasets[i];
                            break;
                        }
                    }

                    if (!dataset || !dataset.id) {
                        return null;
                    }

                    return api('/api/SysReportDataset/Test', {
                        datasetId: dataset.id,
                        all: false,
                        pageIndex: 1,
                        pageSize: 200
                    }).then(function (result) {
                        state.itemResults[code] = result;
                    });
                });
            }, Promise.resolve());
        });
    }

    function runReport() {
        if (!state.token || !state.code) {
            return Promise.resolve();
        }

        if (state.running) {
            return Promise.resolve();
        }

        state.running = true;
        setStatus('');
        refreshToolbar();

        return api('/api/SysReport/RunByCode', {
            code: state.code,
            all: true,
            pageIndex: 1,
            pageSize: 0
        }).then(function (result) {
            state.result = result;
            state.error = '';
            state.lastRefresh = new Date().toLocaleTimeString('zh-CN', { hour12: false });
        }).catch(function (error) {
            state.error = error && error.message ? error.message : String(error);
        }).then(function () {
            state.running = false;
            refreshToolbar();
            render();
        });
    }

    /* ------------------------------------------------------------------ 分享模式取数 */

    /** 报表定义到位后按 layoutMode 解析出画布 / 图表模型（分享与登录两种模式共用） */
    function applyReportLayout() {
        state.canvas = null;
        state.chart = null;
        var report = state.report;
        if (!report) {
            return;
        }

        var layout = Number(report.layoutMode);
        if (layout === 1) {
            state.canvas = parseJson(report.canvasDef);
        } else {
            state.chart = parseJson(report.chartDef);
        }
    }

    /**
     * 分享模式下画布组件的取数：按组件绑定的是「数据集编码」，逐个换成 /api/ReportShare/RunDataset。
     * 匿名没有数据集列表接口（它要权限码），所以不能像登录模式那样先 List 再按编码找 Id。
     */
    function loadItemResultsShared() {
        state.itemResults = {};
        var canvas = state.canvas;
        var components = canvas && canvas.components ? canvas.components : [];
        var codes = [];
        components.forEach(function (item) {
            var code = item && item.props ? item.props.datasetCode : null;
            if (code && String(code).trim() && codes.indexOf(String(code).trim()) < 0) {
                codes.push(String(code).trim());
            }
        });

        if (!codes.length) {
            return Promise.resolve();
        }

        return codes.reduce(function (chain, code) {
            return chain.then(function () {
                return api('/api/ReportShare/RunDataset', { token: state.share, code: code }).then(function (payload) {
                    var data = payload || {};
                    if (data.result) {
                        state.itemResults[code] = data.result;
                    }
                });
            });
        }, Promise.resolve());
    }

    /** 分享模式的一次完整刷新：一个匿名接口同时换回报表定义与主数据集结果 */
    function refreshShared() {
        if (state.running || !state.share) {
            return Promise.resolve();
        }

        state.running = true;
        setStatus('');
        refreshToolbar();

        return api('/api/ReportShare/Run', {
            token: state.share,
            all: true,
            pageIndex: 1,
            pageSize: 0
        }).then(function (payload) {
            var data = payload || {};
            state.report = data.report || state.report;
            applyReportLayout();
            if (data.ok === false) {
                state.error = data.message || '分享链接不可用。';
                state.result = null;
                return;
            }

            state.result = data.result || null;
            state.error = '';
            state.lastRefresh = new Date().toLocaleTimeString('zh-CN', { hour12: false });
            return loadItemResultsShared();
        }).catch(function (error) {
            state.error = error && error.message ? error.message : String(error);
        }).then(function () {
            state.running = false;
            refreshToolbar();
            render();
        });
    }

    /* ------------------------------------------------------------------ 渲染入口 */

    function render() {
        var body = byId('screenBody');
        var report = state.report;
        var result = state.result;

        byId('screenTitle').textContent = report && report.name ? report.name : '报表大屏';
        byId('screenSub').textContent = report
            ? (report.code || '') + ' · ' + (report.category || '默认')
            : '';

        body.innerHTML = '';

        if (state.error) {
            body.appendChild(el('div', 'bc-screen-error', state.error));
            renderFoot();
            return;
        }

        if (!report) {
            body.appendChild(el('div', 'bc-screen-loading', '正在加载报表…'));
            return;
        }

        if (!result) {
            body.appendChild(el('div', 'bc-screen-loading', '正在刷新数据…'));
            renderFoot();
            return;
        }

        // 看板的每个组件各自绑数据集取数，itemResults 在 runReport 之前就取完了；
        // 主数据集查询失败时不该把整块画布换成错误页——画布照常渲染（取不到数的组件显示「暂无数据」），
        // 失败原因压成顶部一条横幅。普通表格报表没有这层兜底，仍然整页报错。
        var layout = Number(report.layoutMode);
        var hasLayout = layout === 1 && state.canvas && state.canvas.components;
        if (!result.ok && !hasLayout) {
            body.appendChild(el('div', 'bc-screen-error', result.message || '查询没有返回结果。'));
            renderFoot();
            return;
        }

        if (!result.ok) {
            body.appendChild(el('div', 'bc-screen-error bc-screen-warn', result.message || '主数据集没有返回结果。'));
        }

        var card = el('div', 'bc-screen-card');
        if (layout === 1 && state.canvas) {
            card.appendChild(buildCanvas(state.canvas, result, state.itemResults));
        } else if (state.chart && state.chart.type && String(state.chart.type).toLowerCase() !== 'none') {
            card.appendChild(buildChart(result, state.chart.type, state.chart.title, state.chart.labelField, state.chart.valueField));
        } else {
            card.appendChild(buildTable(result));
        }

        body.appendChild(card);
        renderFoot();
        // 分享模式：布局尺寸要等 card 落到 DOM 里才量得到，重新算一次 contain 缩放
        scheduleShareFit();
    }

    function renderFoot() {
        var left = '每 ' + REFRESH_SECONDS + ' 秒自动刷新';
        if (state.lastRefresh) {
            left += ' · 最近刷新 ' + state.lastRefresh;
        }

        byId('screenFootLeft').textContent = left;

        var right = '';
        if (state.result) {
            right = '共 ' + (state.result.total || 0) + ' 行 · 耗时 ' + (state.result.elapsedMs || 0) + ' ms';
            if (state.result.truncated) {
                right += ' · 结果已截断';
            }
        }

        byId('screenFootRight').textContent = right;
    }

    function setStatus(text) {
        byId('screenStatus').textContent = text || '';
    }

    function refreshToolbar() {
        byId('btnRefresh').disabled = !!state.running;
    }

    /* ------------------------------------------------------------------ 表格 */

    function buildTable(result) {
        var wrap = document.createDocumentFragment();
        var table = el('table', 'bc-screen-table');
        var thead = document.createElement('thead');
        var headRow = document.createElement('tr');
        var columns = result.columns || [];

        columns.forEach(function (column) {
            headRow.appendChild(el('th', '', columnLabel(column)));
        });

        thead.appendChild(headRow);
        table.appendChild(thead);

        var tbody = document.createElement('tbody');
        var rows = result.rows || [];
        rows.slice(0, MAX_TABLE_ROWS).forEach(function (row) {
            var tr = document.createElement('tr');
            columns.forEach(function (column, index) {
                tr.appendChild(el('td', column.isNumeric ? 'bc-num' : '', cellText(row[index], column)));
            });
            tbody.appendChild(tr);
        });

        table.appendChild(tbody);
        wrap.appendChild(table);

        if (rows.length > MAX_TABLE_ROWS) {
            wrap.appendChild(el('div', 'bc-screen-more', '仅显示前 ' + MAX_TABLE_ROWS + ' 行（共 ' + (result.total || rows.length) + ' 行）'));
        }

        return wrap;
    }

    /* ------------------------------------------------------------------ 图表 */

    function buildPoints(result, labelField, valueField) {
        var columns = result.columns || [];
        var labelIndex = columnIndex(columns, labelField);
        if (labelIndex < 0) {
            labelIndex = 0;
        }

        var valueIndex = columnIndex(columns, valueField);
        if (valueIndex < 0) {
            for (var i = 0; i < columns.length; i++) {
                if (columns[i].isNumeric && i !== labelIndex) {
                    valueIndex = i;
                    break;
                }
            }
        }

        if (valueIndex < 0) {
            return [];
        }

        var points = [];
        (result.rows || []).forEach(function (row) {
            var value = toNumber(row[valueIndex]);
            if (value === null) {
                return;
            }

            var label = cellText(row[labelIndex], columns[labelIndex]);
            points.push({ label: label || '—', value: value });
        });

        return points.slice(0, 40);
    }

    function trimLabel(text) {
        var value = String(text === null || text === undefined ? '' : text);
        return value.length > 8 ? value.slice(0, 8) + '…' : value;
    }

    function buildChart(result, type, title, labelField, valueField) {
        var wrap = document.createDocumentFragment();
        var points = buildPoints(result, labelField, valueField);

        if (!points.length) {
            wrap.appendChild(el('div', 'bc-report-empty', '暂无可用于绘图的数据'));
            return wrap;
        }

        if (title) {
            wrap.appendChild(el('div', 'bc-report-chart-title', title));
        }

        var isPie = String(type || '').toLowerCase() === 'pie';
        var svg = isPie ? pieSvg(points) : axisSvg(points, String(type || '').toLowerCase() === 'line');
        wrap.appendChild(svg);
        return wrap;
    }

    function svgNode(html) {
        var container = document.createElement('div');
        container.innerHTML = html;
        return container.firstChild;
    }

    function axisSvg(points, isLine) {
        var width = 720;
        var height = 300;
        var left = 56;
        var top = 16;
        var bottom = 28;
        var plotWidth = width - left - 24;
        var plotHeight = height - top - bottom;
        var max = 1;
        points.forEach(function (point) {
            max = Math.max(max, Math.abs(point.value));
        });

        var parts = [];
        parts.push('<svg class="bc-report-svg" viewBox="0 0 ' + width + ' ' + height + '" role="img" aria-label="报表图表">');

        for (var g = 0; g <= 4; g++) {
            var y = top + (plotHeight * g) / 4;
            parts.push('<line x1="' + left + '" y1="' + y.toFixed(2) + '" x2="' + (width - 16) + '" y2="' + y.toFixed(2) + '" class="bc-report-grid" />');
            parts.push('<text x="' + (left - 8) + '" y="' + (y + 4).toFixed(2) + '" text-anchor="end" class="bc-report-tick">' + escapeHtml(formatNumber((max * (4 - g)) / 4)) + '</text>');
        }

        var step, barWidth, i, point;
        if (isLine) {
            step = plotWidth / Math.max(points.length - 1, 1);
            var coords = [];
            for (i = 0; i < points.length; i++) {
                point = points[i];
                var height2 = (Math.abs(point.value) / max) * plotHeight;
                var x2 = left + step * i;
                var y2 = top + plotHeight - height2;
                coords.push(x2.toFixed(2) + ',' + y2.toFixed(2));
                parts.push('<circle cx="' + x2.toFixed(2) + '" cy="' + y2.toFixed(2) + '" r="3.5" class="bc-report-dot"><title>' +
                    escapeHtml(point.label) + '：' + escapeHtml(formatNumber(point.value)) + '</title></circle>');
                parts.push('<text x="' + x2.toFixed(2) + '" y="' + (height - bottom + 16) + '" text-anchor="middle" class="bc-report-xlabel">' +
                    escapeHtml(trimLabel(point.label)) + '</text>');
            }

            parts.push('<polyline points="' + coords.join(' ') + '" fill="none" class="bc-report-line" />');
        } else {
            step = plotWidth / points.length;
            barWidth = Math.max(step * 0.62, 2);
            for (i = 0; i < points.length; i++) {
                point = points[i];
                var barHeight = (Math.abs(point.value) / max) * plotHeight;
                var x = left + step * i + (step - barWidth) / 2;
                var y3 = top + plotHeight - barHeight;
                parts.push('<rect x="' + x.toFixed(2) + '" y="' + y3.toFixed(2) + '" width="' + barWidth.toFixed(2) +
                    '" height="' + Math.max(barHeight, 1).toFixed(2) + '" rx="3" class="bc-report-bar"><title>' +
                    escapeHtml(point.label) + '：' + escapeHtml(formatNumber(point.value)) + '</title></rect>');
                parts.push('<text x="' + (x + barWidth / 2).toFixed(2) + '" y="' + (height - bottom + 16) + '" text-anchor="middle" class="bc-report-xlabel">' +
                    escapeHtml(trimLabel(point.label)) + '</text>');
            }
        }

        parts.push('</svg>');
        return svgNode(parts.join(''));
    }

    function pieSvg(points) {
        var size = 300;
        var cx = size / 2;
        var cy = size / 2;
        var radius = size / 2 - 14;
        var total = 0;
        points.forEach(function (point) {
            total += Math.abs(point.value);
        });

        var parts = [];
        parts.push('<svg class="bc-report-svg bc-report-svg-pie" viewBox="0 0 ' + size + ' ' + size + '" role="img" aria-label="报表图表">');

        if (total > 0) {
            var angle = -Math.PI / 2;
            points.forEach(function (point, index) {
                var slice = (Math.abs(point.value) / total) * Math.PI * 2;
                var x1 = cx + radius * Math.cos(angle);
                var y1 = cy + radius * Math.sin(angle);
                var x2 = cx + radius * Math.cos(angle + slice);
                var y2 = cy + radius * Math.sin(angle + slice);
                var large = slice > Math.PI ? 1 : 0;
                parts.push('<path d="M ' + cx + ' ' + cy + ' L ' + x1.toFixed(2) + ' ' + y1.toFixed(2) +
                    ' A ' + radius + ' ' + radius + ' 0 ' + large + ' 1 ' + x2.toFixed(2) + ' ' + y2.toFixed(2) +
                    ' Z" fill="' + CHART_COLORS[index % CHART_COLORS.length] + '" class="bc-report-slice"><title>' +
                    escapeHtml(point.label) + '：' + escapeHtml(formatNumber(point.value)) + '</title></path>');
                angle += slice;
            });
        }

        parts.push('</svg>');
        return svgNode(parts.join(''));
    }

    /* ------------------------------------------------------------------ 画布 */

    function buildCanvas(spec, result, itemResults) {
        var canvasSpec = spec.canvas || {};
        var viewport = el('div', 'bc-canvas-viewport');
        var canvas = el('div', 'bc-canvas');
        var width = canvasSpec.width || 1920;
        var height = canvasSpec.height || 1080;
        canvas.setAttribute('data-bc-canvas', '1');
        // 设计尺寸留着给分享模式等比缩放用（transform 不改变布局尺寸，所以别从 offsetWidth 反推）
        canvas.setAttribute('data-bc-width', String(width));
        canvas.setAttribute('data-bc-height', String(height));
        canvas.style.width = width + 'px';
        canvas.style.height = height + 'px';
        canvas.style.setProperty('--bc-canvas-grid', (canvasSpec.grid || 8) + 'px');
        applyCanvasBackground(canvas);

        var items = (spec.components || []).slice().sort(function (a, b) {
            var za = Number(a.z) || 0;
            var zb = Number(b.z) || 0;
            if (za !== zb) {
                return za - zb;
            }

            return String(a.id || '').localeCompare(String(b.id || ''));
        });

        items.forEach(function (item) {
            var node = el('div', 'bc-canvas-item');
            node.style.left = (Number(item.x) || 0) + 'px';
            node.style.top = (Number(item.y) || 0) + 'px';
            node.style.width = (Number(item.w) || 0) + 'px';
            node.style.height = (Number(item.h) || 0) + 'px';
            node.style.zIndex = String(Number(item.z) || 0);
            node.appendChild(buildCanvasItem(item, result, itemResults));
            canvas.appendChild(node);
        });

        viewport.appendChild(canvas);
        return viewport;
    }

    /* 报表整页背景：与后台运行页/画布设计器同一份 backgroundDef
       （{mode:'default'|'image'|'none', url, fileId, fit:'cover'|'contain'|'repeat'}）。
       default = 后台那张默认浅色渐变 + 细网格（app.css 的 .bc-canvas.is-default-bg），
       image / none 才在这里覆盖。 */
    function applyCanvasBackground(canvas) {
        var bg = { mode: 'default', url: '', fit: 'cover' };
        var raw = state.report && state.report.backgroundDef;
        if (raw) {
            try {
                var data = typeof raw === 'string' ? JSON.parse(raw) : raw;
                if (data) {
                    var mode = String(data.mode || 'default').toLowerCase();
                    bg.mode = (mode === 'image' || mode === 'none') ? mode : 'default';
                    bg.url = typeof data.url === 'string' ? data.url : '';
                    bg.fit = String(data.fit || 'cover').toLowerCase();
                }
            } catch (error) { /* 脏数据按默认背景 */ }
        }

        if (bg.mode === 'none') {
            canvas.classList.remove('is-default-bg');
            canvas.classList.add('is-none-bg');
            canvas.style.backgroundImage = 'none';
            canvas.style.backgroundColor = 'transparent';
            return;
        }

        if (bg.mode !== 'image' || !bg.url) {
            /* 默认背景 = 后台那张「浅色渐变 + 细网格」，样式在 app.css 的 .bc-canvas.is-default-bg */
            canvas.classList.remove('is-none-bg');
            canvas.classList.add('is-default-bg');
            return;
        }

        canvas.classList.remove('is-default-bg', 'is-none-bg');
        var repeat = bg.fit === 'repeat';
        canvas.style.backgroundColor = '#0f172a';
        canvas.style.backgroundImage = "url('" + String(bg.url).replace(/["'()\\\s]/g, '\\$&') + "')";
        canvas.style.backgroundRepeat = repeat ? 'repeat' : 'no-repeat';
        canvas.style.backgroundPosition = 'center center';
        canvas.style.backgroundSize = repeat ? 'auto' : (bg.fit === 'contain' ? 'contain' : 'cover');
    }

    function buildCanvasItem(item, result, itemResults) {
        var props = item.props || {};
        var type = String(item.type || 'text').toLowerCase();
        var box;

        if (type === 'table') {
            box = el('div', 'bc-canvas-table-wrap');
            var tableResult = resultOf(item, result, itemResults);
            if (!tableResult || !tableResult.ok || !tableResult.columns || !tableResult.columns.length) {
                box.appendChild(el('div', 'bc-report-empty', '暂无数据，先运行一次报表'));
            } else {
                box.appendChild(buildCanvasTable(tableResult));
            }

            return box;
        }

        if (type === 'chart') {
            box = el('div', 'bc-canvas-chart');
            var chartResult = resultOf(item, result, itemResults);
            if (!chartResult || !chartResult.ok) {
                box.appendChild(el('div', 'bc-report-empty', '暂无数据，先运行一次报表'));
            } else {
                box.appendChild(buildChart(chartResult, props.chartType || 'bar', props.title, props.labelField, props.valueField));
            }

            return box;
        }

        if (type === 'param') {
            box = el('div', 'bc-canvas-param');
            box.appendChild(el('span', 'bc-canvas-param-label', props.text || '参数'));
            box.appendChild(el('span', 'bc-canvas-param-value', paramValue(props.text)));
            return box;
        }

        if (type === 'image') {
            box = el('div', 'bc-canvas-image');
            if (!props.url) {
                box.appendChild(el('span', 'bc-canvas-image-empty', '图片'));
            } else {
                var img = document.createElement('img');
                img.src = props.url;
                img.alt = props.title || '报表图片';
                box.appendChild(img);
            }

            return box;
        }

        if (type === 'line') {
            return el('div', 'bc-canvas-line');
        }

        if (type === 'pagebreak') {
            return el('div', 'bc-canvas-pagebreak', '分页');
        }

        box = el('div', 'bc-canvas-text', props.text || '文本');
        box.style.fontSize = Math.max(8, Math.min(Number(props.fontSize) || 14, 72)) + 'px';
        box.style.textAlign = props.align === 'center' || props.align === 'right' ? props.align : 'left';
        box.style.fontWeight = props.bold ? '600' : '400';
        box.style.color = props.color || '#1f2937';
        return box;
    }

    function paramValue(name) {
        // 大屏不带参数运行（和后台大屏一致：Params 为空），这里只显示「—」占位
        return name ? '—' : '—';
    }

    function resultOf(item, result, itemResults) {
        var code = item && item.props ? item.props.datasetCode : null;
        if (code && String(code).trim()) {
            var bound = itemResults[String(code).trim()];
            if (bound) {
                return bound;
            }
        }

        return result;
    }

    function buildCanvasTable(result) {
        var wrap = el('div', 'bc-canvas-table-wrap');
        var table = el('table', 'bc-canvas-table');
        var thead = document.createElement('thead');
        var headRow = document.createElement('tr');
        var columns = result.columns || [];

        columns.forEach(function (column) {
            headRow.appendChild(el('th', '', columnLabel(column)));
        });

        thead.appendChild(headRow);
        table.appendChild(thead);

        var tbody = document.createElement('tbody');
        (result.rows || []).slice(0, MAX_TABLE_ROWS).forEach(function (row) {
            var tr = document.createElement('tr');
            columns.forEach(function (column, index) {
                tr.appendChild(el('td', column.isNumeric ? 'bc-num' : '', cellText(row[index], column)));
            });
            tbody.appendChild(tr);
        });

        table.appendChild(tbody);
        wrap.appendChild(table);
        return wrap;
    }

    /* ------------------------------------------------------------------ 分享模式的满屏 */

    var shareHint = null;
    var shareHintTimer = 0;
    var shareFitTimer = 0;

    /* 分享链接是给外人看的：去掉大屏外壳（标题/时钟/立即刷新/全屏/关闭/页脚），只留报表本身。
       浏览器不允许「无用户手势」自动进全屏，所以打开时先自动试一次；被拒就等第一次点击补上，
       退出全屏用浏览器原生的 Esc（见 watchFullscreen），这里不自己造一套退出逻辑。 */

    function showShareHint(text, seconds) {
        if (!shareHint) {
            shareHint = el('div', 'bc-screen-hint');
            document.body.appendChild(shareHint);
        }

        shareHint.textContent = text;
        shareHint.classList.add('show');

        if (shareHintTimer) {
            clearTimeout(shareHintTimer);
        }

        shareHintTimer = setTimeout(function () {
            shareHintTimer = 0;
            if (shareHint) {
                shareHint.classList.remove('show');
            }
        }, (seconds || 5) * 1000);
    }

    function hideShareHint() {
        if (shareHintTimer) {
            clearTimeout(shareHintTimer);
            shareHintTimer = 0;
        }

        if (shareHint) {
            shareHint.classList.remove('show');
        }
    }

    /* 画布按视口等比缩放（contain）：整张设计都看得到，也不留滚动条。
       缩的是 transform、不是画布尺寸，所以组件里的绝对定位坐标不用改。 */
    function fitShareCanvas() {
        if (!state.share) {
            return;
        }

        var body = byId('screenBody');
        var canvas = body ? body.querySelector('.bc-canvas') : null;
        if (!canvas || !canvas.parentElement) {
            return;
        }

        var width = parseFloat(canvas.getAttribute('data-bc-width')) || canvas.offsetWidth || 0;
        var height = parseFloat(canvas.getAttribute('data-bc-height')) || canvas.offsetHeight || 0;
        var viewport = canvas.parentElement;
        if (!width || !height || !viewport.clientWidth || !viewport.clientHeight) {
            return;
        }

        var scale = Math.min(viewport.clientWidth / width, viewport.clientHeight / height);
        if (!isFinite(scale) || scale <= 0) {
            return;
        }

        canvas.style.transformOrigin = 'center center';
        canvas.style.transform = 'scale(' + scale + ')';
    }

    function scheduleShareFit() {
        if (!state.share || shareFitTimer) {
            return;
        }

        shareFitTimer = setTimeout(function () {
            shareFitTimer = 0;
            fitShareCanvas();
        }, 30);
    }

    function setupShareFullscreen() {
        if (!state.share) {
            return;
        }

        var root = document.documentElement;
        if (!root.requestFullscreen && !root.webkitRequestFullscreen) {
            return;
        }

        // 老 Safari 只有 webkit 前缀的一套（fullscreenElement 也叫 webkitFullscreenElement）
        function currentFullscreenElement() {
            return document.fullscreenElement || document.webkitFullscreenElement || null;
        }

        function requestFullscreen() {
            if (currentFullscreenElement()) {
                return Promise.resolve(true);
            }

            var request = root.requestFullscreen || root.webkitRequestFullscreen;
            if (!request) {
                return Promise.resolve(false);
            }

            try {
                var result = request.call(root, { navigationUI: 'hide' });
                if (result && typeof result.then === 'function') {
                    return result.then(function () { return true; }, function () { return false; });
                }

                return Promise.resolve(true);
            } catch (error) {
                return Promise.resolve(false);
            }
        }

        var armed = false;

        function armGesture() {
            if (armed) {
                return;
            }

            armed = true;
            document.addEventListener('pointerdown', onGesture, true);
        }

        function disarmGesture() {
            if (!armed) {
                return;
            }

            armed = false;
            document.removeEventListener('pointerdown', onGesture, true);
        }

        function onGesture() {
            requestFullscreen().then(function (entered) {
                if (entered) {
                    disarmGesture();
                    hideShareHint();
                }
            });
        }

        function watchFullscreen() {
            scheduleShareFit();

            if (currentFullscreenElement()) {
                disarmGesture();
                hideShareHint();
                return;
            }

            // 用户按 Esc（或浏览器的退出按钮）离开全屏：布局仍是满窗口，点一下页面还能再进去
            armGesture();
            showShareHint('已退出全屏 · 点一下页面重新进入', 4);
        }

        document.addEventListener('fullscreenchange', watchFullscreen);
        document.addEventListener('webkitfullscreenchange', watchFullscreen);

        requestFullscreen().then(function (entered) {
            if (entered) {
                return;
            }

            armGesture();
            showShareHint('点一下页面进入全屏 · Esc 退出', 6);
        });
    }

    function afterPageLoad(callback) {
        if (document.readyState === 'complete') {
            callback();
            return;
        }

        window.addEventListener('load', callback, { once: true });
    }

    /* ------------------------------------------------------------------ 启动 */

    function tickClock() {
        var now = new Date();
        var pad = function (value) {
            return value < 10 ? '0' + value : String(value);
        };

        byId('screenClock').textContent = now.getFullYear() + '-' + pad(now.getMonth() + 1) + '-' + pad(now.getDate()) +
            ' ' + pad(now.getHours()) + ':' + pad(now.getMinutes()) + ':' + pad(now.getSeconds());
    }

    function bindButtons() {
        byId('btnRefresh').addEventListener('click', function () {
            refresh();
        });

        byId('btnFullscreen').addEventListener('click', function () {
            var root = document.documentElement;
            if (document.fullscreenElement) {
                document.exitFullscreen();
                return;
            }

            if (root.requestFullscreen) {
                root.requestFullscreen().catch(function () {
                    setStatus('浏览器拒绝了全屏请求');
                });
            }
        });

        byId('btnClose').addEventListener('click', function () {
            window.close();
            // 分享页是给外人看的：关不掉就什么也不做，别把匿名访客丢到一个要登录的后台地址
            if (state.share) {
                return;
            }

            setTimeout(function () {
                if (!window.closed) {
                    var base = state.baseCore || '';
                    location.href = hasAdminBase() ? base + '/admin/report' : '/';
                }
            }, 150);
        });
    }

    function refresh() {
        // 分享链接：整块数据由一个匿名接口给全（报表定义 + 主数据集），与登录模式分开走
        if (state.share) {
            return refreshShared();
        }

        if (!state.token) {
            return;
        }

        // 画布控件绑定的数据集每次刷新都要重取（数据可能变了）
        return loadItemResults().then(function () {
            return runReport();
        }).catch(function (error) {
            state.error = error && error.message ? error.message : String(error);
            render();
        });
    }

    function showMissingToken() {
        var body = byId('screenBody');
        body.innerHTML = '';
        var login = adminLoginUrl();
        body.appendChild(el('div', 'bc-screen-error', login
            ? '缺少访问令牌：请从后台报表运行页点「大屏」重新打开，或先登录后台。'
            : '缺少访问令牌：请从后台报表运行页点「大屏」重新打开。'));

        if (login) {
            var link = el('a', 'bc-screen-tools-link', '前往后台登录');
            link.href = login;
            link.style.color = '#7dd3fc';
            link.style.marginLeft = '1rem';
            body.firstChild.appendChild(link);
        }
    }

    function boot() {
        state.share = readShare();
        state.token = readToken();
        state.code = new URLSearchParams(location.search).get('code') || '';

        if (state.share) {
            // 分享链接只留报表本体：顶栏/页脚由 app.css 按这个类隐藏（越早加越好，避免外壳闪一下）
            document.body.classList.add('bc-screen-share');
        }

        tickClock();
        state.clock = setInterval(tickClock, 1000);
        bindButtons();

        // 分享链接：没有报表编码、也不需要令牌，标识只有一个不可猜的分享令牌
        if (!state.share && !state.code) {
            byId('screenBody').innerHTML = '';
            byId('screenBody').appendChild(el('div', 'bc-screen-error', '缺少报表编码：请从后台报表运行页点「大屏」重新打开。'));
            return;
        }

        loadHostInfo().then(function () {
            if (hasAdminBase()) {
                // 子应用形态下 state.baseCore 是空串，'' + '/_content/...' 正好是主应用站点根，样式照样取得到
                injectStyles(state.baseCore);
            }

            if (state.share) {
                // 分享页是给外人看的：没有「返回后台」，关闭按钮也只做「关标签页」
                var closeBtn = byId('btnClose');
                if (closeBtn) {
                    closeBtn.title = '关闭标签页';
                }

                window.addEventListener('resize', scheduleShareFit);
                afterPageLoad(setupShareFullscreen);

                return refresh();
            }

            if (!state.token) {
                showMissingToken();
                return;
            }

            return loadReport().then(function () {
                applyReportLayout();
                return refresh();
            });
        }).catch(function (error) {
            state.error = error && error.message ? error.message : String(error);
            render();
        });

        state.timer = setInterval(function () {
            refresh();
        }, REFRESH_SECONDS * 1000);
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', boot);
    } else {
        boot();
    }
})();
