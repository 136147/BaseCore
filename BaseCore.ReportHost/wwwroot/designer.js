/* 报表画布设计器 v2
 * 观感与交互对齐打印模板设计器（BaseCore.PrintHost/wwwroot/designer.js）：
 *   深色机架 + 双标尺（canvas 绘制）+ 指针坐标读数 + 底部快捷条 + 画布右键菜单 +
 *   多选（Ctrl 点选 / 空白框选）+ 八手柄缩放 + 网格与同级边线吸附（粉色参考线）+ 网格开关。
 * 组件库语义按“单个控件模板”实现：柱状图/折线图/饼图/表格/文本…都能单独存成组件，
 * 组件库里拖（或点）到任意看板即可组装。保存入口在工具条、快捷条、右键菜单、属性面板四处都有。
 *
 * 对外契约不变：window.ReportDesigner.mount(root, options) / window.ReportDesigner.destroy()
 */
window.ReportDesigner = (function () {
    'use strict';

    var TYPE_LABELS = { text: '文本', table: '表格', chart: '图表', param: '参数', image: '图片', line: '分隔线' };
    var LAYOUT_NAMES = { 0: '表格', 1: '画布' };
    var CHART_LABELS = { bar: '柱状图', line: '折线图', pie: '饼图' };

    var TYPE_SIZES = {
        text: [320, 48],
        table: [520, 260],
        chart: [440, 280],
        param: [260, 40],
        image: [240, 160],
        line: [360, 3]
    };

    var DEFAULT_PROPS = {
        text: { text: '双击右侧「内容」改文字', fontSize: 16, align: 'left', bold: false, color: '#111827' },
        table: { title: '', datasetCode: '' },
        chart: { chartType: 'bar', title: '', labelField: '', valueField: '', datasetCode: '' },
        param: { label: '参数', paramName: '' },
        image: { src: '', fit: 'contain', alt: '' },
        line: { color: '#d0d7e2', thickness: 1 }
    };

    var MIN_W = 24;
    var MIN_H = 12;
    var COMBO_TYPE = 6;             // 组件库里的「组合」类型：props.items 存多个子控件的相对布局
    var HISTORY_LIMIT = 60;
    var SNAP_GAP = 6;               // 吸附判定阈值（画布坐标 px，鼠标手感约 6px/缩放）
    var DEFAULT_CANVAS = { width: 1920, height: 1080, unit: 'px', grid: 8 };

    /* 背景定义（对应 SysReport.BackgroundDef 那一列，表格报表也存同一个形状）：
       { mode: 'default' | 'image' | 'none', url, fileId, fit: 'cover' | 'contain' | 'repeat' }
       default = 内置「浅色渐变 + 细网格」；image = 上传的图（fileId 用于换图时让服务端删旧文件）；
       none = 不要背景（透明底，贴深色大屏的时候用）。 */
    var DEFAULT_BG = { mode: 'default', url: '', fileId: 0, fit: 'cover' };
    var BG_FITS = { cover: '铺满（裁切）', contain: '完整显示', repeat: '平铺' };
    // 全屏预览层（挂 body，不参与设计器缩放/选中）；同时只允许存在一个
    var previewOverlay = null;
    // 画布预设尺寸：照着主流大屏产品（如可视化大屏编辑器的「常见分辨率预设」）列一份常用清单，
    // 室内大屏多用 1920×1080，超大 LED 用 3840×2160，超宽拼接用 21:9 那两档。
    var CANVAS_PRESETS = [
        { width: 1920, height: 1080, label: '1920 × 1080 · 全高清（默认）' },
        { width: 2560, height: 1440, label: '2560 × 1440 · 2K' },
        { width: 3840, height: 2160, label: '3840 × 2160 · 4K / 超大屏' },
        { width: 1600, height: 900, label: '1600 × 900 · 16:9' },
        { width: 1366, height: 768, label: '1366 × 768 · 笔记本' },
        { width: 1280, height: 720, label: '1280 × 720 · 720P' },
        { width: 1920, height: 1200, label: '1920 × 1200 · 16:10' },
        { width: 2560, height: 1080, label: '2560 × 1080 · 21:9 超宽拼接' },
        { width: 3440, height: 1440, label: '3440 × 1440 · 21:9 带鱼屏' },
        { width: 1024, height: 768, label: '1024 × 768 · 4:3 投影' }
    ];
    var GRID_FLAG = 'rh.canvas.grid';
    var SNAP_FLAG = 'rh.canvas.snap';

    var PALETTE_GROUPS = [
        {
            title: '图表', tone: 'chart', items: [
                { kind: 'chart', chartType: 'bar', label: '柱状图', glyph: '▥' },
                { kind: 'chart', chartType: 'line', label: '折线图', glyph: '⌇' },
                { kind: 'chart', chartType: 'pie', label: '饼图', glyph: '◕' }
            ]
        },
        {
            title: '数据', tone: 'data', items: [
                { kind: 'table', label: '表格', glyph: '▦' },
                { kind: 'param', label: '参数', glyph: '⌗' }
            ]
        },
        {
            title: '文本', tone: 'text', items: [
                { kind: 'text', label: '文本', glyph: 'T' },
                { kind: 'image', label: '图片', glyph: '▣' }
            ]
        },
        { title: '布局', tone: 'layout', items: [{ kind: 'line', label: '分隔线', glyph: '—' }] }
    ];

    var els = null;
    var state = null;
    var cleanups = [];
    var snapshotTimer = 0;

    /* ───────── 小工具 ───────── */

    function defaultEsc(value) {
        return String(value == null ? '' : value).replace(/[&<>"']/g, function (ch) {
            return ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[ch];
        });
    }

    function num(value, fallback) {
        var parsed = Number(value);
        return isFinite(parsed) ? parsed : (fallback || 0);
    }

    function clamp(value, min, max) {
        if (max < min) { return min; }
        return Math.min(max, Math.max(min, value));
    }

    function round(value) {
        return Math.round(value * 100) / 100;
    }

    // 组件的 props 是 JSON 字符串，坏数据当空对象（组件库条目可能来自旧版本）
    function parseJsonObject(text) {
        if (!text) { return {}; }
        try {
            var parsed = JSON.parse(text);
            return parsed && typeof parsed === 'object' && !Array.isArray(parsed) ? parsed : {};
        } catch (error) {
            return {};
        }
    }

    function readFlag(key, fallback) {
        try {
            var raw = window.localStorage.getItem(key);
            if (raw === null || raw === undefined || raw === '') { return fallback; }
            return raw === '1';
        } catch (error) {
            return fallback;
        }
    }

    function writeFlag(key, value) {
        try { window.localStorage.setItem(key, value ? '1' : '0'); } catch (error) { /* 忽略隐私模式 */ }
    }

    function blank(value) {
        return value === null || value === undefined || String(value).trim() === '';
    }

    function canvasOf() {
        return (state.spec && state.spec.canvas) || DEFAULT_CANVAS;
    }

    function gridStep() {
        var canvas = canvasOf();
        return clamp(num(canvas.grid, 8) || 8, 2, 40);
    }

    // 视觉网格（背景线）用 4 格一跳，太密看不清
    function gridVisualStep() {
        return Math.max(8, gridStep() * 4);
    }

    function findItem(id) {
        if (!state.spec || !id) { return null; }
        for (var i = 0; i < state.spec.components.length; i += 1) {
            if (String(state.spec.components[i].id) === String(id)) { return state.spec.components[i]; }
        }
        return null;
    }

    function selectedItems() {
        if (!state.spec) { return []; }
        return state.selectedIds.map(findItem).filter(Boolean);
    }

    function primaryItem() {
        var items = selectedItems();
        return items.length ? items[items.length - 1] : null;
    }

    function nextId() {
        return 'it' + Date.now().toString(36) + Math.floor(Math.random() * 1e4).toString(36);
    }

    function markDirty() {
        state.dirty = true;
        syncHead();
    }

    function setStatusSafe(text) {
        if (typeof state.setStatus === 'function') { state.setStatus(text); }
    }

    function toastSafe(text, isError) {
        if (typeof state.toast === 'function') { state.toast(text, !!isError); }
    }

    function escSafe(value) {
        return typeof state.esc === 'function' ? state.esc(value) : defaultEsc(value);
    }

    function compareZ(a, b) {
        return (num(a.z, 1) - num(b.z, 1)) || String(a.id).localeCompare(String(b.id));
    }

    function shellHtml() {
        return ''
            + '<div class="rh-design-shell">'
            + '  <div class="rh-ds-head">'
            + '    <div class="rh-ds-meta">'
            + '      <div class="rh-card-title" data-rh-title>正在加载报表…</div>'
            + '      <p class="rh-card-desc" data-rh-sub>拖左侧组件进画布；选中后可用快捷条对齐、分布、保存为组件。</p>'
            + '    </div>'
            + '    <div class="rh-ds-tools">'
            + '      <span class="rh-ds-state" data-rh-state></span>'
            + '      <button type="button" class="rh-btn rh-btn-sm" data-rh-undo title="撤销（Ctrl+Z）">撤销</button>'
            + '      <button type="button" class="rh-btn rh-btn-sm" data-rh-redo title="重做（Ctrl+Y）">重做</button>'
            + '      <span class="rh-ds-sep"></span>'
            + '      <button type="button" class="rh-btn rh-btn-sm rh-ds-toggle" data-rh-grid title="显示/隐藏网格（G）">网格</button>'
            + '      <button type="button" class="rh-btn rh-btn-sm rh-ds-toggle" data-rh-snap title="拖动时吸附到网格与其它组件（S）">吸附</button>'
            + '      <span class="rh-ds-sep"></span>'
            + '      <span class="rh-ds-zoom">'
            + '        <button type="button" class="rh-btn rh-btn-sm" data-rh-zoom="out" title="缩小（Ctrl+-）">−</button>'
            + '        <span class="rh-ds-zoom-label" data-rh-zoom-label>100%</span>'
            + '        <button type="button" class="rh-btn rh-btn-sm" data-rh-zoom="in" title="放大（Ctrl+=）">＋</button>'
            + '      </span>'
            + '      <button type="button" class="rh-btn rh-btn-sm" data-rh-zoom="fit" title="按画布宽度缩放">适应宽度</button>'
            + '      <button type="button" class="rh-btn rh-btn-sm" data-rh-zoom="page" title="整页缩放到可视区">适应整页</button>'
            + '      <span class="rh-ds-sep"></span>'
            + '      <button type="button" class="rh-btn rh-btn-sm" data-rh-canvas>画布设置</button>'
            + '      <button type="button" class="rh-btn rh-btn-sm" data-rh-savecomp title="选中一个控件存成组件；选中多个则把它们按相对位置存成一套组合，别的看板里可以直接放回来">保存为组件</button>'
            + '      <button type="button" class="rh-btn rh-btn-sm" data-rh-export title="把画布 JSON 存到本地">导出</button>'
            + '      <button type="button" class="rh-btn rh-btn-sm" data-rh-import title="导入画布 JSON">导入</button>'
            + '      <button type="button" class="rh-btn rh-btn-sm" data-rh-preview title="按真实数据 100% 全屏预览（Esc 退出）">预览</button>'
            + '      <button type="button" class="rh-btn rh-btn-primary" data-rh-save>保存画布</button>'
            + '      <button type="button" class="rh-btn rh-btn-ghost" data-rh-back>返回列表</button>'
            + '    </div>'
            + '  </div>'
            + '  <div class="rh-error" data-rh-error hidden></div>'
            + '  <div class="rh-ds-body">'
            + '    <aside class="rh-ds-side">'
            + '      <h4>组件</h4>'
            + '      <div data-rh-palette></div>'
            + '      <h5>图层 <span class="rh-count" data-rh-count>0</span></h5>'
            + '      <div class="rh-layer" data-rh-layers></div>'
            + '    </aside>'
            + '    <section class="rh-ds-stage-wrap" data-rh-stage-wrap>'
            + '      <div class="rh-ds-corner">px</div>'
            + '      <div class="rh-ds-ruler rh-ds-ruler-h" data-rh-ruler-h>'
            + '        <canvas data-rh-canvas-h></canvas>'
            + '        <i class="rh-ds-cursor" data-rh-cursor-h></i>'
            + '      </div>'
            + '      <div class="rh-ds-ruler rh-ds-ruler-v" data-rh-ruler-v>'
            + '        <canvas data-rh-canvas-v></canvas>'
            + '        <i class="rh-ds-cursor" data-rh-cursor-v></i>'
            + '      </div>'
            + '      <div class="rh-ds-stage" data-rh-stage>'
            + '        <div class="rh-ds-holder" data-rh-holder>'
            + '          <div class="rh-ds-page" data-rh-page>'
            + '            <div class="rh-ds-bg is-default" data-rh-bg></div>'
            + '            <div class="rh-ds-gridbg" data-rh-gridbg></div>'
            + '            <div class="rh-ds-guide is-v" data-rh-guide-v></div>'
            + '            <div class="rh-ds-guide is-h" data-rh-guide-h></div>'
            + '            <div class="rh-ds-marquee" data-rh-marquee></div>'
            + '            <div data-rh-items></div>'
            + '          </div>'
            + '        </div>'
            + '      </div>'
            + '      <div class="rh-ds-coords">'
            + '        <em>X</em><b data-rh-cx>—</b><em>Y</em><b data-rh-cy>—</b><em>px</em>'
            + '      </div>'
            + '      <div class="rh-ds-quickbar" data-rh-quickbar></div>'
            + '      <div class="rh-ds-minimap" data-rh-minimap title="缩略预览：按住拖动可以平移画布">'
            + '        <div class="rh-ds-minimap-sheet" data-rh-minimap-sheet></div>'
            + '      </div>'
            + '    </section>'
            + '    <aside class="rh-ds-side">'
            + '      <h4>属性</h4>'
            + '      <div class="rh-props" data-rh-props></div>'
            + '    </aside>'
            + '  </div>'
            + '  <div class="rh-ds-menu" data-rh-menu></div>'
            + '</div>';
    }

    function cacheEls(root) {
        els = {
            root: root,
            title: root.querySelector('[data-rh-title]'),
            sub: root.querySelector('[data-rh-sub]'),
            stateLabel: root.querySelector('[data-rh-state]'),
            error: root.querySelector('[data-rh-error]'),
            palette: root.querySelector('[data-rh-palette]'),
            layers: root.querySelector('[data-rh-layers]'),
            count: root.querySelector('[data-rh-count]'),
            props: root.querySelector('[data-rh-props]'),
            stageWrap: root.querySelector('[data-rh-stage-wrap]'),
            stage: root.querySelector('[data-rh-stage]'),
            holder: root.querySelector('[data-rh-holder]'),
            page: root.querySelector('[data-rh-page]'),
            bg: root.querySelector('[data-rh-bg]'),
            gridbg: root.querySelector('[data-rh-gridbg]'),
            guideV: root.querySelector('[data-rh-guide-v]'),
            guideH: root.querySelector('[data-rh-guide-h]'),
            marquee: root.querySelector('[data-rh-marquee]'),
            items: root.querySelector('[data-rh-items]'),
            rulerH: root.querySelector('[data-rh-ruler-h]'),
            rulerV: root.querySelector('[data-rh-ruler-v]'),
            canvasH: root.querySelector('[data-rh-canvas-h]'),
            canvasV: root.querySelector('[data-rh-canvas-v]'),
            cursorH: root.querySelector('[data-rh-cursor-h]'),
            cursorV: root.querySelector('[data-rh-cursor-v]'),
            cx: root.querySelector('[data-rh-cx]'),
            cy: root.querySelector('[data-rh-cy]'),
            minimap: root.querySelector('[data-rh-minimap]'),
            minimapSheet: root.querySelector('[data-rh-minimap-sheet]'),
            quickbar: root.querySelector('[data-rh-quickbar]'),
            menu: root.querySelector('[data-rh-menu]'),
            zoomLabel: root.querySelector('[data-rh-zoom-label]'),
            undo: root.querySelector('[data-rh-undo]'),
            redo: root.querySelector('[data-rh-redo]'),
            gridBtn: root.querySelector('[data-rh-grid]'),
            snapBtn: root.querySelector('[data-rh-snap]'),
            saveCompBtn: root.querySelector('[data-rh-savecomp]'),
            saveBtn: root.querySelector('[data-rh-save]')
        };
    }

    /* ───────── 数据模型 ───────── */

    function parseSpec(raw) {
        if (!raw) { return null; }
        var data;
        try {
            data = typeof raw === 'string' ? JSON.parse(raw) : raw;
        } catch (error) {
            return null;
        }
        if (!data || !data.canvas || !Array.isArray(data.components)) { return null; }
        var canvas = {
            width: clamp(num(data.canvas.width, DEFAULT_CANVAS.width) || DEFAULT_CANVAS.width, 200, 8000),
            height: clamp(num(data.canvas.height, DEFAULT_CANVAS.height) || DEFAULT_CANVAS.height, 200, 8000),
            unit: data.canvas.unit || DEFAULT_CANVAS.unit,
            grid: clamp(num(data.canvas.grid, DEFAULT_CANVAS.grid) || DEFAULT_CANVAS.grid, 2, 40)
        };
        var components = data.components.map(function (item, index) {
            var type = TYPE_LABELS[item.type] ? item.type : 'text';
            var size = TYPE_SIZES[type] || TYPE_SIZES.text;
            return {
                id: item.id ? String(item.id) : ('c' + (index + 1) + '_' + Math.floor(Math.random() * 1e6).toString(36)),
                type: type,
                x: clamp(num(item.x, 0), 0, Math.max(0, canvas.width - MIN_W)),
                y: clamp(num(item.y, 0), 0, Math.max(0, canvas.height - MIN_H)),
                w: clamp(num(item.w, size[0]) || size[0], MIN_W, canvas.width),
                h: clamp(num(item.h, size[1]) || size[1], MIN_H, canvas.height),
                z: num(item.z, index + 1) || (index + 1),
                props: Object.assign({}, DEFAULT_PROPS[type] || {}, item.props || {})
            };
        });
        return { canvas: canvas, components: components };
    }

    function serializeSpec() {
        return JSON.stringify(state.spec);
    }

    function buildDefaultSpec(report) {
        var reportName = report.name || report.code || '报表';
        var canvas = Object.assign({}, DEFAULT_CANVAS);
        var components = [{
            id: nextId(), type: 'text', x: 24, y: 16, w: 560, h: 44, z: 1,
            props: Object.assign({}, DEFAULT_PROPS.text, { text: reportName, fontSize: 24, bold: true })
        }, {
            id: nextId(), type: 'table', x: 24, y: 76, w: canvas.width - 48, h: 480, z: 2,
            props: Object.assign({}, DEFAULT_PROPS.table, { title: reportName })
        }];
        return { canvas: canvas, components: components };
    }

    /* ───────── 选择 ───────── */

    function setSelection(ids, primaryId) {
        var clean = [];
        (ids || []).forEach(function (id) {
            if (id && clean.indexOf(String(id)) < 0 && findItem(id)) { clean.push(String(id)); }
        });
        if (primaryId && clean.indexOf(String(primaryId)) >= 0) {
            clean = clean.filter(function (id) { return id !== String(primaryId); });
            clean.push(String(primaryId));
        }
        state.selectedIds = clean;
        renderStage();
        renderLayers();
        renderProps();
        syncQuickbar();
        syncHead();
    }

    function toggleSelection(id) {
        var key = String(id);
        var next = state.selectedIds.filter(function (item) { return item !== key; });
        if (next.length === state.selectedIds.length) { next.push(key); }
        setSelection(next, next.length ? next[next.length - 1] : null);
    }

    function clearSelection() {
        if (!state.selectedIds.length) { return; }
        setSelection([], null);
    }

    /* ───────── 历史 ───────── */

    function snapshot() {
        if (!state.spec) { return; }
        var json = serializeSpec();
        if (state.history[state.historyIndex] === json) { return; }
        state.history = state.history.slice(0, state.historyIndex + 1);
        state.history.push(json);
        if (state.history.length > HISTORY_LIMIT) { state.history.shift(); }
        state.historyIndex = state.history.length - 1;
        syncHead();
    }

    function scheduleSnapshot() {
        window.clearTimeout(snapshotTimer);
        snapshotTimer = window.setTimeout(function () {
            snapshot();
            markDirty();
        }, 400);
    }

    function resetHistory() {
        state.history = [];
        state.historyIndex = -1;
        snapshot();
    }

    function restoreHistory(index) {
        if (index < 0 || index >= state.history.length) { return; }
        state.historyIndex = index;
        state.spec = JSON.parse(state.history[index]);
        state.selectedIds = state.selectedIds.filter(findItem);
        markDirty();
        renderAll();
    }

    function undo() {
        if (state.historyIndex <= 0) { toastSafe('已经到最早一步了。'); return; }
        restoreHistory(state.historyIndex - 1);
    }

    function redo() {
        if (state.historyIndex >= state.history.length - 1) { toastSafe('没有可重做的步骤。'); return; }
        restoreHistory(state.historyIndex + 1);
    }

    /* ───────── 渲染：画布 ───────── */

    /* 背景解析：脏数据/老数据一律退回默认背景，不让运行页因为一段坏 JSON 白屏 */
    function parseBg(raw) {
        var bg = Object.assign({}, DEFAULT_BG);
        if (!raw) { return bg; }
        var data;
        try {
            data = typeof raw === 'string' ? JSON.parse(raw) : raw;
        } catch (error) {
            return bg;
        }
        if (!data || typeof data !== 'object') { return bg; }
        var mode = String(data.mode || 'default').toLowerCase();
        bg.mode = (mode === 'image' || mode === 'none') ? mode : 'default';
        bg.url = typeof data.url === 'string' ? data.url : '';
        bg.fileId = num(data.fileId, 0);
        var fit = String(data.fit || 'cover').toLowerCase();
        bg.fit = Object.prototype.hasOwnProperty.call(BG_FITS, fit) ? fit : 'cover';
        if (bg.mode === 'image' && !bg.url) { bg.mode = 'default'; }
        return bg;
    }

    function serializeBg() {
        var bg = state.bg || DEFAULT_BG;
        return JSON.stringify({
            mode: bg.mode || 'default',
            url: bg.url || '',
            fileId: num(bg.fileId, 0),
            fit: bg.fit || 'cover'
        });
    }

    /* CSS 里的 url() 要转义引号/括号/反斜杠：背景图地址一般是 /api/file/stream?fileKey=…，不能让它跑出字符串 */
    function cssUrlText(url) {
        return String(url || '').replace(/["'()\\\s]/g, function (ch) {
            return '\\' + ch;
        });
    }

    /* 背景 CSS：default 由样式表给（浅色渐变 + 细网格），这里只负责 image / none */
    function backgroundCss(bg) {
        var mode = (bg && bg.mode) || 'default';
        if (mode === 'none') {
            return 'background-image:none;background-color:transparent;';
        }
        if (mode !== 'image' || !bg.url) {
            return '';
        }
        var url = "url('" + cssUrlText(bg.url) + "')";
        if (bg.fit === 'repeat') {
            return 'background-image:' + url + ';background-repeat:repeat;background-size:auto;background-position:left top;background-color:#0f172a;';
        }
        return 'background-image:' + url + ';background-repeat:no-repeat;background-position:center center;'
            + 'background-size:' + (bg.fit === 'contain' ? 'contain' : 'cover') + ';background-color:#0f172a;';
    }

    function applyBackground() {
        if (!els || !els.bg) { return; }
        var bg = state.bg || DEFAULT_BG;
        els.bg.classList.toggle('is-default', bg.mode === 'default');
        els.bg.classList.toggle('is-none', bg.mode === 'none');
        els.bg.classList.toggle('is-image', bg.mode === 'image');
        els.bg.setAttribute('style', backgroundCss(bg));
    }

    function applyCanvas() {
        var canvas = canvasOf();
        var zoom = state.zoom || 1;
        els.page.style.width = canvas.width + 'px';
        els.page.style.height = canvas.height + 'px';
        els.page.style.transform = 'scale(' + zoom + ')';
        els.holder.style.width = Math.round(canvas.width * zoom) + 'px';
        els.holder.style.height = Math.round(canvas.height * zoom) + 'px';
        els.gridbg.style.setProperty('--rh-grid-step', gridVisualStep() + 'px');
        els.gridbg.classList.toggle('is-off', !state.grid);
        if (els.gridBtn) { els.gridBtn.classList.toggle('is-on', !!state.grid); }
        if (els.snapBtn) { els.snapBtn.classList.toggle('is-on', !!state.snap); }
        if (els.zoomLabel) { els.zoomLabel.textContent = Math.round(zoom * 100) + '%'; }
        applyBackground();
    }

    function renderStage() {
        if (!state.spec) { return; }
        applyCanvas();
        var list = state.spec.components.slice().sort(compareZ);
        els.items.innerHTML = list.length
            ? list.map(itemHtml).join('')
            : '<div class="rh-ds-empty">画布还是空的：从左侧拖一个组件进来，或点一下组件按钮。</div>';
        renderMinimap();
    }

    /* ───────── 右下角缩略预览（画布整体缩略 + 当前可见范围框，按住可平移） ───────── */

    var MINIMAP_MAX = 118;

    function canvasSize() {
        var canvas = canvasOf();
        return { width: Math.max(1, num(canvas.width, DEFAULT_CANVAS.width)), height: Math.max(1, num(canvas.height, DEFAULT_CANVAS.height)) };
    }

    function ratioPercent(value, total) {
        return Math.round((value / total) * 1000) / 10;
    }

    function renderMinimap() {
        if (!els || !els.minimapSheet || !state.spec) { return; }
        var size = canvasSize();
        var ratio = size.width / size.height;
        var sheetW = ratio >= 1 ? MINIMAP_MAX : Math.round(MINIMAP_MAX * ratio);
        var sheetH = ratio >= 1 ? Math.round(MINIMAP_MAX / ratio) : MINIMAP_MAX;
        els.minimapSheet.style.width = sheetW + 'px';
        els.minimapSheet.style.height = sheetH + 'px';
        var html = (state.spec.components || []).map(function (item) {
            return '<i class="rh-ds-minimap-el" data-type="' + escSafe(item.type) + '" style="'
                + 'left:' + ratioPercent(num(item.x, 0), size.width) + '%;'
                + 'top:' + ratioPercent(num(item.y, 0), size.height) + '%;'
                + 'width:' + Math.max(ratioPercent(num(item.w, 40), size.width), 1.6) + '%;'
                + 'height:' + Math.max(ratioPercent(num(item.h, 20), size.height), 1.6) + '%;"></i>';
        }).join('');
        els.minimapSheet.innerHTML = html + '<i class="rh-ds-minimap-view" data-rh-minimap-view></i>';
        updateMinimapView();
    }

    function updateMinimapView() {
        if (!els || !els.minimapSheet || !els.page || !els.stage) { return; }
        var view = els.minimapSheet.querySelector('[data-rh-minimap-view]');
        if (!view) { return; }
        var pageRect = els.page.getBoundingClientRect();
        var stageRect = els.stage.getBoundingClientRect();
        if (!pageRect.width || !pageRect.height) { view.style.display = 'none'; return; }
        // 可见范围 = 纸面矩形与机架矩形的交集，换算成纸面内部的百分比（纸面被放大拖出机架时交集为空 → 不画）
        var left = Math.max(pageRect.left, stageRect.left);
        var right = Math.min(pageRect.right, stageRect.right);
        var top = Math.max(pageRect.top, stageRect.top);
        var bottom = Math.min(pageRect.bottom, stageRect.bottom);
        if (right - left < 1 || bottom - top < 1) { view.style.display = 'none'; return; }
        view.style.display = 'block';
        view.style.left = (((left - pageRect.left) / pageRect.width) * 100) + '%';
        view.style.top = (((top - pageRect.top) / pageRect.height) * 100) + '%';
        view.style.width = (((right - left) / pageRect.width) * 100) + '%';
        view.style.height = (((bottom - top) / pageRect.height) * 100) + '%';
    }

    function panFromMinimap(event) {
        if (!els.minimapSheet || !els.page || !els.stage) { return; }
        var sheetRect = els.minimapSheet.getBoundingClientRect();
        if (!sheetRect.width || !sheetRect.height) { return; }
        var fx = clamp((event.clientX - sheetRect.left) / sheetRect.width, 0, 1);
        var fy = clamp((event.clientY - sheetRect.top) / sheetRect.height, 0, 1);
        var pageRect = els.page.getBoundingClientRect();
        var stageRect = els.stage.getBoundingClientRect();
        // 纸面左上角在滚动内容里的位置 = 当前滚动量 + 纸面相对机架左上角的偏移
        var originX = els.stage.scrollLeft + (pageRect.left - stageRect.left);
        var originY = els.stage.scrollTop + (pageRect.top - stageRect.top);
        els.stage.scrollLeft = originX + fx * pageRect.width - els.stage.clientWidth / 2;
        els.stage.scrollTop = originY + fy * pageRect.height - els.stage.clientHeight / 2;
        updateMinimapView();
    }

    function onWindowResize() {
        scheduleRulers();
        updateMinimapView();
        positionMinimap();
    }

    function bindMinimap() {
        if (!els || !els.minimap || !els.minimapSheet) { return; }
        var host = els.minimap;
        host.addEventListener('pointerdown', function (event) {
            if (event.button !== 0) { return; }
            event.preventDefault();
            host.classList.add('is-dragging');
            panFromMinimap(event);
            if (host.setPointerCapture) {
                try { host.setPointerCapture(event.pointerId); } catch (error) { /* 忽略 */ }
            }
        });
        host.addEventListener('pointermove', function (event) {
            if (!host.classList.contains('is-dragging')) { return; }
            event.preventDefault();
            panFromMinimap(event);
        });
        ['pointerup', 'pointercancel'].forEach(function (name) {
            host.addEventListener(name, function () { host.classList.remove('is-dragging'); });
        });
    }

    function itemHtml(item) {
        var isSelected = state.selectedIds.indexOf(String(item.id)) >= 0;
        var isPrimary = isSelected && String(item.id) === String(state.selectedIds[state.selectedIds.length - 1]);
        var classes = 'rh-canvas-item' + (isSelected ? (state.selectedIds.length > 1 ? ' is-selected is-multi' : ' is-selected') : '');
        var html = ''
            + '<div class="' + classes + '" data-id="' + escSafe(item.id) + '" data-type="' + escSafe(item.type) + '" style="'
            + 'left:' + round(item.x) + 'px;top:' + round(item.y) + 'px;width:' + round(item.w) + 'px;height:' + round(item.h) + 'px;'
            + 'z-index:' + num(item.z, 1) + '">'
            + contentHtml(item);
        if (isPrimary && state.selectedIds.length === 1) {
            ['nw', 'n', 'ne', 'w', 'e', 'sw', 's', 'se'].forEach(function (dir) {
                html += '<i class="rh-canvas-handle" data-dir="' + dir + '"></i>';
            });
        }
        return html + '</div>';
    }

    function contentHtml(item) {
        if (item.type === 'text') {
            var style = 'font-size:' + num(item.props.fontSize, 16) + 'px;text-align:' + (item.props.align || 'left') + ';'
                + 'color:' + (item.props.color || '#111827') + ';font-weight:' + (item.props.bold ? '700' : '400') + ';';
            return '<div class="rh-item-text" style="' + style + 'white-space:pre-wrap">' + escSafe(item.props.text || '文本') + '</div>';
        }
        if (item.type === 'table') { return tableHtml(item); }
        if (item.type === 'chart') { return chartHtml(item); }
        if (item.type === 'param') {
            return '<div class="rh-item-text" style="display:flex;align-items:center;gap:.35rem;padding:.3rem .45rem">'
                + '<span class="rh-tag">' + escSafe(item.props.label || '参数') + '</span>'
                + '<span class="rh-item-hint" style="padding:0">' + escSafe(item.props.paramName || '（未绑定查询参数）') + '</span></div>';
        }
        if (item.type === 'image') {
            if (!item.props.src) { return '<div class="rh-item-hint">图片：在右侧属性里填地址</div>'; }
            return '<img src="' + escSafe(item.props.src) + '" alt="' + escSafe(item.props.alt || '') + '" '
                + 'style="width:100%;height:100%;object-fit:' + (item.props.fit || 'contain') + ';display:block" />';
        }
        return '<div style="height:100%;background:' + (item.props.color || '#d0d7e2') + '"></div>';
    }

    function columnName(col) {
        if (!col) { return ''; }
        if (typeof col === 'string') { return col; }
        return String(col.name || col.field || col.label || '');
    }

    function columnLabel(col) {
        if (!col) { return ''; }
        if (typeof col === 'string') { return col; }
        return String(col.label || col.name || col.field || '');
    }

    function cellText(row, col) {
        if (!row) { return ''; }
        var name = columnName(col);
        var value = row[name];
        if (value === undefined || value === null) { return ''; }
        if (typeof value === 'object') { return JSON.stringify(value); }
        // ISO 时间（2026-11-14T17:02:33.237385）在画布上又长又难读，跟运行页一样压成 yyyy-MM-dd
        if (typeof value === 'string' && value.length > 10 && value.charAt(4) === '-' && value.indexOf('T') > 0) {
            return value.slice(0, 10);
        }
        return String(value);
    }

    // 运行结果统一成 { columns:[{field,label,isNumeric}], rows:[{字段:值}], total, elapsedMs }
    // 后端 ReportRunResult 的行是「按列顺序的数组」（List<List<object?>>，见 ReportDto.cs:203），
    // 早前这里按对象 row['字段名'] 取值，取到的永远是 undefined ——
    // 画布上点「预览数据」只弹 12 行的 toast，图表/表格却一片空白，就是这个原因。
    function normalizeRun(result) {
        if (!result || result.ok === false) { return null; }
        var columns = (result.columns || []).map(function (col) {
            if (typeof col === 'string') { return { field: col, label: col, isNumeric: false }; }
            var field = String(col.field || col.name || col.label || '');
            return { field: field, label: String(col.label || col.field || field), isNumeric: !!col.isNumeric };
        });
        var rows = (result.rows || []).map(function (row) {
            if (!row || typeof row !== 'object' || !Array.isArray(row)) { return row || {}; }
            var mapped = {};
            columns.forEach(function (col, index) { mapped[col.field] = row[index]; });
            return mapped;
        });
        return { columns: columns, rows: rows, total: result.total || rows.length, elapsedMs: result.elapsedMs || 0 };
    }

    function datasetKeyOf(item) {
        return String((item && item.props && item.props.datasetCode) || '');
    }

    function previewFor(item) {
        return state.previews[datasetKeyOf(item)] || null;
    }

    function datasetLabel(code) {
        var hit = (state.datasets || []).filter(function (row) { return String(row.code) === String(code); })[0];
        return hit ? (hit.name || hit.code) : code;
    }

    function tableHtml(item) {
        var preview = previewFor(item);
        if (!preview || !preview.columns || !preview.columns.length) {
            return '<div class="rh-item-hint">' + (preview ? '预览没有返回列'
                : (datasetKeyOf(item) ? '点工具条「预览数据」拉取「' + escSafe(datasetLabel(datasetKeyOf(item))) + '」的数据' : '点工具条「预览数据」后显示数据')) + '</div>';
        }
        var rowHeight = 26;
        var limit = Math.max(1, Math.floor((num(item.h, 260) - 34) / rowHeight));
        var head = preview.columns.map(function (col) { return '<th>' + escSafe(columnLabel(col)) + '</th>'; }).join('');
        var body = (preview.rows || []).slice(0, limit).map(function (row) {
            return '<tr>' + preview.columns.map(function (col) { return '<td>' + escSafe(cellText(row, col)) + '</td>'; }).join('') + '</tr>';
        }).join('');
        return '<div class="rh-canvas-table-wrap"><table class="rh-canvas-table"><thead><tr>' + head + '</tr></thead><tbody>' + body + '</tbody></table></div>';
    }

    function chartData(item) {
        var preview = previewFor(item);
        if (!preview || !preview.rows || !preview.rows.length || !preview.columns || !preview.columns.length) { return null; }
        var columns = preview.columns;
        var labelField = blank(item.props.labelField) ? columnName(columns[0]) : String(item.props.labelField);
        var valueField = String(item.props.valueField || '');
        if (!valueField) {
            var numeric = columns.filter(function (col) {
                var name = columnName(col);
                if (name === labelField) { return false; }
                return preview.rows.some(function (row) {
                    var raw = cellText(row, col);
                    return raw !== '' && isFinite(Number(raw));
                });
            });
            valueField = numeric.length ? columnName(numeric[0]) : columnName(columns[columns.length - 1]);
        }
        var points = preview.rows.slice(0, 24).map(function (row) {
            return { label: String(cellText(row, { name: labelField })), value: Number(cellText(row, { name: valueField })) || 0 };
        });
        return { labelField: labelField, valueField: valueField, points: points };
    }

    function chartHtml(item) {
        var data = chartData(item);
        var title = item.props.title || '';
        if (!data) {
            return '<div class="rh-item-hint">' + (previewFor(item) ? '预览里没有可用数值列'
                : (datasetKeyOf(item) ? '点工具条「预览数据」拉取「' + escSafe(datasetLabel(datasetKeyOf(item))) + '」的数据' : '点工具条「预览数据」后显示图表')) + '</div>';
        }
        var max = Math.max.apply(null, data.points.map(function (point) { return point.value; }).concat([1]));
        var total = data.points.reduce(function (sum, point) { return sum + Math.max(0, point.value); }, 0) || 1;
        var inner = '';
        if (item.props.chartType === 'pie') {
            var start = -Math.PI / 2;
            var colors = ['#2563eb', '#0ea5e9', '#10b981', '#f59e0b', '#ef4444', '#8b5cf6', '#14b8a6', '#eab308'];
            data.points.forEach(function (point, index) {
                var angle = (Math.max(0, point.value) / total) * Math.PI * 2;
                var end = start + angle;
                var large = angle > Math.PI ? 1 : 0;
                var x1 = 240 + 110 * Math.cos(start), y1 = 150 + 110 * Math.sin(start);
                var x2 = 240 + 110 * Math.cos(end), y2 = 150 + 110 * Math.sin(end);
                inner += '<path d="M240 150 L' + x1.toFixed(1) + ' ' + y1.toFixed(1) + ' A110 110 0 ' + large + ' 1 ' + x2.toFixed(1) + ' ' + y2.toFixed(1) + ' Z" fill="' + colors[index % colors.length] + '"></path>';
                start = end;
            });
        } else if (item.props.chartType === 'line') {
            var stepX = data.points.length > 1 ? 440 / (data.points.length - 1) : 0;
            var path = data.points.map(function (point, index) {
                var x = 20 + index * stepX;
                var y = 250 - (point.value / max) * 200;
                return (index === 0 ? 'M' : 'L') + x.toFixed(1) + ' ' + y.toFixed(1);
            }).join(' ');
            inner = '<path d="' + path + '" fill="none" stroke="#2563eb" stroke-width="2"></path>'
                + data.points.map(function (point, index) {
                    var x = 20 + index * stepX;
                    var y = 250 - (point.value / max) * 200;
                    return '<circle cx="' + x.toFixed(1) + '" cy="' + y.toFixed(1) + '" r="3" fill="#2563eb"></circle>';
                }).join('');
        } else {
            var gap = 8;
            var barWidth = Math.max(6, (440 - gap * (data.points.length - 1)) / Math.max(1, data.points.length));
            inner = data.points.map(function (point, index) {
                var height = Math.max(2, (point.value / max) * 200);
                var x = 20 + index * (barWidth + gap);
                return '<rect x="' + x.toFixed(1) + '" y="' + (250 - height).toFixed(1) + '" width="' + barWidth.toFixed(1)
                    + '" height="' + height.toFixed(1) + '" rx="2" fill="#2563eb"></rect>';
            }).join('');
            inner += '<line x1="16" y1="250" x2="464" y2="250" stroke="#cbd5e1"></line>';
        }
        return '<div class="rh-chart-wrap">'
            + (title ? '<div class="rh-chart-title">' + escSafe(title) + '</div>' : '')
            + '<svg class="rh-chart" viewBox="0 0 480 280" preserveAspectRatio="none">' + inner + '</svg></div>';
    }

    /* ───────── 渲染：左侧调色板 / 图层 ───────── */

    function renderPalette() {
        var html = '';
        PALETTE_GROUPS.forEach(function (group) {
            html += '<div class="rh-ds-group"><h5><i class="rh-ds-dot" data-tone="' + group.tone + '"></i>' + escSafe(group.title) + '</h5>'
                + '<div class="rh-ds-palette">'
                + group.items.map(function (item) {
                    return '<button type="button" class="rh-ds-pal" draggable="true" data-tone="' + group.tone + '"'
                        + ' data-add="' + escSafe(item.kind) + '"' + (item.chartType ? ' data-chart="' + escSafe(item.chartType) + '"' : '')
                        + ' title="点击添加，或直接拖进画布">'
                        + '<span class="rh-ds-glyph">' + escSafe(item.glyph) + '</span>'
                        + '<span class="rh-ds-name">' + escSafe(item.label) + '</span></button>';
                }).join('')
                + '</div></div>';
        });

        html += '<div class="rh-ds-group"><h5><i class="rh-ds-dot" data-tone="mine"></i>我的组件</h5>';
        if (state.componentLoading) {
            html += '<div class="rh-ds-tip">正在加载组件库…</div>';
        } else if (!state.components.length) {
            html += '<div class="rh-ds-tip">组件库是空的：选中一个图表或表格点「保存为组件」，就会在别的看板里出现；'
                + '选中多个再点，则把它们按相对位置存成一套组合，放回来时自动拆成原来的样子。</div>';
        } else {
            html += '<div class="rh-ds-palette is-mine">'
                + state.components.map(function (template) {
                    var info = templateInfo(template);
                    return '<button type="button" class="rh-ds-pal" draggable="true" data-tone="mine" data-add-component="' + escSafe(template.id) + '"'
                        + ' title="' + escSafe((template.name || template.code) + '（' + info.label + '）') + '">'
                        + '<span class="rh-ds-glyph">' + escSafe(paletteGlyph(info.type, info.props)) + '</span>'
                        + '<span class="rh-ds-name">' + escSafe(template.name || template.code) + '</span></button>';
                }).join('')
                + '</div>';
        }
        html += '</div>';
        els.palette.innerHTML = html;
    }

    // 组件库条目 → 展示信息：组合（componentType = 6）按 props.items 统计子控件
    function templateInfo(template) {
        var props = parseJsonObject(template && template.props);
        if (Number(template && template.componentType) === COMBO_TYPE) {
            var items = props && Array.isArray(props.items) ? props.items : [];
            return {
                type: 'combo',
                label: '组合 · ' + items.length + ' 个控件',
                props: props,
                items: items
            };
        }
        var type = artistTypeOf(template);
        return { type: type, label: TYPE_LABELS[type] || '组件', props: props, items: null };
    }

    function paletteGlyph(type, props) {
        if (type === 'chart') {
            var chartType = props && props.chartType;
            return chartType === 'pie' ? '◕' : (chartType === 'line' ? '⌇' : '▥');
        }
        return ({ text: 'T', table: '▦', param: '⌗', image: '▣', line: '—', combo: '▤' })[type] || '▢';
    }

    function renderLayers() {
        if (!state.spec) { return; }
        var primary = state.selectedIds.length ? state.selectedIds[state.selectedIds.length - 1] : null;
        var rows = state.spec.components.slice().sort(compareZ).reverse().map(function (item, index) {
            var isSelected = state.selectedIds.indexOf(String(item.id)) >= 0;
            var label = layerLabel(item);
            return '<div class="rh-layer-row' + (isSelected ? ' is-on' : '') + '" data-layer="' + escSafe(item.id) + '">'
                + '<span class="rh-layer-type">' + escSafe(TYPE_LABELS[item.type] || item.type) + '</span>'
                + '<span class="rh-layer-text" title="' + escSafe(label) + '">' + escSafe(label) + '</span>'
                + '<span class="rh-layer-ops">'
                + '<button type="button" class="rh-icon-btn" data-op="up" title="上移">↑</button>'
                + '<button type="button" class="rh-icon-btn" data-op="down" title="下移">↓</button>'
                + '<button type="button" class="rh-icon-btn" data-op="del" title="删除">✕</button>'
                + '</span></div>';
        }).join('');
        els.layers.innerHTML = rows || '<div class="rh-ds-tip">还没有图层。</div>';
        els.count.textContent = String(state.spec.components.length);
        if (primary && findItem(primary)) { /* 选中态已在行上体现 */ }
    }

    function layerLabel(item) {
        if (item.type === 'text') { return item.props.text || '文本'; }
        if (item.type === 'chart') { return (CHART_LABELS[item.props.chartType] || '图表') + (item.props.title ? ' · ' + item.props.title : ''); }
        if (item.type === 'table') { return item.props.title || '表格'; }
        if (item.type === 'param') { return item.props.label || '参数'; }
        if (item.type === 'image') { return item.props.alt || '图片'; }
        return '分隔线';
    }

    /* ───────── 渲染：属性面板 / 快捷条 / 头部 ───────── */

    function fieldHtml(label, name, value, extra) {
        return '<label class="rh-field"><span>' + escSafe(label) + '</span>'
            + '<input class="rh-input" type="number" data-prop="' + name + '" value="' + escSafe(value) + '" ' + (extra || '') + ' /></label>';
    }

    // 控件的数据源：「跟报表走」= 用报表自身数据集，其余是 SysReportDataset 里的数据集编码
    function datasetFieldHtml(item) {
        var current = String(item.props.datasetCode || '');
        var options = '<option value=""' + (current ? '' : ' selected') + '>跟报表走（报表自己的数据集）</option>'
            + (state.datasets || []).map(function (row) {
                var code = String(row.code || '');
                return '<option value="' + escSafe(code) + '"' + (current === code ? ' selected' : '') + '>'
                    + escSafe((row.name || code) + '（' + code + '）') + '</option>';
            }).join('');
        return '<label class="rh-field"><span>数据源</span><select class="rh-select" data-prop="p.datasetCode">' + options + '</select></label>';
    }

    // 分类/数值字段：预览过该数据源就给下拉（字段名不会写错），没预览过退回文本框
    function chartFieldHtml(item, label, name, placeholder) {
        var preview = previewFor(item);
        var columns = (preview && preview.columns) || [];
        var current = String(item.props[name.slice(2)] || '');
        if (!columns.length) {
            return '<label class="rh-field"><span>' + escSafe(label) + '</span>'
                + '<input class="rh-input" data-prop="' + name + '" placeholder="' + escSafe(placeholder) + '" value="' + escSafe(current) + '" /></label>';
        }
        var options = '<option value=""' + (current ? '' : ' selected') + '>' + escSafe(placeholder) + '</option>'
            + columns.map(function (col) {
                return '<option value="' + escSafe(col.field) + '"' + (current === col.field ? ' selected' : '') + '>'
                    + escSafe(col.label || col.field) + '</option>';
            }).join('');
        return '<label class="rh-field"><span>' + escSafe(label) + '</span><select class="rh-select" data-prop="' + name + '">' + options + '</select></label>';
    }

    function renderProps() {
        if (!state.spec) { return; }
        var items = selectedItems();
        if (!items.length) {
            els.props.innerHTML = '<div class="rh-ds-tip">'
                + '点画布上的组件开始编辑；也可以从左侧「图表 / 数据 / 文本」里拖一个进来。<br /><br />'
                + '多选：按住 Ctrl 点选，或在画布空白处拖出选框。<br />'
                + '右键画布有对齐、分布、保存为组件等快捷操作。</div>';
            return;
        }
        if (items.length > 1) {
            els.props.innerHTML = ''
                + '<div class="rh-card-desc" style="margin-bottom:.5rem">已选中 <b>' + items.length + '</b> 个组件。</div>'
                + '<div class="rh-props-save">'
                + '<button type="button" class="rh-btn rh-btn-primary rh-btn-sm" data-op="save-component">保存为组合</button>'
                + '<span>把这 ' + items.length + ' 个控件按现在的相对位置存成一套，别的看板里点一下就能整组放回来（放回来仍可逐个调）。</span>'
                + '</div>'
                + '<div class="rh-props-ops">'
                + '<button type="button" class="rh-btn rh-btn-sm" data-op="dup">再制</button>'
                + '<button type="button" class="rh-btn rh-btn-danger rh-btn-sm" data-op="del">删除</button>'
                + '</div>';
            return;
        }

        var item = items[0];
        var html = '';
        // 组件库主线：把单个控件抽出来复用，入口放最显眼的位置
        html += '<div class="rh-props-save">'
            + '<button type="button" class="rh-btn rh-btn-primary rh-btn-sm" data-op="save-component">保存为组件</button>'
            + '<span>把这块「' + escSafe(TYPE_LABELS[item.type] || item.type) + '」存进组件库，别的看板可以再拖出来用。</span>'
            + '</div>';

        html += '<div class="rh-row2">'
            + fieldHtml('X', 'x', round(item.x))
            + fieldHtml('Y', 'y', round(item.y))
            + '</div><div class="rh-row2">'
            + fieldHtml('宽', 'w', round(item.w))
            + fieldHtml('高', 'h', round(item.h))
            + '</div><div class="rh-row2">'
            + '<label class="rh-field"><span>类型</span><input class="rh-input" value="' + escSafe(TYPE_LABELS[item.type] || item.type) + '" disabled /></label>'
            + fieldHtml('层级', 'z', num(item.z, 1))
            + '</div>';

        if (item.type === 'text') {
            html += '<label class="rh-field"><span>内容</span><textarea class="rh-input rh-textarea" rows="3" data-prop="p.text">' + escSafe(item.props.text || '') + '</textarea></label>'
                + '<div class="rh-row2">'
                + fieldHtml('字号', 'p.fontSize', num(item.props.fontSize, 16))
                + '<label class="rh-field"><span>对齐</span><select class="rh-select" data-prop="p.align">'
                + ['left', 'center', 'right'].map(function (value) {
                    return '<option value="' + value + '"' + (item.props.align === value ? ' selected' : '') + '>'
                        + ({ left: '左对齐', center: '居中', right: '右对齐' })[value] + '</option>';
                }).join('') + '</select></label>'
                + '</div>'
                + '<div class="rh-row2">'
                + '<label class="rh-field"><span>颜色</span><input class="rh-input" type="color" data-prop="p.color" value="' + escSafe(item.props.color || '#111827') + '" /></label>'
                + '<label class="rh-check"><input type="checkbox" data-prop="p.bold"' + (item.props.bold ? ' checked' : '') + ' /> 加粗</label>'
                + '</div>';
        } else if (item.type === 'chart') {
            html += datasetFieldHtml(item)
                + '<label class="rh-field"><span>标题</span><input class="rh-input" data-prop="p.title" value="' + escSafe(item.props.title || '') + '" /></label>'
                + '<label class="rh-field"><span>图形</span><select class="rh-select" data-prop="p.chartType">'
                + ['bar', 'line', 'pie'].map(function (value) {
                    return '<option value="' + value + '"' + (item.props.chartType === value ? ' selected' : '') + '>' + CHART_LABELS[value] + '</option>';
                }).join('') + '</select></label>'
                + '<div class="rh-row2">'
                + chartFieldHtml(item, '分类字段', 'p.labelField', '留空=第一列')
                + chartFieldHtml(item, '数值字段', 'p.valueField', '留空=自动')
                + '</div>';
        } else if (item.type === 'table') {
            html += datasetFieldHtml(item)
                + '<label class="rh-field"><span>标题</span><input class="rh-input" data-prop="p.title" value="' + escSafe(item.props.title || '') + '" /></label>';
        } else if (item.type === 'param') {
            html += '<div class="rh-row2">'
                + '<label class="rh-field"><span>显示名</span><input class="rh-input" data-prop="p.label" value="' + escSafe(item.props.label || '') + '" /></label>'
                + '<label class="rh-field"><span>参数名</span><input class="rh-input" data-prop="p.paramName" value="' + escSafe(item.props.paramName || '') + '" /></label>'
                + '</div>';
        } else if (item.type === 'image') {
            html += '<label class="rh-field"><span>图片地址</span><input class="rh-input" data-prop="p.src" placeholder="https://… 或 /api/file/…" value="' + escSafe(item.props.src || '') + '" /></label>'
                + '<label class="rh-field"><span>说明</span><input class="rh-input" data-prop="p.alt" value="' + escSafe(item.props.alt || '') + '" /></label>';
        } else {
            html += '<label class="rh-field"><span>颜色</span><input class="rh-input" type="color" data-prop="p.color" value="' + escSafe(item.props.color || '#d0d7e2') + '" /></label>';
        }

        html += '<div class="rh-props-sub">对齐画布</div>'
            + '<div class="rh-props-align">'
            + '<button type="button" class="rh-btn rh-btn-sm" data-align="left">左</button>'
            + '<button type="button" class="rh-btn rh-btn-sm" data-align="hcenter">水平中</button>'
            + '<button type="button" class="rh-btn rh-btn-sm" data-align="right">右</button>'
            + '<button type="button" class="rh-btn rh-btn-sm" data-align="top">上</button>'
            + '<button type="button" class="rh-btn rh-btn-sm" data-align="vcenter">垂直中</button>'
            + '<button type="button" class="rh-btn rh-btn-sm" data-align="bottom">下</button>'
            + '</div>'
            + '<div class="rh-props-sub">操作</div>'
            + '<div class="rh-props-ops">'
            + '<button type="button" class="rh-btn rh-btn-sm" data-op="front">置顶</button>'
            + '<button type="button" class="rh-btn rh-btn-sm" data-op="back">置底</button>'
            + '<button type="button" class="rh-btn rh-btn-sm" data-op="dup">再制</button>'
            + '<button type="button" class="rh-btn rh-btn-danger rh-btn-sm" data-op="del">删除</button>'
            + '</div>';
        els.props.innerHTML = html;
    }

    function positionMinimap() {
        if (!els || !els.minimap || !els.stageWrap || !els.quickbar) { return; }
        var base = 10; // .rh-ds-minimap 的 bottom: .6rem ≈ 9.6px
        if (!els.quickbar.classList.contains('is-on')) {
            els.minimap.style.bottom = '';
            return;
        }
        var wrapRect = els.stageWrap.getBoundingClientRect();
        var barRect = els.quickbar.getBoundingClientRect();
        // 快捷条（z-index 30）浮在机架底部，缩略预览整体抬到它上面，留 6px 间隙；量出来算，快捷条换行变高也不会压住
        var lifted = Math.round(wrapRect.bottom - barRect.top) + 6;
        els.minimap.style.bottom = (lifted > base + 2 ? lifted : base) + 'px';
    }

    function syncQuickbar() {
        var items = selectedItems();
        var on = items.length > 0;
        els.quickbar.classList.toggle('is-on', on);
        if (!on) {
            window.requestAnimationFrame(positionMinimap);
            return;
        }
        var info = els.quickbar.querySelector('[data-rh-qb-info]');
        if (info) { info.textContent = items.length > 1 ? ('已选中 ' + items.length + ' 个') : (TYPE_LABELS[items[0].type] || '组件'); }
        var singleButtons = els.quickbar.querySelectorAll('[data-qb-single]');
        for (var i = 0; i < singleButtons.length; i += 1) { singleButtons[i].disabled = items.length !== 1; }
        // 快捷条/工具条上「保存为组件」的文案随选中数量变：多选存成组合
        var saveBtns = els.quickbar.querySelectorAll('[data-qb-savecomp]');
        for (var j = 0; j < saveBtns.length; j += 1) {
            saveBtns[j].textContent = items.length > 1 ? '保存为组合' : '保存为组件';
        }
        window.requestAnimationFrame(positionMinimap);
    }

    function syncHead() {
        if (!els || !els.root) { return; }
        var report = state.report;
        if (state.studio) {
            els.title.textContent = '组件工作室';
            els.sub.textContent = '不绑定看板：拖左侧控件进画布，调好位置和属性后点「保存为组件」；'
                + '选中多个再点同一个按钮，就按现在的相对位置存成一套组合（画布 '
                + canvasOf().width + '×' + canvasOf().height + '）。';
            els.stateLabel.textContent = state.saving ? '保存中…' : '';
        } else {
            els.title.textContent = report ? (report.name || report.code) : '报表设计';
            els.sub.textContent = report
                ? ('编码 ' + (report.code || '') + ' · 画布 ' + canvasOf().width + '×' + canvasOf().height
                    + (state.dirty ? ' · 未保存' : ''))
                : '正在加载报表…';
            els.stateLabel.textContent = state.saving ? '保存中…' : (state.dirty ? '有未保存的改动' : '');
        }
        // 工作室里没有报表可存：把「保存画布」藏掉（Ctrl+S 也会被 save() 拦下）
        if (els.saveBtn) { els.saveBtn.hidden = !!state.studio; }
        els.undo.disabled = state.historyIndex <= 0;
        els.redo.disabled = state.historyIndex >= state.history.length - 1;
        els.saveBtn.disabled = !!state.saving;
        els.saveCompBtn.disabled = state.selectedIds.length === 0;
        els.saveCompBtn.textContent = state.selectedIds.length > 1 ? '保存为组合' : '保存为组件';
        if (els.gridBtn) { els.gridBtn.classList.toggle('is-on', !!state.grid); }
        if (els.snapBtn) { els.snapBtn.classList.toggle('is-on', !!state.snap); }
        if (els.zoomLabel) { els.zoomLabel.textContent = Math.round((state.zoom || 1) * 100) + '%'; }
    }

    function renderAll() {
        if (!state.spec) { return; }
        renderStage();
        renderLayers();
        renderProps();
        renderPalette();
        syncQuickbar();
        syncHead();
        scheduleRulers();
    }

    /* ───────── 标尺 / 坐标读数 ───────── */

    var rulerTimer = 0;
    function scheduleRulers() {
        window.clearTimeout(rulerTimer);
        rulerTimer = window.setTimeout(drawRulers, 16);
    }

    function pickStep(scale) {
        var candidates = [10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000];
        for (var i = 0; i < candidates.length; i += 1) {
            if (candidates[i] * scale >= 46) { return candidates[i]; }
        }
        return candidates[candidates.length - 1];
    }

    function drawRulers() {
        if (!els || !els.page || !state.spec) { return; }
        var pageRect = els.page.getBoundingClientRect();
        drawRulerAxis('h', pageRect);
        drawRulerAxis('v', pageRect);
    }

    function drawRulerAxis(axis, pageRect) {
        var ruler = axis === 'h' ? els.rulerH : els.rulerV;
        var canvas = axis === 'h' ? els.canvasH : els.canvasV;
        if (!ruler || !canvas) { return; }
        var rect = ruler.getBoundingClientRect();
        var width = Math.max(1, Math.round(rect.width));
        var height = Math.max(1, Math.round(rect.height));
        var dpr = window.devicePixelRatio || 1;
        if (canvas.width !== Math.round(width * dpr) || canvas.height !== Math.round(height * dpr)) {
            canvas.width = Math.round(width * dpr);
            canvas.height = Math.round(height * dpr);
        }
        var ctx = canvas.getContext('2d');
        if (!ctx) { return; }
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        ctx.clearRect(0, 0, width, height);
        ctx.fillStyle = '#20252d';
        ctx.fillRect(0, 0, width, height);

        var scale = state.zoom || 1;
        var span = axis === 'h' ? width : height;
        var origin = axis === 'h' ? (pageRect.left - rect.left) : (pageRect.top - rect.top);
        var total = axis === 'h' ? canvasOf().width : canvasOf().height;
        var step = pickStep(scale);
        var minor = step / (step % 5 === 0 ? 5 : 2);

        ctx.strokeStyle = '#39414f';
        ctx.beginPath();
        for (var v = 0; v <= total + 0.5; v += minor) {
            var pos = origin + v * scale;
            if (pos < -1 || pos > span + 1) { continue; }
            if (axis === 'h') {
                ctx.moveTo(Math.round(pos) + 0.5, height - 4);
                ctx.lineTo(Math.round(pos) + 0.5, height);
            } else {
                ctx.moveTo(width - 4, Math.round(pos) + 0.5);
                ctx.lineTo(width, Math.round(pos) + 0.5);
            }
        }
        ctx.stroke();

        ctx.strokeStyle = '#556074';
        ctx.beginPath();
        for (var major = 0; major <= total + 0.5; major += step) {
            var majorPos = origin + major * scale;
            if (majorPos < -1 || majorPos > span + 1) { continue; }
            if (axis === 'h') {
                ctx.moveTo(Math.round(majorPos) + 0.5, height - 9);
                ctx.lineTo(Math.round(majorPos) + 0.5, height);
            } else {
                ctx.moveTo(width - 9, Math.round(majorPos) + 0.5);
                ctx.lineTo(width, Math.round(majorPos) + 0.5);
            }
        }
        ctx.stroke();

        ctx.fillStyle = '#8b98ab';
        ctx.font = '9px system-ui, -apple-system, "Segoe UI", sans-serif';
        for (var label = 0; label <= total + 0.5; label += step) {
            var labelPos = origin + label * scale;
            if (labelPos < 4 || labelPos > span - 2) { continue; }
            if (axis === 'h') {
                ctx.textAlign = 'left';
                ctx.textBaseline = 'top';
                ctx.fillText(String(label), Math.round(labelPos) + 2, 3);
            } else {
                ctx.save();
                ctx.translate(10, Math.round(labelPos) - 2);
                ctx.rotate(-Math.PI / 2);
                ctx.textAlign = 'right';
                ctx.textBaseline = 'middle';
                ctx.fillText(String(label), 0, 0);
                ctx.restore();
            }
        }

        // 画布 0..总长的区间也画一条底色，让人知道可用的范围
        var startPos = origin;
        var endPos = origin + total * scale;
        ctx.strokeStyle = '#3f7dd8';
        ctx.beginPath();
        if (axis === 'h') {
            ctx.moveTo(Math.max(0, startPos) + 0.5, height - 0.5);
            ctx.lineTo(Math.min(span, Math.max(0, endPos)) + 0.5, height - 0.5);
        } else {
            ctx.moveTo(width - 0.5, Math.max(0, startPos) + 0.5);
            ctx.lineTo(width - 0.5, Math.min(span, Math.max(0, endPos)) + 0.5);
        }
        ctx.stroke();
    }

    function pagePoint(clientX, clientY) {
        var rect = els.page.getBoundingClientRect();
        var scale = state.zoom || 1;
        return { x: (clientX - rect.left) / scale, y: (clientY - rect.top) / scale };
    }

    function positionCursor(point) {
        var pageRect = els.page.getBoundingClientRect();
        var rectH = els.rulerH.getBoundingClientRect();
        var rectV = els.rulerV.getBoundingClientRect();
        var scale = state.zoom || 1;
        var left = (pageRect.left - rectH.left) + point.x * scale;
        var top = (pageRect.top - rectV.top) + point.y * scale;
        els.cursorH.style.display = 'block';
        els.cursorH.style.transform = 'translateX(' + left.toFixed(1) + 'px)';
        els.cursorV.style.display = 'block';
        els.cursorV.style.transform = 'translateY(' + top.toFixed(1) + 'px)';
        els.cx.textContent = String(Math.round(point.x));
        els.cy.textContent = String(Math.round(point.y));
    }

    function hideCursor() {
        els.cursorH.style.display = 'none';
        els.cursorV.style.display = 'none';
        els.cx.textContent = '—';
        els.cy.textContent = '—';
    }

    /* ───────── 吸附 ───────── */

    function snapToGrid(value) {
        var step = gridStep();
        return Math.round(value / step) * step;
    }

    function showGuides(vx, hy) {
        if (vx === null || vx === undefined) {
            els.guideV.style.display = 'none';
        } else {
            els.guideV.style.display = 'block';
            els.guideV.style.transform = 'translateX(' + round(vx) + 'px)';
        }
        if (hy === null || hy === undefined) {
            els.guideH.style.display = 'none';
        } else {
            els.guideH.style.display = 'block';
            els.guideH.style.transform = 'translateY(' + round(hy) + 'px)';
        }
    }

    function hideGuides() {
        els.guideV.style.display = 'none';
        els.guideH.style.display = 'none';
    }

    // 计算包围盒与同级其它组件的边线吸附；返回 { dx, dy, vx, hy }
    function snapBox(box, others) {
        var canvas = canvasOf();
        var result = { dx: 0, dy: 0, vx: null, hy: null };
        if (!state.snap) { return result; }

        var xTargets = [0, canvas.width / 2, canvas.width];
        var yTargets = [0, canvas.height / 2, canvas.height];
        others.forEach(function (other) {
            xTargets.push(other.x, other.x + other.w / 2, other.x + other.w);
            yTargets.push(other.y, other.y + other.h / 2, other.y + other.h);
        });
        var ownX = [box.x, box.x + box.w / 2, box.x + box.w];
        var ownY = [box.y, box.y + box.h / 2, box.y + box.h];

        function nearest(ownList, targetList) {
            var best = null;
            ownList.forEach(function (own) {
                targetList.forEach(function (target) {
                    var delta = target - own;
                    if (Math.abs(delta) <= SNAP_GAP && (!best || Math.abs(delta) < Math.abs(best.delta))) {
                        best = { delta: delta, at: target };
                    }
                });
            });
            return best;
        }

        var bestX = nearest(ownX, xTargets);
        if (bestX) { result.dx = bestX.delta; result.vx = bestX.at; }
        var bestY = nearest(ownY, yTargets);
        if (bestY) { result.dy = bestY.delta; result.hy = bestY.at; }
        return result;
    }

    /* ───────── 拖拽 / 缩放 ───────── */

    function startDrag(item, mode, handle, event) {
        var origins = {};
        var items = mode === 'move' ? selectedItems() : [item];
        if (mode === 'move' && items.indexOf(item) < 0) { items = [item]; }
        items.forEach(function (each) {
            origins[String(each.id)] = { x: each.x, y: each.y, w: each.w, h: each.h };
        });
        var box = null;
        if (mode === 'move') {
            var minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
            items.forEach(function (each) {
                minX = Math.min(minX, each.x);
                minY = Math.min(minY, each.y);
                maxX = Math.max(maxX, each.x + each.w);
                maxY = Math.max(maxY, each.y + each.h);
            });
            box = { x: minX, y: minY, w: maxX - minX, h: maxY - minY };
        }
        var others = state.spec.components.filter(function (each) {
            return !origins[String(each.id)];
        });
        state.drag = {
            mode: mode,
            handle: handle,
            itemId: String(item.id),
            origins: origins,
            box: box,
            others: others,
            startX: event.clientX,
            startY: event.clientY,
            moved: false
        };
        document.body.classList.add('rh-dragging');
        window.addEventListener('pointermove', onDragMove);
        window.addEventListener('pointerup', onDragEnd, { once: false });
        window.addEventListener('pointercancel', onDragEnd, { once: false });
    }

    function nodesOfDrag() {
        var nodes = {};
        state.selectedIds.forEach(function (id) {
            var node = els.items.querySelector('[data-id="' + String(id).replace(/"/g, '\\"') + '"]');
            if (node) { nodes[String(id)] = node; }
        });
        return nodes;
    }

    function applyItemBox(item) {
        var node = els.items.querySelector('[data-id="' + String(item.id).replace(/"/g, '\\"') + '"]');
        if (!node) { return; }
        node.style.left = round(item.x) + 'px';
        node.style.top = round(item.y) + 'px';
        node.style.width = round(item.w) + 'px';
        node.style.height = round(item.h) + 'px';
        node.style.zIndex = String(num(item.z, 1));
    }

    function onDragMove(event) {
        var drag = state.drag;
        if (!drag) { return; }
        event.preventDefault();
        var scale = state.zoom || 1;
        var dx = (event.clientX - drag.startX) / scale;
        var dy = (event.clientY - drag.startY) / scale;
        if (Math.abs(dx) > 0.6 || Math.abs(dy) > 0.6) { drag.moved = true; }
        var canvas = canvasOf();

        if (drag.mode === 'move') {
            var box = { x: drag.box.x + dx, y: drag.box.y + dy, w: drag.box.w, h: drag.box.h };
            var snapped = snapBox(box, drag.others);
            box.x += snapped.dx;
            box.y += snapped.dy;
            if (state.snap && snapped.vx === null) { box.x = snapToGrid(box.x); }
            if (state.snap && snapped.hy === null) { box.y = snapToGrid(box.y); }
            box.x = clamp(box.x, 0, Math.max(0, canvas.width - box.w));
            box.y = clamp(box.y, 0, Math.max(0, canvas.height - box.h));
            var finalDx = box.x - drag.box.x;
            var finalDy = box.y - drag.box.y;
            Object.keys(drag.origins).forEach(function (id) {
                var item = findItem(id);
                var origin = drag.origins[id];
                if (!item || !origin) { return; }
                item.x = origin.x + finalDx;
                item.y = origin.y + finalDy;
                applyItemBox(item);
            });
            showGuides(snapped.vx !== null && box.x - drag.box.x !== 0 ? snapped.vx : null,
                snapped.hy !== null && box.y - drag.box.y !== 0 ? snapped.hy : null);
            return;
        }

        var item = findItem(drag.itemId);
        var origin = drag.origins[drag.itemId];
        if (!item || !origin) { return; }
        var left = origin.x, right = origin.x + origin.w, top = origin.y, bottom = origin.y + origin.h;
        if (drag.handle.indexOf('w') >= 0) { left = Math.min(origin.x + origin.w - MIN_W, origin.x + dx); }
        if (drag.handle.indexOf('e') >= 0) { right = Math.max(origin.x + MIN_W, origin.x + origin.w + dx); }
        if (drag.handle.indexOf('n') >= 0) { top = Math.min(origin.y + origin.h - MIN_H, origin.y + dy); }
        if (drag.handle.indexOf('s') >= 0) { bottom = Math.max(origin.y + MIN_H, origin.y + origin.h + dy); }
        if (state.snap) {
            if (drag.handle.indexOf('w') >= 0) { left = snapToGrid(left); }
            if (drag.handle.indexOf('e') >= 0) { right = snapToGrid(right); }
            if (drag.handle.indexOf('n') >= 0) { top = snapToGrid(top); }
            if (drag.handle.indexOf('s') >= 0) { bottom = snapToGrid(bottom); }
        }
        left = clamp(left, 0, canvas.width - MIN_W);
        top = clamp(top, 0, canvas.height - MIN_H);
        right = clamp(right, left + MIN_W, canvas.width);
        bottom = clamp(bottom, top + MIN_H, canvas.height);
        item.x = left;
        item.y = top;
        item.w = right - left;
        item.h = bottom - top;
        applyItemBox(item);
        hideGuides();
    }

    function onDragEnd() {
        var drag = state.drag;
        state.drag = null;
        window.removeEventListener('pointermove', onDragMove);
        window.removeEventListener('pointerup', onDragEnd);
        window.removeEventListener('pointercancel', onDragEnd);
        document.body.classList.remove('rh-dragging');
        hideGuides();
        if (!drag || !drag.moved) { return; }
        snapshot();
        markDirty();
        renderProps();
    }

    /* ───────── 框选 ───────── */

    function startMarquee(event) {
        var point = pagePoint(event.clientX, event.clientY);
        state.marquee = { startX: point.x, startY: point.y, moved: false };
        els.marquee.style.display = 'block';
        els.marquee.style.left = point.x + 'px';
        els.marquee.style.top = point.y + 'px';
        els.marquee.style.width = '0px';
        els.marquee.style.height = '0px';
        window.addEventListener('pointermove', onMarqueeMove);
        window.addEventListener('pointerup', onMarqueeEnd, { once: true });
    }

    function onMarqueeMove(event) {
        if (!state.marquee) { return; }
        var point = pagePoint(event.clientX, event.clientY);
        var x = Math.min(state.marquee.startX, point.x);
        var y = Math.min(state.marquee.startY, point.y);
        var w = Math.abs(point.x - state.marquee.startX);
        var h = Math.abs(point.y - state.marquee.startY);
        if (w > 2 || h > 2) { state.marquee.moved = true; }
        els.marquee.style.left = x + 'px';
        els.marquee.style.top = y + 'px';
        els.marquee.style.width = w + 'px';
        els.marquee.style.height = h + 'px';
        state.marquee.rect = { x: x, y: y, w: w, h: h };
    }

    function onMarqueeEnd() {
        window.removeEventListener('pointermove', onMarqueeMove);
        var marquee = state.marquee;
        state.marquee = null;
        els.marquee.style.display = 'none';
        if (!marquee || !marquee.moved || !marquee.rect) {
            clearSelection();
            return;
        }
        var rect = marquee.rect;
        var ids = state.spec.components.filter(function (item) {
            return !(item.x > rect.x + rect.w || item.x + item.w < rect.x || item.y > rect.y + rect.h || item.y + item.h < rect.y);
        }).map(function (item) { return item.id; });
        if (!ids.length) { clearSelection(); return; }
        setSelection(ids, ids[ids.length - 1]);
    }

    /* ───────── 画布事件 ───────── */

    function onPagePointerDown(event) {
        closeMenu();
        if (event.button !== 0 && event.pointerType === 'mouse') { return; }
        var handleNode = event.target.closest('.rh-canvas-handle');
        var itemNode = event.target.closest('.rh-canvas-item');
        if (handleNode && itemNode) {
            var resizeItem = findItem(itemNode.getAttribute('data-id'));
            if (!resizeItem) { return; }
            event.preventDefault();
            event.stopPropagation();
            startDrag(resizeItem, 'resize', handleNode.getAttribute('data-dir') || 'se', event);
            return;
        }
        if (itemNode) {
            var id = itemNode.getAttribute('data-id');
            var item = findItem(id);
            if (!item) { return; }
            event.preventDefault();
            event.stopPropagation();
            var additive = event.ctrlKey || event.metaKey || event.shiftKey;
            if (additive) {
                toggleSelection(id);
            } else if (state.selectedIds.indexOf(String(id)) < 0) {
                setSelection([id], id);
            }
            startDrag(item, 'move', null, event);
            return;
        }
        // 空白处：先清掉选中，再准备框选（松手时若没拖动就保持清空）
        if (event.target.closest('[data-rh-items]') || event.target === els.page || event.target === els.gridbg) {
            event.preventDefault();
            startMarquee(event);
        }
    }

    function onStagePointerMove(event) {
        if (!state.spec || state.drag) { return; }
        var point = pagePoint(event.clientX, event.clientY);
        positionCursor(point);
    }

    function onStageScroll() {
        scheduleRulers();
        updateMinimapView();
    }

    /* ───────── 调色板 / 组件库拖放 ───────── */

    function draggedPayload(event) {
        try {
            var raw = event.dataTransfer.getData('text/plain');
            if (!raw) { return null; }
            return JSON.parse(raw);
        } catch (error) {
            return null;
        }
    }

    function onPaletteDragStart(event) {
        var button = event.target.closest('[data-add],[data-add-component]');
        if (!button) { return; }
        var payload;
        if (button.getAttribute('data-add-component')) {
            payload = { source: 'component', id: button.getAttribute('data-add-component') };
        } else {
            payload = {
                source: 'palette',
                kind: button.getAttribute('data-add'),
                chartType: button.getAttribute('data-chart') || ''
            };
        }
        button.classList.add('is-dragging');
        try {
            event.dataTransfer.effectAllowed = 'copy';
            event.dataTransfer.setData('text/plain', JSON.stringify(payload));
        } catch (error) { /* 老浏览器忽略 */ }
        var clear = function () { button.classList.remove('is-dragging'); };
        window.addEventListener('dragend', clear, { once: true });
    }

    function onPageDragOver(event) {
        event.preventDefault();
        try { event.dataTransfer.dropEffect = 'copy'; } catch (error) { /* 忽略 */ }
    }

    function onPageDrop(event) {
        event.preventDefault();
        var payload = draggedPayload(event);
        if (!payload) { return; }
        var point = pagePoint(event.clientX, event.clientY);
        if (payload.source === 'component') {
            var template = state.components.filter(function (item) { return String(item.id) === String(payload.id); })[0];
            if (template) { addComponentFromTemplate(template, point); }
            else { toastSafe('这个组件在库里找不到了，刷新后重试。', true); }
            return;
        }
        addPreset(payload.kind, payload.chartType, point);
    }

    /* ───────── 添加 / 复制 / 删除 ───────── */

    function addPreset(kind, chartType, point) {
        if (!state.spec) { return; }
        var size = TYPE_SIZES[kind] || TYPE_SIZES.text;
        var props = Object.assign({}, DEFAULT_PROPS[kind] || {});
        if (kind === 'chart') { props.chartType = chartType || props.chartType || 'bar'; }
        var w = size[0], h = size[1];
        var x = point ? (point.x - w / 2) : (canvasOf().width - w) / 2;
        var y = point ? (point.y - h / 2) : (canvasOf().height - h) / 2;
        if (state.snap) {
            x = snapToGrid(x);
            y = snapToGrid(y);
        }
        var item = {
            id: nextId(),
            type: kind,
            x: clamp(round(x), 0, Math.max(0, canvasOf().width - w)),
            y: clamp(round(y), 0, Math.max(0, canvasOf().height - h)),
            w: w,
            h: h,
            z: topZ() + 1,
            props: props
        };
        state.spec.components.push(item);
        setSelection([item.id], item.id);
        snapshot();
        markDirty();
        toastSafe('已添加「' + (TYPE_LABELS[kind] || kind) + '」' + (point ? '' : '（画布中央）') + '，可在右侧改属性。');
    }

    function topZ() {
        return state.spec.components.reduce(function (max, item) { return Math.max(max, num(item.z, 1)); }, 0);
    }

    function typeFromComponentType(value) {
        var map = { 0: 'text', 1: 'table', 2: 'chart', 3: 'param', 4: 'image', 5: 'line' };
        return map[Number(value)] || 'text';
    }

    function artistTypeOf(template) {
        return typeFromComponentType(template && template.componentType);
    }

    function componentTypeOf(type) {
        var map = { text: 0, table: 1, chart: 2, param: 3, image: 4, line: 5 };
        return map[type] === undefined ? 0 : map[type];
    }

    function addComponentFromTemplate(template, point) {
        if (!state.spec || !template) { return; }
        // 组合（组件库里多选存下来的）：整组展开成一堆普通组件，画布/预览/导出都当普通组件处理
        if (Number(template.componentType) === COMBO_TYPE) {
            addComboFromTemplate(template, point);
            return;
        }

        var type = artistTypeOf(template);
        var size = TYPE_SIZES[type] || TYPE_SIZES.text;
        var w = clamp(num(template.width, size[0]) || size[0], MIN_W, canvasOf().width);
        var h = clamp(num(template.height, size[1]) || size[1], MIN_H, canvasOf().height);
        var props = parseJsonObject(template.props);
        var x = point ? point.x - w / 2 : (canvasOf().width - w) / 2;
        var y = point ? point.y - h / 2 : (canvasOf().height - h) / 2;
        if (state.snap) {
            x = snapToGrid(x);
            y = snapToGrid(y);
        }
        var item = {
            id: nextId(),
            type: type,
            x: clamp(round(x), 0, Math.max(0, canvasOf().width - w)),
            y: clamp(round(y), 0, Math.max(0, canvasOf().height - h)),
            w: w,
            h: h,
            z: topZ() + 1,
            props: Object.assign({}, DEFAULT_PROPS[type] || {}, props)
        };
        state.spec.components.push(item);
        setSelection([item.id], item.id);
        snapshot();
        markDirty();
        toastSafe('已放入组件「' + (template.name || template.code) + '」，位置和尺寸都能再调。');
    }

    // 组合条目里的子控件 → 画布组件（相对坐标 + 组件原点，保留组内相对布局）
    function addComboFromTemplate(template, point) {
        var root = parseJsonObject(template.props);
        var entries = Array.isArray(root.items) ? root.items : [];
        if (!entries.length) {
            toastSafe('这个组合里没有控件，先在画布上重新保存一次组合。', true);
            return;
        }

        var minX = Infinity;
        var minY = Infinity;
        var maxRight = 0;
        var maxBottom = 0;
        entries.forEach(function (entry) {
            var x = num(entry && entry.x, 0);
            var y = num(entry && entry.y, 0);
            minX = Math.min(minX, x);
            minY = Math.min(minY, y);
            maxRight = Math.max(maxRight, x + num(entry && entry.w, 0));
            maxBottom = Math.max(maxBottom, y + num(entry && entry.h, 0));
        });
        if (!isFinite(minX)) { minX = 0; }
        if (!isFinite(minY)) { minY = 0; }

        var boxW = Math.max(1, maxRight - minX);
        var boxH = Math.max(1, maxBottom - minY);
        var originX = point ? point.x - boxW / 2 : (canvasOf().width - boxW) / 2;
        var originY = point ? point.y - boxH / 2 : (canvasOf().height - boxH) / 2;
        if (state.snap) {
            originX = snapToGrid(originX);
            originY = snapToGrid(originY);
        }
        // 整组不越出画布：贴边收进来，而不是把子控件裁掉
        originX = clamp(round(originX), 0, Math.max(0, canvasOf().width - boxW));
        originY = clamp(round(originY), 0, Math.max(0, canvasOf().height - boxH));

        var baseZ = topZ();
        var created = entries.map(function (entry, index) {
            var type = typeFromComponentType(entry && entry.type);
            var size = TYPE_SIZES[type] || TYPE_SIZES.text;
            var w = clamp(num(entry && entry.w, 0) || size[0], MIN_W, canvasOf().width);
            var h = clamp(num(entry && entry.h, 0) || size[1], MIN_H, canvasOf().height);
            var props = entry && entry.props && typeof entry.props === 'object' && !Array.isArray(entry.props)
                ? entry.props : {};
            var item = {
                id: nextId(),
                type: type,
                x: clamp(originX + round(num(entry && entry.x, 0) - minX), 0, Math.max(0, canvasOf().width - w)),
                y: clamp(originY + round(num(entry && entry.y, 0) - minY), 0, Math.max(0, canvasOf().height - h)),
                w: w,
                h: h,
                z: baseZ + index + 1,
                props: Object.assign({}, DEFAULT_PROPS[type] || {}, props)
            };
            state.spec.components.push(item);
            return item.id;
        });

        setSelection(created, created[created.length - 1]);
        snapshot();
        markDirty();
        toastSafe('已放入组合「' + (template.name || template.code) + '」（' + created.length + ' 个控件），可以继续逐个调整。');
    }

    function duplicateSelected() {
        var items = selectedItems();
        if (!items.length) { toastSafe('先选中要再制的组件。'); return; }
        var base = topZ();
        var created = items.map(function (item, index) {
            var copy = JSON.parse(JSON.stringify(item));
            copy.id = nextId();
            copy.x = clamp(item.x + 16, 0, Math.max(0, canvasOf().width - item.w));
            copy.y = clamp(item.y + 16, 0, Math.max(0, canvasOf().height - item.h));
            copy.z = base + index + 1;
            state.spec.components.push(copy);
            return copy.id;
        });
        setSelection(created, created[created.length - 1]);
        snapshot();
        markDirty();
    }

    function deleteSelected() {
        var items = selectedItems();
        if (!items.length) { return; }
        var ids = items.map(function (item) { return String(item.id); });
        state.spec.components = state.spec.components.filter(function (item) { return ids.indexOf(String(item.id)) < 0; });
        state.selectedIds = [];
        renderAll();
        snapshot();
        markDirty();
        toastSafe('已删除 ' + ids.length + ' 个组件（Ctrl+Z 可撤销）。');
    }

    function nudgeSelected(dx, dy) {
        var items = selectedItems();
        if (!items.length) { return; }
        items.forEach(function (item) {
            item.x = clamp(item.x + dx, 0, Math.max(0, canvasOf().width - item.w));
            item.y = clamp(item.y + dy, 0, Math.max(0, canvasOf().height - item.h));
            applyItemBox(item);
        });
        renderProps();
        scheduleSnapshot();
    }

    /* ───────── 对齐 / 分布 / 层级 ───────── */

    function selectionBox(items) {
        var minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
        items.forEach(function (item) {
            minX = Math.min(minX, item.x);
            minY = Math.min(minY, item.y);
            maxX = Math.max(maxX, item.x + item.w);
            maxY = Math.max(maxY, item.y + item.h);
        });
        return { x: minX, y: minY, w: maxX - minX, h: maxY - minY };
    }

    function alignSelection(mode) {
        var items = selectedItems();
        if (!items.length) { return; }
        var box = items.length > 1 ? selectionBox(items) : { x: 0, y: 0, w: canvasOf().width, h: canvasOf().height };
        items.forEach(function (item) {
            if (mode === 'left') { item.x = box.x; }
            if (mode === 'hcenter') { item.x = box.x + (box.w - item.w) / 2; }
            if (mode === 'right') { item.x = box.x + box.w - item.w; }
            if (mode === 'top') { item.y = box.y; }
            if (mode === 'vcenter') { item.y = box.y + (box.h - item.h) / 2; }
            if (mode === 'bottom') { item.y = box.y + box.h - item.h; }
            item.x = clamp(round(item.x), 0, Math.max(0, canvasOf().width - item.w));
            item.y = clamp(round(item.y), 0, Math.max(0, canvasOf().height - item.h));
        });
        renderStage();
        renderProps();
        snapshot();
        markDirty();
    }

    function distributeSelection(axis) {
        var items = selectedItems();
        if (items.length < 3) { toastSafe('分布需要至少 3 个组件。'); return; }
        var sorted = items.slice().sort(function (a, b) { return axis === 'h' ? a.x - b.x : a.y - b.y; });
        var box = selectionBox(sorted);
        if (axis === 'h') {
            var totalW = sorted.reduce(function (sum, item) { return sum + item.w; }, 0);
            var gap = (box.w - totalW) / (sorted.length - 1);
            var cursor = box.x;
            sorted.forEach(function (item) { item.x = round(cursor); cursor += item.w + gap; });
        } else {
            var totalH = sorted.reduce(function (sum, item) { return sum + item.h; }, 0);
            var gapY = (box.h - totalH) / (sorted.length - 1);
            var cursorY = box.y;
            sorted.forEach(function (item) { item.y = round(cursorY); cursorY += item.h + gapY; });
        }
        renderStage();
        renderProps();
        snapshot();
        markDirty();
    }

    function sameSizeSelection(kind) {
        var items = selectedItems();
        if (items.length < 2) { toastSafe('统一大小需要至少 2 个组件。'); return; }
        var targetW = Math.max.apply(null, items.map(function (item) { return item.w; }));
        var targetH = Math.max.apply(null, items.map(function (item) { return item.h; }));
        items.forEach(function (item) {
            if (kind === 'w' || kind === 'both') { item.w = targetW; }
            if (kind === 'h' || kind === 'both') { item.h = targetH; }
            item.x = clamp(item.x, 0, Math.max(0, canvasOf().width - item.w));
            item.y = clamp(item.y, 0, Math.max(0, canvasOf().height - item.h));
        });
        renderStage();
        renderProps();
        snapshot();
        markDirty();
    }

    function zorderSelection(mode) {
        var items = selectedItems();
        if (!items.length) { return; }
        var all = state.spec.components.slice().sort(compareZ);
        if (mode === 'front') {
            var base = topZ();
            items.forEach(function (item, index) { item.z = base + index + 1; });
        } else if (mode === 'back') {
            var min = all.reduce(function (lowest, item) { return Math.min(lowest, num(item.z, 1)); }, 0);
            items.forEach(function (item, index) { item.z = min - items.length + index; });
        } else if (mode === 'up' || mode === 'down') {
            var step = mode === 'up' ? 1 : -1;
            items.forEach(function (item) { item.z = num(item.z, 1) + step * 1.5; });
            // 归一化，避免层级差越滚越大
            state.spec.components.slice().sort(compareZ).forEach(function (item, index) { item.z = index + 1; });
        }
        renderStage();
        renderLayers();
        renderProps();
        snapshot();
        markDirty();
    }

    /* ───────── 组件库 ───────── */

    // 数据集清单：控件属性里的「数据源」下拉、预览时按编码找 id 都靠它
    async function loadDatasets() {
        try {
            var data = await state.api('/api/SysReportDataset/List', { pageIndex: 1, pageSize: 200, all: false });
            state.datasets = (data && data.datas) || [];
        } catch (error) {
            state.datasets = [];
        }
    }

    async function loadComponents() {
        state.componentLoading = true;
        renderPalette();
        try {
            var data = await state.api('/api/SysReportComponent/List', { pageIndex: 1, pageSize: 200, all: false });
            state.components = (data && data.datas) || [];
        } catch (error) {
            state.components = [];
            toastSafe('组件库加载失败：' + error.message, true);
        } finally {
            state.componentLoading = false;
            renderPalette();
        }
    }

    function suggestComponentCode(item) {
        var base = String((state.report && state.report.code) || 'report').toLowerCase().replace(/[^a-z0-9_]+/g, '_');
        var suffix = item.type;
        if (item.type === 'chart') { suffix += '_' + (item.props.chartType || 'bar'); }
        return (base + '_' + suffix).slice(0, 60);
    }

    function suggestComboCode() {
        var base = String((state.report && state.report.code) || 'report').toLowerCase().replace(/[^a-z0-9_]+/g, '_');
        return (base + '_combo').slice(0, 60);
    }

    function comboBoxOf(items) {
        var minX = Infinity;
        var minY = Infinity;
        var maxRight = 0;
        var maxBottom = 0;
        items.forEach(function (item) {
            var x = num(item.x, 0);
            var y = num(item.y, 0);
            minX = Math.min(minX, x);
            minY = Math.min(minY, y);
            maxRight = Math.max(maxRight, x + num(item.w, 0));
            maxBottom = Math.max(maxBottom, y + num(item.h, 0));
        });
        if (!isFinite(minX)) { minX = 0; }
        if (!isFinite(minY)) { minY = 0; }
        return { x: minX, y: minY, w: Math.max(1, maxRight - minX), h: Math.max(1, maxBottom - minY) };
    }

    // 多选 → 组合的 props：{ items: [{type,x,y,w,h,props}] }，坐标相对组内左上角
    function comboItemsPayload(items) {
        var box = comboBoxOf(items);
        return items.map(function (item) {
            return {
                type: componentTypeOf(item.type),
                x: Math.round(num(item.x, 0) - box.x),
                y: Math.round(num(item.y, 0) - box.y),
                w: Math.round(num(item.w, 0)),
                h: Math.round(num(item.h, 0)),
                props: item.props && typeof item.props === 'object' && !Array.isArray(item.props) ? item.props : {}
            };
        });
    }

    function openSaveComponentDialog(target) {
        var items = Array.isArray(target) ? target.filter(Boolean) : (target ? [target] : []);
        if (!items.length) { toastSafe('先在画布上选中要保存的组件。'); return; }
        if (!window.RH || !window.RH.openModal) { return; }

        var isCombo = items.length > 1;
        var box = comboBoxOf(items);
        var reportName = state.report ? (state.report.name || state.report.code) : '';
        var typeLabel = isCombo
            ? ('组合 · ' + items.length + ' 个控件')
            : (TYPE_LABELS[items[0].type] || items[0].type);
        var defaultName = isCombo
            ? ('组合 · ' + items.length + ' 个控件' + (reportName ? ' · ' + reportName : ''))
            : (typeLabel
                + (items[0].type === 'chart' ? ' · ' + (CHART_LABELS[items[0].props.chartType] || '') : '')
                + (reportName ? ' · ' + reportName : ''));
        var defaultCode = isCombo ? suggestComboCode() : suggestComponentCode(items[0]);
        var boxText = Math.round(isCombo ? box.w : items[0].w) + '×' + Math.round(isCombo ? box.h : items[0].h);
        var hint = isCombo
            ? ('把这 <b>' + items.length + '</b> 个控件按现在的相对布局存成一套组合（整体 ' + boxText + '）。'
                + '放进别的看板时会被拆成原来的控件，位置和属性仍可继续调；'
                + '组件库记住的是布局与属性，数据仍按各控件绑定的数据源实时取。')
            : ('把这块 <b>' + escSafe(typeLabel) + '</b>（' + boxText + '）存进组件库。'
                + '组件库会记住「类型 + 属性 + 尺寸 + 数据源绑定」，拖到别的看板里还能再改；'
                + '数据本身不落库，放回画布后按绑定的数据源实时取数。');

        window.RH.openModal({
            title: isCombo ? '保存为组合' : '保存为组件',
            width: '480px',
            body: '<div class="rh-hint" style="line-height:1.8;margin-bottom:.5rem">' + hint + '</div>'
                + '<label class="rh-field"><span>组件名称</span><input class="rh-input" data-k="name" value="' + escSafe(defaultName) + '" /></label>'
                + '<label class="rh-field"><span>组件编码（唯一，字母数字下划线）</span><input class="rh-input" data-k="code" value="' + escSafe(defaultCode) + '" /></label>'
                + '<label class="rh-field"><span>备注</span><input class="rh-input" data-k="remark" value="" placeholder="可留空" /></label>',
            footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>取消</button>'
                + '<button type="button" class="rh-btn rh-btn-primary" data-ok>保存到组件库</button>',
            onMount: function (root) {
                root.querySelector('[data-ok]').addEventListener('click', async function () {
                    var code = String(root.querySelector('[data-k="code"]').value || '').trim();
                    var name = String(root.querySelector('[data-k="name"]').value || '').trim();
                    var remark = String(root.querySelector('[data-k="remark"]').value || '').trim();
                    if (!/^[A-Za-z0-9_]{2,50}$/.test(code)) { toastSafe('组件编码只能字母数字下划线，2-50 位。', true); return; }
                    if (!name) { toastSafe('组件名称不能为空。', true); return; }
                    try {
                        await state.api('/api/SysReportComponent/Add', {
                            code: code,
                            name: name,
                            componentType: isCombo ? COMBO_TYPE : componentTypeOf(items[0].type),
                            props: JSON.stringify(isCombo ? { items: comboItemsPayload(items) } : items[0].props),
                            width: Math.round(isCombo ? box.w : items[0].w),
                            height: Math.round(isCombo ? box.h : items[0].h),
                            remark: remark,
                            isEnabled: true
                        });
                        window.RH.closeModal();
                        toastSafe('已保存到组件库：' + name + '（' + code + '）');
                        await loadComponents();
                    } catch (error) {
                        // 编码曾被删除时，服务端会把旧行复活并把这次内容写进去，然后仍按「已存在」报错返回。
                        // 这种情况内容其实已经保存，别让用户以为失败又去换个编码。
                        var message = String((error && error.message) || error || '');
                        if (message.indexOf('已按这次提交的内容恢复') >= 0 || message.indexOf('已自动恢复') >= 0) {
                            window.RH.closeModal();
                            toastSafe('该编码曾被删除，已恢复并把这次的内容存进组件库：' + name + '（' + code + '）');
                            await loadComponents();
                            return;
                        }

                        toastSafe('保存组件失败：' + message, true);
                        await loadComponents();
                    }
                });
            }
        });
    }

    /* ───────── 快捷条 / 右键菜单 ───────── */

    function quickbarHtml() {
        return ''
            + '<span class="rh-ds-quickbar-info" data-rh-qb-info></span>'
            + '<span class="rh-ds-sep"></span>'
            + '<button type="button" class="rh-ds-quick" data-qb="align-left">左齐</button>'
            + '<button type="button" class="rh-ds-quick" data-qb="align-hcenter">水平居中</button>'
            + '<button type="button" class="rh-ds-quick" data-qb="align-right">右齐</button>'
            + '<button type="button" class="rh-ds-quick" data-qb="align-top">上齐</button>'
            + '<button type="button" class="rh-ds-quick" data-qb="align-vcenter">垂直居中</button>'
            + '<button type="button" class="rh-ds-quick" data-qb="align-bottom">下齐</button>'
            + '<span class="rh-ds-sep"></span>'
            + '<button type="button" class="rh-ds-quick" data-qb="distribute-h">水平等距</button>'
            + '<button type="button" class="rh-ds-quick" data-qb="distribute-v">垂直等距</button>'
            + '<button type="button" class="rh-ds-quick" data-qb="same-width">同宽</button>'
            + '<button type="button" class="rh-ds-quick" data-qb="same-height">同高</button>'
            + '<span class="rh-ds-sep"></span>'
            + '<button type="button" class="rh-ds-quick" data-qb="front">置顶</button>'
            + '<button type="button" class="rh-ds-quick" data-qb="back">置底</button>'
            + '<button type="button" class="rh-ds-quick" data-qb="duplicate">再制</button>'
            + '<button type="button" class="rh-ds-quick rh-ds-quick-primary" data-qb="save-component" data-qb-savecomp>保存为组件</button>'
            + '<button type="button" class="rh-ds-quick rh-ds-quick-danger" data-qb="delete">删除</button>';
    }

    function menuItem(label, shortcut, command, disabled) {
        return '<button type="button" class="rh-ds-menu-item" data-cmd="' + escSafe(command) + '"' + (disabled ? ' disabled' : '') + '>'
            + '<span>' + escSafe(label) + '</span><em>' + escSafe(shortcut || '') + '</em></button>';
    }

    function menuHtml(count) {
        var single = count === 1;
        var multi = count > 1;
        var html = '<div class="rh-ds-menu-title">' + (count ? ('已选中 ' + count + ' 个组件') : '画布') + '</div>';
        if (count) {
            html += menuItem(multi ? '保存为组合…' : '保存为组件…', '', 'save-component');
            html += '<div class="rh-ds-menu-sep"></div>';
            html += menuItem('再制', 'Ctrl+D', 'duplicate');
            html += menuItem('删除', 'Del', 'delete');
            html += '<div class="rh-ds-menu-sep"></div>';
            html += menuItem('左对齐', '', 'align-left');
            html += menuItem('水平居中', '', 'align-hcenter');
            html += menuItem('右对齐', '', 'align-right');
            html += menuItem('顶对齐', '', 'align-top');
            html += menuItem('垂直居中', '', 'align-vcenter');
            html += menuItem('底对齐', '', 'align-bottom');
            if (multi) {
                html += menuItem('水平等距分布', '', 'distribute-h');
                html += menuItem('垂直等距分布', '', 'distribute-v');
                html += menuItem('统一同宽', '', 'same-width');
                html += menuItem('统一同高', '', 'same-height');
            }
            html += '<div class="rh-ds-menu-sep"></div>';
            html += menuItem('置于顶层', ']', 'front');
            html += menuItem('置于底层', '[', 'back');
            html += menuItem('复制', 'Ctrl+C', 'copy');
        }
        html += menuItem('粘贴', 'Ctrl+V', 'paste', !state.clipboard.length);
        html += menuItem(count ? '全选' : '全选', 'Ctrl+A', 'select-all');
        html += '<div class="rh-ds-menu-sep"></div>';
        html += menuItem(state.grid ? '隐藏网格' : '显示网格', 'G', 'toggle-grid');
        html += menuItem(state.snap ? '关闭吸附' : '开启吸附', 'S', 'toggle-snap');
        html += '<div class="rh-ds-menu-sep"></div>';
        html += menuItem('画布设置…', '', 'canvas-settings');
        html += menuItem('预览数据', '', 'preview');
        return html;
    }

    function openMenu(clientX, clientY) {
        var count = state.selectedIds.length;
        els.menu.innerHTML = menuHtml(count);
        els.menu.classList.add('is-on');
        els.menu.style.left = '0px';
        els.menu.style.top = '0px';
        var rect = els.menu.getBoundingClientRect();
        var left = Math.min(clientX, window.innerWidth - rect.width - 8);
        var top = Math.min(clientY, window.innerHeight - rect.height - 8);
        els.menu.style.left = Math.max(8, left) + 'px';
        els.menu.style.top = Math.max(8, top) + 'px';
    }

    function closeMenu() {
        if (els && els.menu) { els.menu.classList.remove('is-on'); }
    }

    function onContextMenu(event) {
        if (!state.spec) { return; }
        event.preventDefault();
        var node = event.target.closest('.rh-canvas-item');
        if (node) {
            var id = node.getAttribute('data-id');
            if (state.selectedIds.indexOf(String(id)) < 0) { setSelection([id], id); }
        }
        // 右键空白不清选中：空选时菜单里也能粘贴/全选
        openMenu(event.clientX, event.clientY);
    }

    /* ───────── 命令表 ───────── */

    function copySelection() {
        var items = selectedItems();
        if (!items.length) { toastSafe('先选中要复制的组件。'); return; }
        state.clipboard = items.map(function (item) { return JSON.parse(JSON.stringify(item)); });
        toastSafe('已复制 ' + items.length + ' 个组件。');
    }

    function pasteClipboard() {
        if (!state.clipboard.length) { toastSafe('剪贴板是空的。'); return; }
        var base = topZ();
        var created = state.clipboard.map(function (source, index) {
            var copy = JSON.parse(JSON.stringify(source));
            copy.id = nextId();
            copy.x = clamp(source.x + 16, 0, Math.max(0, canvasOf().width - source.w));
            copy.y = clamp(source.y + 16, 0, Math.max(0, canvasOf().height - source.h));
            copy.z = base + index + 1;
            state.spec.components.push(copy);
            return copy.id;
        });
        setSelection(created, created[created.length - 1]);
        snapshot();
        markDirty();
    }

    function selectAll() {
        if (!state.spec || !state.spec.components.length) { return; }
        var ids = state.spec.components.map(function (item) { return item.id; });
        setSelection(ids, ids[ids.length - 1]);
    }

    function toggleFlag(which) {
        if (which === 'grid') {
            state.grid = !state.grid;
            writeFlag(GRID_FLAG, state.grid);
            applyCanvas();
        } else {
            state.snap = !state.snap;
            writeFlag(SNAP_FLAG, state.snap);
            applyCanvas();
        }
        syncHead();
    }

    function runCommand(name) {
        switch (name) {
            case 'save-component': {
                var picked = selectedItems();
                if (!picked.length) { toastSafe('先在画布上选中要保存的组件。'); return; }
                openSaveComponentDialog(picked);
                return;
            }
            case 'duplicate': duplicateSelected(); return;
            case 'delete': deleteSelected(); return;
            case 'copy': copySelection(); return;
            case 'paste': pasteClipboard(); return;
            case 'select-all': selectAll(); return;
            case 'align-left': alignSelection('left'); return;
            case 'align-hcenter': alignSelection('hcenter'); return;
            case 'align-right': alignSelection('right'); return;
            case 'align-top': alignSelection('top'); return;
            case 'align-vcenter': alignSelection('vcenter'); return;
            case 'align-bottom': alignSelection('bottom'); return;
            case 'distribute-h': distributeSelection('h'); return;
            case 'distribute-v': distributeSelection('v'); return;
            case 'same-width': sameSizeSelection('w'); return;
            case 'same-height': sameSizeSelection('h'); return;
            case 'front': zorderSelection('front'); return;
            case 'back': zorderSelection('back'); return;
            case 'toggle-grid': toggleFlag('grid'); return;
            case 'toggle-snap': toggleFlag('snap'); return;
            case 'canvas-settings': openCanvasSettings(); return;
            case 'preview': preview(); return;
            default: return;
        }
    }

    /* ───────── 缩放 ───────── */

    var STAGE_PAD_X = 34;   // .rh-ds-stage 左右内边距（16+16）+ 2px 余量
    var STAGE_PAD_Y = 32;   // 上下内边距（designer.css 里 .7rem + 1.1rem ≈ 11.2+17.6）+ 余量

    function setZoom(value) {
        // 向下取到 3 位小数：取整（round）会把 82.8% 抬成 83%，正好比可用宽度多几像素，
        // 于是第一次「适应宽度」反而长出横向滚动条，得点第二次（滚动条吃掉 15px 才不再溢出）。
        state.zoom = clamp(Math.floor(value * 1000) / 1000, 0.2, 2);
        applyCanvas();
        syncHead();
        scheduleRulers();
        updateMinimapView();
    }

    function zoomAction(action) {
        if (action === 'in') { setZoom((state.zoom || 1) + 0.1); return; }
        if (action === 'out') { setZoom((state.zoom || 1) - 0.1); return; }
        if (action === 'fit') { applyFit('width'); return; }
        if (action === 'page') { applyFit('page'); }
    }

    // 适应宽度/整页：先按当前视口算一版，再量一次滚动尺寸；仍溢出（滚动条占位、取整误差）
    // 就再收一档重来，最多三轮 —— 保证一次点击后横向滚动条消失。
    function applyFit(kind) {
        var canvas = canvasOf();
        for (var round = 0; round < 3; round += 1) {
            var availW = (els.stage.clientWidth || 900) - STAGE_PAD_X;
            var availH = (els.stage.clientHeight || 600) - STAGE_PAD_Y;
            var wRatio = availW / canvas.width;
            var target = kind === 'page' ? Math.min(wRatio, (availH || 0) / canvas.height) : wRatio;
            setZoom(target);
            if (els.stage.scrollWidth <= els.stage.clientWidth + 1) { return; }
            setZoom((state.zoom || 1) - 0.01);
            if (els.stage.scrollWidth <= els.stage.clientWidth + 1) { return; }
        }
    }

    /* ───────── 工具栏动作 ───────── */

    async function save() {
        if (state.saving || !state.spec) { return; }
        if (state.studio) {
            toastSafe('组件工作室不保存看板：调好后点「保存为组件 / 保存为组合」，画布内容就存进组件库了。');
            return;
        }
        var layout = Number(state.report && state.report.layoutMode);
        var targetLayout = 1;
        if (layout !== 1) {
            var choice = await chooseLayout(layout);
            if (choice === null) { return; }
            targetLayout = choice;
        }
        state.saving = true;
        syncHead();
        try {
            var canvasDef = serializeSpec();
            // 背景跟画布一起存：报表的 backgroundDef 列（表格报表也用它，所以不塞进 canvasDef）
            var backgroundDef = serializeBg();
            var payload = Object.assign({}, state.report, {
                layoutMode: targetLayout,
                canvasDef: canvasDef,
                backgroundDef: backgroundDef
            });
            await state.api('/api/SysReport/Upd', payload);
            state.report.layoutMode = targetLayout;
            state.report.canvasDef = canvasDef;
            state.report.backgroundDef = backgroundDef;
            state.dirty = false;
            state.autoLayout = false;
            snapshot();
            toastSafe(targetLayout === 1 ? '画布已保存（运行页按画布渲染）。' : '画布内容已保存，运行页布局保持原样。');
        } catch (error) {
            toastSafe('保存失败：' + error.message, true);
        } finally {
            state.saving = false;
            syncHead();
        }
    }

    // 返回 1 = 改成画布布局；返回原布局号 = 只存 canvasDef；null = 取消
    function chooseLayout(layout) {
        return new Promise(function (resolve) {
            var decided = false;
            if (!window.RH || !window.RH.openModal) {
                resolve(window.confirm('这张报表当前运行页布局是「' + (LAYOUT_NAMES[layout] || layout) + '」，保存后改成画布布局？\n确定=改成画布，取消=只保存画布内容') ? 1 : layout);
                return;
            }
            var mask = window.RH.openModal({
                title: '保存画布',
                width: '460px',
                body: '<div class="rh-hint" style="line-height:1.8">这张报表当前的运行页布局是 <b>' + escSafe(LAYOUT_NAMES[layout] || layout)
                    + '</b>。保存画布有两种方式：</div>'
                    + '<label class="rh-check" style="margin-top:.6rem"><input type="radio" name="rh-layout" value="1" checked /> 改成画布布局（运行页按画布渲染）</label>'
                    + '<label class="rh-check"><input type="radio" name="rh-layout" value="' + layout + '" /> 只保存画布内容，运行页保持「' + escSafe(LAYOUT_NAMES[layout] || layout) + '」</label>',
                footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>取消</button>'
                    + '<button type="button" class="rh-btn rh-btn-primary" data-ok>保存</button>',
                onMount: function (root) {
                    root.querySelector('[data-ok]').addEventListener('click', function () {
                        var picked = root.querySelector('[name="rh-layout"]:checked');
                        decided = true;
                        window.RH.closeModal();
                        resolve(picked ? Number(picked.value) : 2);
                    });
                }
            });
            var timer = window.setInterval(function () {
                if (!document.body.contains(mask)) {
                    window.clearInterval(timer);
                    if (!decided) { decided = true; resolve(null); }
                }
            }, 150);
        });
    }

    function canvasPresetOf(width, height) {
        var hit = '';
        CANVAS_PRESETS.forEach(function (preset) {
            if (!hit && preset.width === width && preset.height === height) { hit = preset.width + 'x' + preset.height; }
        });
        return hit;
    }

    function openCanvasSettings() {
        if (!state.spec || !window.RH || !window.RH.openModal) { return; }
        var canvas = state.spec.canvas;
        var presetOptions = '<option value="">自定义</option>' + CANVAS_PRESETS.map(function (preset) {
            var value = preset.width + 'x' + preset.height;
            return '<option value="' + value + '">' + escSafe(preset.label) + '</option>';
        }).join('');
        var draftBg = Object.assign({}, state.bg || DEFAULT_BG);
        var applied = false;
        var bgPreviewEl = null;

        function refreshBgPreview() {
            if (!bgPreviewEl) { return; }
            bgPreviewEl.className = 'rh-ds-bgpreview'
                + (draftBg.mode === 'default' ? ' is-default' : (draftBg.mode === 'image' ? ' is-image' : ' is-none'));
            bgPreviewEl.setAttribute('style', backgroundCss(draftBg));
        }

        // 背景区（组件工作室没有报表可存，不显示）
        var bgSection = state.studio ? '' : (
            '<div class="rh-ds-bgset">'
            + '<div class="rh-ds-bgset-title">背景<span class="rh-form-hint">默认是「浅色渐变 + 细网格」；换成自己的图时，上一张会被删掉</span></div>'
            + '<div class="rh-ds-bgpreview is-default" data-bg-preview></div>'
            + '<label class="rh-check"><input type="radio" name="bgmode" value="default"' + (draftBg.mode === 'default' ? ' checked' : '') + ' /> 默认背景（浅色渐变 + 细网格）</label>'
            + '<label class="rh-check"><input type="radio" name="bgmode" value="image"' + (draftBg.mode === 'image' ? ' checked' : '') + ' /> 自定义图片</label>'
            + '<label class="rh-check"><input type="radio" name="bgmode" value="none"' + (draftBg.mode === 'none' ? ' checked' : '') + ' /> 无背景（透明）</label>'
            + '<div class="rh-ds-bgrow">'
            + '<input type="file" accept="image/png,image/jpeg,image/webp,image/gif,image/bmp" data-bg-file hidden />'
            + '<button type="button" class="rh-btn rh-btn-sm" data-bg-pick>上传图片…</button>'
            + '<button type="button" class="rh-btn rh-btn-sm" data-bg-reset>恢复默认背景</button>'
            + '</div>'
            + '<label class="rh-form-row"><span class="rh-form-label">填充</span><span class="rh-form-control"><select class="rh-input" name="bgfit">'
            + Object.keys(BG_FITS).map(function (key) {
                return '<option value="' + key + '"' + (draftBg.fit === key ? ' selected' : '') + '>' + escSafe(BG_FITS[key]) + '</option>';
            }).join('')
            + '</select></span></label>'
            + '<p class="rh-form-hint" data-bg-hint></p>'
            + '</div>'
        );

        var modal = window.RH.openModal({
            title: '画布设置',
            width: '520px',
            body: '<div class="rh-form">'
                + '<label class="rh-form-row"><span class="rh-form-label">预设尺寸</span><span class="rh-form-control"><select class="rh-input" name="cp">' + presetOptions + '</select><span class="rh-form-hint">选一档常见分辨率会自动填好宽高，也可以直接改下面的数值</span></span></label>'
                + '<label class="rh-form-row"><span class="rh-form-label">宽度</span><span class="rh-form-control"><input class="rh-input" type="number" min="200" max="8000" name="cw" value="' + canvas.width + '" /></span></label>'
                + '<label class="rh-form-row"><span class="rh-form-label">高度</span><span class="rh-form-control"><input class="rh-input" type="number" min="200" max="8000" name="ch" value="' + canvas.height + '" /></span></label>'
                + '<label class="rh-form-row"><span class="rh-form-label">网格</span><span class="rh-form-control"><input class="rh-input" type="number" min="2" max="40" name="cg" value="' + canvas.grid + '" /><span class="rh-form-hint">拖动/缩放按网格吸附，8 或 10 比较好用</span></span></label>'
                + bgSection
                + '</div>',
            footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>取消</button>'
                + '<button type="button" class="rh-btn rh-btn-primary" data-ok>应用</button>',
            onMount: function (root) {
                var presetEl = root.querySelector('[name="cp"]');
                var widthEl = root.querySelector('[name="cw"]');
                var heightEl = root.querySelector('[name="ch"]');
                presetEl.value = canvasPresetOf(num(canvas.width, DEFAULT_CANVAS.width), num(canvas.height, DEFAULT_CANVAS.height));
                presetEl.addEventListener('change', function () {
                    var picked = String(presetEl.value || '');
                    if (!picked) { return; }
                    var parts = picked.split('x');
                    widthEl.value = parts[0];
                    heightEl.value = parts[1];
                });
                widthEl.addEventListener('input', function () { presetEl.value = canvasPresetOf(num(widthEl.value, 0), num(heightEl.value, 0)); });
                heightEl.addEventListener('input', function () { presetEl.value = canvasPresetOf(num(widthEl.value, 0), num(heightEl.value, 0)); });

                if (!state.studio) {
                    bgPreviewEl = root.querySelector('[data-bg-preview]');
                    refreshBgPreview();
                    var hintEl = root.querySelector('[data-bg-hint]');
                    var pickBtn = root.querySelector('[data-bg-pick]');
                    var fileEl = root.querySelector('[data-bg-file]');
                    var fitEl = root.querySelector('[name="bgfit"]');
                    var syncModeRadios = function () {
                        Array.prototype.forEach.call(root.querySelectorAll('[name="bgmode"]'), function (radio) {
                            radio.checked = radio.value === draftBg.mode;
                        });
                    };
                    Array.prototype.forEach.call(root.querySelectorAll('[name="bgmode"]'), function (radio) {
                        radio.addEventListener('change', function () {
                            if (!radio.checked) { return; }
                            draftBg.mode = radio.value;
                            if (draftBg.mode === 'image' && !draftBg.url) {
                                hintEl.textContent = '还没有图片，先点「上传图片…」。';
                            }
                            refreshBgPreview();
                        });
                    });
                    fitEl.addEventListener('change', function () {
                        draftBg.fit = String(fitEl.value || 'cover');
                        refreshBgPreview();
                    });
                    pickBtn.addEventListener('click', function () { fileEl.click(); });
                    fileEl.addEventListener('change', async function () {
                        var file = fileEl.files && fileEl.files[0];
                        fileEl.value = '';
                        if (!file) { return; }
                        if (typeof state.upload !== 'function') {
                            hintEl.textContent = '当前页面不支持上传（请从报表工作台点「设计」进入）。';
                            return;
                        }
                        pickBtn.disabled = true;
                        hintEl.textContent = '上传中…';
                        try {
                            var saved = await state.upload(file, 0);
                            var url = saved && (saved.url || saved.Url);
                            var id = saved && (saved.id || saved.Id);
                            if (!url) { throw new Error('服务端没有返回图片地址'); }
                            // 本次弹窗里刚传过一张又没应用 → 先把那张删掉，避免反复重传出垃圾文件
                            if (draftBg.fileId && draftBg.fileId !== num((state.bg || DEFAULT_BG).fileId, 0)
                                && typeof state.deleteBgFile === 'function') {
                                state.deleteBgFile(draftBg.fileId);
                            }
                            draftBg.url = url;
                            draftBg.fileId = num(id, 0);
                            draftBg.mode = 'image';
                            syncModeRadios();
                            hintEl.textContent = '已上传（点「应用」后用上；换图会自动删掉上一张）。';
                            refreshBgPreview();
                        } catch (error) {
                            hintEl.textContent = '上传失败：' + error.message;
                        } finally {
                            pickBtn.disabled = false;
                        }
                    });
                    root.querySelector('[data-bg-reset]').addEventListener('click', function () {
                        draftBg.mode = 'default';
                        draftBg.url = '';
                        // fileId 先留着：真正删旧图放在「应用」里做，取消弹窗不能把正在用的图删掉
                        syncModeRadios();
                        hintEl.textContent = '已恢复默认背景（点「应用」生效，保存画布后那张图会被删掉）。';
                        refreshBgPreview();
                    });
                }

                root.querySelector('[data-ok]').addEventListener('click', function () {
                    var w = clamp(Math.round(num(widthEl.value, DEFAULT_CANVAS.width)), 200, 8000);
                    var h = clamp(Math.round(num(heightEl.value, DEFAULT_CANVAS.height)), 200, 8000);
                    var g = clamp(num(root.querySelector('[name="cg"]').value, 8), 2, 40);
                    state.spec.canvas.width = w;
                    state.spec.canvas.height = h;
                    state.spec.canvas.grid = g;
                    state.spec.components.forEach(function (item) {
                        item.w = Math.min(item.w, w);
                        item.h = Math.min(item.h, h);
                        item.x = clamp(item.x, 0, Math.max(0, w - item.w));
                        item.y = clamp(item.y, 0, Math.max(0, h - item.h));
                    });
                    if (!state.studio) {
                        var previousFileId = num((state.bg || DEFAULT_BG).fileId, 0);
                        var nextBg = Object.assign({}, draftBg);
                        if (nextBg.mode === 'default' || nextBg.mode === 'none') {
                            nextBg.url = '';
                        }
                        state.bg = nextBg;
                        applied = true;
                        // 换图/重置：旧的那张在这时删（只删 report-bg 业务类型，服务端会再校验一次）
                        if (previousFileId && previousFileId !== num(nextBg.fileId, 0)
                            && typeof state.deleteBgFile === 'function') {
                            state.deleteBgFile(previousFileId);
                        }
                        applyBackground();
                    }
                    snapshot();
                    markDirty();
                    window.RH.closeModal();
                    renderAll();
                });
            }
        });

        // 取消/Esc 关掉弹窗：把本次刚上传、还没应用的那张图删掉
        var timer = window.setInterval(function () {
            if (document.body.contains(modal)) { return; }
            window.clearInterval(timer);
            if (applied || !state) { return; }
            if (draftBg.fileId && draftBg.fileId !== num((state.bg || DEFAULT_BG).fileId, 0)
                && typeof state.deleteBgFile === 'function') {
                state.deleteBgFile(draftBg.fileId);
            }
        }, 250);

        return modal;
    }

    function exportJson() {
        if (!state.spec) { return; }
        var blob = new Blob([JSON.stringify(state.spec, null, 2)], { type: 'application/json' });
        var link = document.createElement('a');
        link.href = URL.createObjectURL(blob);
        link.download = (state.code || 'report') + '.canvas.json';
        document.body.appendChild(link);
        link.click();
        window.setTimeout(function () { URL.revokeObjectURL(link.href); link.remove(); }, 1000);
        toastSafe('画布布局已导出。');
    }

    function importJson() {
        if (!window.RH || !window.RH.openModal) { return; }
        return window.RH.openModal({
            title: '导入画布布局',
            width: '620px',
            body: '<div class="rh-hint" style="margin-bottom:.4rem">粘贴或选择之前导出的 JSON（{"canvas":…,"components":[…]}）。导入后点「保存画布」才会写到服务端。</div>'
                + '<input class="rh-input" type="file" accept=".json,application/json" data-file style="margin-bottom:.5rem" />'
                + '<textarea class="rh-input" rows="10" data-text placeholder="在这里粘贴 JSON"></textarea>',
            footer: '<button type="button" class="rh-btn rh-btn-ghost" data-modal-close>取消</button>'
                + '<button type="button" class="rh-btn rh-btn-primary" data-ok>导入</button>',
            onMount: function (root) {
                var textArea = root.querySelector('[data-text]');
                root.querySelector('[data-file]').addEventListener('change', function (event) {
                    var file = event.target.files && event.target.files[0];
                    if (!file) { return; }
                    var reader = new FileReader();
                    reader.onload = function () { textArea.value = String(reader.result || ''); };
                    reader.readAsText(file);
                });
                root.querySelector('[data-ok]').addEventListener('click', function () {
                    var raw = String(textArea.value || '').trim();
                    if (!raw) { toastSafe('请先选择文件或粘贴 JSON。', true); return; }
                    var spec = parseSpec(raw);
                    if (!spec) { toastSafe('JSON 解析失败：需要包含 canvas 与 components 数组。', true); return; }
                    state.spec = spec;
                    state.selectedIds = spec.components.length ? [spec.components[0].id] : [];
                    snapshot();
                    markDirty();
                    window.RH.closeModal();
                    renderAll();
                    toastSafe('已导入 ' + spec.components.length + ' 个组件，记得保存。');
                });
            }
        });
    }

    // 预览：每个控件按自己绑定的数据源取数（没绑定的用报表自身的数据集）。
    // 结果按数据源编码缓存在 state.previews，画布渲染时按 data-source 各取各的 ——
    // 一块看板里「柱状图来自 A 数据集、表格来自 B 数据集」才画得出来。
    async function preview() {
        // 组件工作室没有绑报表：没有数据可取，直接看「按当前属性渲染」的排版
        if (state.studio) {
            openPreviewOverlay();
            return;
        }
        if (!state.report) { return; }
        var wanted = {};
        (state.spec.components || []).forEach(function (item) {
            if (item.type === 'table' || item.type === 'chart') { wanted[datasetKeyOf(item)] = true; }
        });
        var keys = Object.keys(wanted);
        if (!keys.length) { keys = ['']; }
        var failures = [];
        state.previews = {};

        for (var i = 0; i < keys.length; i += 1) {
            var code = keys[i];
            try {
                if (!code) {
                    var result = await state.api('/api/SysReport/RunByCode', {
                        code: state.report.code, all: false, pageIndex: 1, pageSize: 200
                    });
                    var own = normalizeRun(result);
                    if (!own) { throw new Error((result && result.message) || '数据没有跑出来'); }
                    state.previews[''] = own;
                    continue;
                }
                var dataset = (state.datasets || []).filter(function (row) { return String(row.code) === code; })[0];
                if (!dataset) { throw new Error('找不到编码为「' + code + '」的数据集'); }
                var run = await state.api('/api/SysReportDataset/Test', {
                    datasetId: dataset.id, all: false, pageIndex: 1, pageSize: 200, params: {}
                });
                var data = normalizeRun(run);
                if (!data) { throw new Error((run && run.message) || '数据集没有跑出来'); }
                state.previews[code] = data;
            } catch (error) {
                failures.push((code ? datasetLabel(code) : '报表数据集') + '：' + error.message);
            }
        }

        renderStage();
        syncHead();
        openPreviewOverlay();
        if (failures.length) {
            toastSafe('预览失败：' + failures.join('；'), true);
            return;
        }
        var parts = Object.keys(state.previews).map(function (key) {
            return (key ? datasetLabel(key) : '报表数据集') + ' ' + state.previews[key].total + ' 行';
        });
        toastSafe('预览：' + (parts.join('；') || '没有数据'));
    }

    /* ───────── 全屏预览覆盖层 ─────────
       用户要的「预览」是「运行页长什么样」：按真实数据、100% 比例、所见即所得，Esc 退出。
       设计器里的画布是缩放过的（fit/zoom），所以另起一层固定 1:1 的 DOM，不参与选中/拖动/吸附。 */

    function openPreviewOverlay() {
        closePreviewOverlay();
        if (!state || !state.spec) { return; }
        var canvas = canvasOf();
        var bg = state.bg || DEFAULT_BG;
        var list = (state.spec.components || []).slice().sort(compareZ);
        var mask = document.createElement('div');
        mask.className = 'rh-pv-mask';
        mask.setAttribute('data-rh-preview-mask', '1');
        mask.innerHTML = ''
            + '<div class="rh-pv-head">'
            + '  <b class="rh-pv-title">' + escSafe((state.report && state.report.name) || '画布预览') + '</b>'
            + '  <span class="rh-pv-meta">' + canvas.width + '×' + canvas.height + ' · 100%'
            + (Object.keys(state.previews || {}).length ? ' · 真实数据' : '') + '</span>'
            + '  <span class="rh-pv-spacer"></span>'
            + '  <button type="button" class="rh-btn rh-btn-sm" data-rh-pv-close>退出预览（Esc）</button>'
            + '</div>'
            + '<div class="rh-pv-scroll">'
            + '  <div class="rh-pv-page' + (bg.mode === 'default' ? ' is-default' : '') + '" style="width:' + canvas.width + 'px;height:' + canvas.height + 'px;' + backgroundCss(bg) + '">'
            + list.map(function (item) {
                return '<div class="rh-pv-item" style="left:' + round(item.x) + 'px;top:' + round(item.y) + 'px;'
                    + 'width:' + round(item.w) + 'px;height:' + round(item.h) + 'px;z-index:' + num(item.z, 1) + '">'
                    + contentHtml(item) + '</div>';
            }).join('')
            + '  </div>'
            + '</div>'
            + '<div class="rh-pv-hint">这是运行页的实际样子（1:1）；关掉预览后继续改，改完点「保存画布」。</div>';
        document.body.appendChild(mask);
        mask.querySelector('[data-rh-pv-close]').addEventListener('click', closePreviewOverlay);
        mask.addEventListener('pointerdown', function (event) {
            if (event.target === mask) { closePreviewOverlay(); }
        });
        previewOverlay = mask;
        document.body.classList.add('rh-pv-open');
    }

    function closePreviewOverlay() {
        if (previewOverlay && previewOverlay.parentNode) {
            previewOverlay.parentNode.removeChild(previewOverlay);
        }
        previewOverlay = null;
        document.body.classList.remove('rh-pv-open');
    }

    /* ───────── 事件委托 ───────── */

    function onRootClick(event) {
        var toolbar = event.target.closest('[data-rh-undo],[data-rh-redo],[data-rh-grid],[data-rh-snap],[data-rh-zoom],[data-rh-canvas],[data-rh-export],[data-rh-import],[data-rh-preview],[data-rh-save],[data-rh-back],[data-rh-savecomp]');
        if (toolbar) {
            handleToolbarClick(toolbar);
            return;
        }
        var quick = event.target.closest('[data-qb]');
        if (quick) {
            runCommand(quick.getAttribute('data-qb'));
            return;
        }
        var cmd = event.target.closest('[data-cmd]');
        if (cmd) {
            closeMenu();
            runCommand(cmd.getAttribute('data-cmd'));
            return;
        }
        var addButton = event.target.closest('[data-add],[data-add-component]');
        if (addButton) {
            if (addButton.getAttribute('data-add-component')) {
                var template = state.components.filter(function (item) { return String(item.id) === String(addButton.getAttribute('data-add-component')); })[0];
                if (template) { addComponentFromTemplate(template); }
                return;
            }
            addPreset(addButton.getAttribute('data-add'), addButton.getAttribute('data-chart') || '');
            return;
        }
        var layerNode = event.target.closest('[data-layer]');
        if (layerNode) {
            var layerId = layerNode.getAttribute('data-layer');
            var opButton = event.target.closest('[data-op]');
            if (opButton) {
                var layerItem = findItem(layerId);
                if (!layerItem) { return; }
                var op = opButton.getAttribute('data-op');
                if (op === 'del') {
                    setSelection([layerId], layerId);
                    deleteSelected();
                    return;
                }
                setSelection([layerId], layerId);
                zorderSelection(op === 'up' ? 'up' : 'down');
                return;
            }
            setSelection([layerId], layerId);
            return;
        }
        var opTarget = event.target.closest('[data-op]');
        if (opTarget) {
            var action = opTarget.getAttribute('data-op');
            if (action === 'save-component') { runCommand('save-component'); return; }
            if (action === 'dup') { duplicateSelected(); return; }
            if (action === 'del') { deleteSelected(); return; }
            if (action === 'front') { zorderSelection('front'); return; }
            if (action === 'back') { zorderSelection('back'); return; }
            if (action === 'up' || action === 'down') { zorderSelection(action); return; }
            return;
        }
        var alignTarget = event.target.closest('[data-align]');
        if (alignTarget) {
            alignSelection(alignTarget.getAttribute('data-align'));
        }
    }

    function handleToolbarClick(node) {
        if (node.hasAttribute('data-rh-undo')) { undo(); return; }
        if (node.hasAttribute('data-rh-redo')) { redo(); return; }
        if (node.hasAttribute('data-rh-grid')) { toggleFlag('grid'); return; }
        if (node.hasAttribute('data-rh-snap')) { toggleFlag('snap'); return; }
        if (node.hasAttribute('data-rh-zoom')) { zoomAction(node.getAttribute('data-rh-zoom')); return; }
        if (node.hasAttribute('data-rh-canvas')) { openCanvasSettings(); return; }
        if (node.hasAttribute('data-rh-export')) { exportJson(); return; }
        if (node.hasAttribute('data-rh-import')) { importJson(); return; }
        if (node.hasAttribute('data-rh-preview')) { preview(); return; }
        if (node.hasAttribute('data-rh-savecomp')) { runCommand('save-component'); return; }
        if (node.hasAttribute('data-rh-save')) { save(); return; }
        if (node.hasAttribute('data-rh-back')) { leave(); return; }
    }

    function onRootChange(event) {
        var node = event.target.closest('[data-prop]');
        if (!node) { return; }
        var item = primaryItem();
        if (!item) { return; }
        var key = node.getAttribute('data-prop');
        var canvas = canvasOf();
        if (key === 'p.bold') {
            item.props.bold = !!node.checked;
        } else if (key.indexOf('p.') === 0) {
            var prop = key.slice(2);
            var raw = node.type === 'number' ? num(node.value, 0) : String(node.value);
            item.props[prop] = raw;
            // 换数据源后旧字段名多半不存在，清掉重新选（下拉里才有新数据集的列）
            if (prop === 'datasetCode') {
                item.props.labelField = '';
                item.props.valueField = '';
                delete state.previews[String(raw || '')];
            }
        } else {
            var value = num(node.value, 0);
            if (key === 'x') { item.x = clamp(round(value), 0, Math.max(0, canvas.width - item.w)); }
            if (key === 'y') { item.y = clamp(round(value), 0, Math.max(0, canvas.height - item.h)); }
            if (key === 'w') { item.w = clamp(round(value), MIN_W, canvas.width - item.x); }
            if (key === 'h') { item.h = clamp(round(value), MIN_H, canvas.height - item.y); }
            if (key === 'z') { item.z = Math.max(1, Math.round(value)); }
        }
        renderStage();
        if (key.indexOf('p.') === 0) { renderLayers(); }
        if (key === 'p.datasetCode') { renderProps(); }
        snapshot();
        markDirty();
    }

    function onWindowKeyDown(event) {
        if (!state || !state.spec) { return; }
        var target = event.target;
        var typing = target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT' || target.isContentEditable);
        var mod = event.ctrlKey || event.metaKey;

        if (mod && (event.key === 'z' || event.key === 'Z')) {
            event.preventDefault();
            if (event.shiftKey) { redo(); } else { undo(); }
            return;
        }
        if (mod && (event.key === 'y' || event.key === 'Y')) { event.preventDefault(); redo(); return; }
        if (typing) { return; }

        if (mod && (event.key === 'a' || event.key === 'A')) { event.preventDefault(); selectAll(); return; }
        if (mod && (event.key === 'd' || event.key === 'D')) { event.preventDefault(); duplicateSelected(); return; }
        if (mod && (event.key === 'c' || event.key === 'C')) { event.preventDefault(); copySelection(); return; }
        if (mod && (event.key === 'v' || event.key === 'V')) { event.preventDefault(); pasteClipboard(); return; }
        if (mod && (event.key === 's' || event.key === 'S')) { event.preventDefault(); save(); return; }
        if (mod && (event.key === '=' || event.key === '+')) { event.preventDefault(); zoomAction('in'); return; }
        if (mod && event.key === '-') { event.preventDefault(); zoomAction('out'); return; }
        if (mod) { return; }

        if (event.key === 'Delete' || event.key === 'Backspace') { event.preventDefault(); deleteSelected(); return; }
        if (event.key === 'Escape') {
            // 预览层开着时 Esc 先关预览（别顺手把选中也清了）
            if (previewOverlay) { closePreviewOverlay(); return; }
            closeMenu();
            clearSelection();
            return;
        }
        if (event.key === 'g' || event.key === 'G') { toggleFlag('grid'); return; }
        if (event.key === 's' || event.key === 'S') { toggleFlag('snap'); return; }
        if (event.key === ']') { zorderSelection('front'); return; }
        if (event.key === '[') { zorderSelection('back'); return; }

        var step = gridStep() * (event.shiftKey ? 4 : 1);
        if (event.key === 'ArrowLeft') { event.preventDefault(); nudgeSelected(-step, 0); return; }
        if (event.key === 'ArrowRight') { event.preventDefault(); nudgeSelected(step, 0); return; }
        if (event.key === 'ArrowUp') { event.preventDefault(); nudgeSelected(0, -step); return; }
        if (event.key === 'ArrowDown') { event.preventDefault(); nudgeSelected(0, step); return; }
    }

    function onDocumentPointerDown(event) {
        if (els && els.menu && els.menu.classList.contains('is-on') && !els.menu.contains(event.target)) { closeMenu(); }
    }

    function warnLeave(event) {
        // 工作室里的画布不落库，离开就只是丢掉临时摆放，不该弹「未保存」拦一道
        if (state && state.dirty && !state.studio) {
            event.preventDefault();
            event.returnValue = '画布还有未保存的改动，确定离开？';
            return '画布还有未保存的改动，确定离开？';
        }
        return undefined;
    }

    function leave() {
        if (state && state.dirty && !state.studio) {
            window.RH && window.RH.confirmDialog
                ? window.RH.confirmDialog('画布还有未保存的改动，确定返回报表列表？', '离开').then(function (yes) {
                    if (yes && typeof state.onBack === 'function') { state.onBack(); }
                })
                : state.onBack && state.onBack();
            return;
        }
        if (state && typeof state.onBack === 'function') { state.onBack(); }
    }

    /* ───────── 载入 ───────── */

    async function load() {
        try {
            var report = await state.api('/api/SysReport/GetByCode', { code: state.code });
            if (!report) {
                showError('没有找到编码为「' + state.code + '」的报表，请确认报表已保存且编码正确。');
                return;
            }
            state.report = report;
            state.bg = parseBg(report.backgroundDef);
            var spec = parseSpec(report.canvasDef);
            if (!spec || !spec.components.length) {
                spec = buildDefaultSpec(report);
                state.autoLayout = true;
            }
            state.spec = spec;
            state.selectedIds = spec.components.length ? [spec.components[0].id] : [];
            resetHistory();
            renderAll();
            zoomAction('fit');
            setStatusSafe('设计：' + (report.name || report.code));
            await loadComponents();
            await loadDatasets();
            renderProps();
            if (state.preselectComponent) {
                var template = state.components.filter(function (item) { return String(item.code) === String(state.preselectComponent); })[0];
                if (template) { addComponentFromTemplate(template); }
                else { toastSafe('没有找到编码为「' + state.preselectComponent + '」的组件。', true); }
            }
        } catch (error) {
            showError('加载报表失败：' + error.message);
        }
    }

    /* 组件工作室：没有看板也能进画布设计器（组件库页的「新建组件（画布设计）」→ /design?studio=1）。
       只做三件事：摆控件调属性 → 「保存为组件 / 组合」存进组件库 → 左侧「我的组件」立刻能再放回来。
       画布本身不落库（没有报表可存），所以 save() 在工作室里直接拒绝，避免写出一张空报表。 */
    function blankSpec() {
        return { canvas: Object.assign({}, DEFAULT_CANVAS), components: [] };
    }

    async function loadStudio() {
        state.report = { code: '', name: '组件工作室', layoutMode: 1, canvasDef: null };
        state.bg = Object.assign({}, DEFAULT_BG);
        state.spec = blankSpec();
        state.selectedIds = [];
        state.dirty = false;
        state.autoLayout = false;
        resetHistory();
        renderAll();
        zoomAction('fit');
        setStatusSafe('组件工作室');
        if (els.root) {
            var back = els.root.querySelector('[data-rh-back]');
            if (back) { back.textContent = '返回组件库'; }
        }
        await loadComponents();
        await loadDatasets();
        renderPalette();
        renderProps();
        syncHead();
    }

    function showError(message) {        state.error = message;
        if (els.error) {
            els.error.hidden = false;
            els.error.textContent = message;
        }
        if (els.title) { els.title.textContent = '报表设计'; }
        if (els.items) { els.items.innerHTML = ''; }
        syncHead();
    }

    /* ───────── 挂载 / 卸载 ───────── */

    function on(target, type, handler, options) {
        if (!target) { return; }
        target.addEventListener(type, handler, options);
        cleanups.push(function () { target.removeEventListener(type, handler, options); });
    }

    function mount(root, options) {
        destroy();
        options = options || {};
        if (!root) { return { save: function () {}, preview: function () {} }; }
        state = {
            root: root,
            code: String(options.code || '').trim(),
            api: options.api,
            toast: options.toast,
            esc: options.esc,
            setStatus: options.setStatus,
            onBack: options.onBack,
            report: null,
            // 背景（默认内置渐变，可换成上传的图片）；上传函数由 app.js 注入（multipart 走它自己的 api 封装）
            bg: Object.assign({}, DEFAULT_BG),
            upload: options.upload || null,
            spec: null,
            selectedIds: [],
            previews: {},
            datasets: [],
            dirty: false,
            saving: false,
            autoLayout: false,
            drag: null,
            marquee: null,
            zoom: 1,
            clipboard: [],
            history: [],
            historyIndex: -1,
            components: [],
            componentLoading: false,
            grid: readFlag(GRID_FLAG, true),
            snap: readFlag(SNAP_FLAG, true),
            // 组件工作室：不绑定看板，只用来摆控件并「保存为组件 / 组合」（/design?studio=1）
            studio: !!(options.studio || new URLSearchParams(window.location.search).get('studio') === '1'),
            preselectComponent: options.componentCode || (new URLSearchParams(window.location.search).get('component') || '')
        };

        root.innerHTML = shellHtml();
        cacheEls(root);
        els.quickbar.innerHTML = quickbarHtml();

        on(els.page, 'pointerdown', onPagePointerDown);
        on(els.page, 'contextmenu', onContextMenu);
        on(els.page, 'dragover', onPageDragOver);
        on(els.page, 'drop', onPageDrop);
        on(els.stage, 'pointermove', onStagePointerMove);
        on(els.stage, 'pointerleave', hideCursor);
        on(els.stage, 'scroll', onStageScroll);
        on(els.root, 'click', onRootClick);
        on(els.root, 'change', onRootChange);
        on(els.root, 'dragstart', onPaletteDragStart);
        on(window, 'keydown', onWindowKeyDown);
        on(window, 'resize', onWindowResize);
        on(window, 'beforeunload', warnLeave);
        on(document, 'pointerdown', onDocumentPointerDown);
        bindMinimap();
        if (window.ResizeObserver && els.stageWrap) {
            var observer = new ResizeObserver(function () { scheduleRulers(); updateMinimapView(); positionMinimap(); });
            observer.observe(els.stageWrap);
            cleanups.push(function () { observer.disconnect(); });
        }

        state.rc = null;
        renderPalette();
        renderProps();
        syncHead();
        applyCanvas();
        scheduleRulers();

        if (!state.code) {
            if (state.studio) { loadStudio(); return { save: save, preview: preview }; }
            showError('没有指定报表编码：请先在「报表列表」里选一条报表，点「设计」进入。');
            return { save: save, preview: preview };
        }

        load();
        return { save: save, preview: preview };
    }

    function destroy() {
        cleanups.forEach(function (fn) {
            try { fn(); } catch (error) { /* 忽略 */ }
        });
        cleanups = [];
        window.clearTimeout(snapshotTimer);
        window.clearTimeout(rulerTimer);
        if (window.__rhDesignerCleanup) { window.__rhDesignerCleanup = null; }
        hideGuides && els && els.page && hideGuides();
        closePreviewOverlay();
        els = null;
        state = null;
    }

    // 兼容旧调用（probe 里会读）
    window.__rhDesignerCleanup = destroy;

    return { mount: mount, destroy: destroy };
})();
