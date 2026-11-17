/*!
 * designer.js — .rtpf 模板可视化设计器（/design 页面控制器）
 * ---------------------------------------------------------------------------
 * 画布是「按毫米绝对定位的 div」，拖拽移动元素、右下角小方块改尺寸，右侧属性面板改内容/字体/对齐，
 * 表格元素用行内小表格示意（真实分页渲染在预览里走 RtpfEngine）。
 * 保存时把整份结构序列化成 .rtpf JSON 存到 BaseCore 的 SYS_PRINT_TEMPLATE（同名文件进文件管理）。
 */
(function () {
    'use strict';

    if (!document.getElementById('designApp')) {
        return;
    }

    var engine = window.RtpfEngine;
    var el = function (id) { return document.getElementById(id); };

    var state = {
        doc: engine.create('未命名模板'),
        // selectedId = 最后一次点中的元素（右侧属性面板按它显示）；selectedIds = 当前多选集合
        //（Ctrl/Shift 点选、框选、全选都往这里加，对齐/层级/删除按集合整体操作）
        selectedId: '',
        selectedIds: [],
        templateId: '',
        version: 1,
        dragging: null,
        dirty: false,
        // 缩放：zoomFit 记自动档是哪一种 —— 'page'（适应整页）/ 'width'（适应宽度）/ ''（手动）。
        // 自动档每次渲染按「纸面 vs 可视区」重算（换纸张、改窗口后自动重新适应）；
        // 手动点 ±/Ctrl+滚轮后就置空，锁定用户调好的比例
        zoom: 1,
        zoomFit: 'page',
        // 网格是「看图辅助」而不是模板内容：只影响画布绘制，绝不写进 .rtpf，也不进 dirty 判断
        grid: true,
        // 预览弹窗的缩放（与画布 state.zoom 无关）：mode = fit/width/actual/custom，
        // 默认 width（适应宽度）：整页缩放在 A4 上只有 ~55%、字看不清；打印才按真实毫米出图
        previewZoom: 1,
        previewZoomMode: 'width'
    };

    // 「新增模板」入口（/design?new=1）：预填编码/名称，保存走 Add，成功后再把地址换成 code=…
    var isNewTemplate = false;

    /* ------------------------------------------------------------------ 撤销 / 重做 */    // 历史里存的是「整份模板结构」的 JSON 快照：元素、纸张、参数都在里面，
    // 撤销一步就整体换回去，不写那种「反向操作」的补丁逻辑（拖动/改属性/删元素的撤销语义各不相同，
    // 补丁式迟早会漏一种）。网格开关、当前选中项这类看图状态不进历史，否则 Ctrl+Z 会「撤销选中」。
    var HISTORY_LIMIT = 80;
    var history = { stack: [], index: -1, timer: null };

    function snapshot() {
        try {
            return JSON.stringify(state.doc);
        } catch (e) {
            return '';
        }
    }

    function pushHistory() {
        var json = snapshot();
        if (!json) {
            return;
        }
        if (history.index >= 0 && history.stack[history.index] === json) {
            return;
        }
        // 从历史中间改内容后，后面那段「重做」分支不再可达，直接截断
        if (history.index < history.stack.length - 1) {
            history.stack = history.stack.slice(0, history.index + 1);
        }
        history.stack.push(json);
        if (history.stack.length > HISTORY_LIMIT) {
            history.stack.shift();
        }
        history.index = history.stack.length - 1;
        syncHistoryButtons();
    }

    /** 拖动和连续输入会在几百毫秒里改很多次，合并成一步：否则 Ctrl+Z 一次只退一个像素 */
    function scheduleHistory() {
        if (history.timer) {
            clearTimeout(history.timer);
        }
        history.timer = setTimeout(function () {
            history.timer = null;
            pushHistory();
            saveDraft();
        }, 260);
    }

    /** 离开前把还在防抖窗口里的那一步立刻落进历史/草稿 */
    function flushHistory() {
        if (history.timer) {
            clearTimeout(history.timer);
            history.timer = null;
        }
        pushHistory();
    }

    function syncHistoryButtons() {
        var undoBtn = el('designUndoBtn');
        var redoBtn = el('designRedoBtn');
        if (undoBtn) {
            undoBtn.disabled = history.index <= 0;
        }
        if (redoBtn) {
            redoBtn.disabled = history.index >= history.stack.length - 1;
        }
    }

    function restoreHistory(index, keepDirty) {
        var json = history.stack[index];
        if (!json) {
            return;
        }
        var doc;
        try {
            doc = JSON.parse(json);
        } catch (e) {
            return;
        }
        history.index = index;
        state.doc = engine.normalize(doc);
        if (!(state.doc.elements || []).some(function (item) { return item.id === state.selectedId; })) {
            state.selectedId = '';
        }
        state.dirty = keepDirty !== false;
        renderPage();
        renderProps();
        renderParamList();
        syncHistoryButtons();
    }

    function undo() {
        if (history.index <= 0) {
            return;
        }
        restoreHistory(history.index - 1);
        saveDraft();
    }

    function redo() {
        if (history.index >= history.stack.length - 1) {
            return;
        }
        restoreHistory(history.index + 1);
        saveDraft();
    }

    /* ------------------------------------------------------------------ 本机草稿 */
    // 关标签页这件事拦不住（浏览器只认 beforeunload 的系统对话框，而那个框改不了文案、也不好看）。
    // 所以改成：每次改动往本机存一份草稿，下次打开同一个模板时弹自己的弹窗问「要不要恢复」。
    // 效果是「浏览器关闭不弹系统框、改动也不会丢」，比让浏览器弹「离开此网站？」更可控。
    var DRAFT_PREFIX = 'bc.design.draft.';

    function currentCode() {
        var input = el('designCode');
        return (input && input.value.trim()) || 'untitled';
    }

    function saveDraft() {
        try {
            var codeInput = el('designCode');
            var nameInput = el('designName');
            var categoryInput = el('designCategory');
            window.localStorage.setItem(DRAFT_PREFIX + currentCode(), JSON.stringify({
                savedAt: Date.now(),
                // 基础信息也要一起存：只存正文的话，恢复出来只有画布上的控件，编码/名称/分类全空，
                // 用户接着点保存会当成「新增」（templateId 丢了），把同一个模板建成第二条。
                code: codeInput ? codeInput.value.trim() : '',
                name: nameInput ? nameInput.value.trim() : '',
                category: categoryInput ? categoryInput.value.trim() : '',
                templateType: currentTemplateType(),
                templateId: state.templateId || '',
                version: state.version || 1,
                doc: state.doc
            }));
        } catch (e) {
            /* 无痕模式/禁用存储：草稿是兜底手段，存不进去不影响设计本身 */
        }
    }

    function readDraft() {
        try {
            var raw = window.localStorage.getItem(DRAFT_PREFIX + currentCode());
            return raw ? JSON.parse(raw) : null;
        } catch (e) {
            return null;
        }
    }

    function clearDraft() {
        try {
            window.localStorage.removeItem(DRAFT_PREFIX + currentCode());
        } catch (e) {
            /* 忽略 */
        }
    }

    /* ------------------------------------------------------------------ 离开页面 */
    // 离开前先问「要不要保存」——用自己的弹窗（designer.js 打开 #designLeaveMask），
    // 不使用浏览器关闭提示（beforeunload 的系统框文案不可定制，用户明确要求换掉）。
    var pendingLeave = null;
    var pendingDraft = null;

    /**
     * 想离开时统一走这里：没有未保存改动就直接走，有就弹自己的确认框。
     * @param {Function} action 确认后真正要做的事（关闭窗口 / 跳回列表）
     */
    function requestLeave(action) {
        if (!state.dirty) {
            action();
            return;
        }
        pendingLeave = action;
        openMask('designLeaveMask');
    }

    function performLeave() {
        closeMask('designLeaveMask');
        var action = pendingLeave;
        pendingLeave = null;
        if (action) {
            action();
        }
    }

    /** 关掉设计器标签页；不是脚本打开的标签页时 window.close() 无效，退回列表页 */
    function closeDesignerWindow() {
        window.close();
        setTimeout(function () {
            if (!window.closed) {
                window.location.href = '/print';
            }
        }, 150);
    }

    /** 打开时如果有本机草稿，就问一句要不要恢复（只问一次，丢弃后不再打扰） */
    function offerDraftRestore() {
        var draft = readDraft();
        if (!draft || !draft.doc) {
            return;
        }
        if (snapshot() === JSON.stringify(draft.doc)) {
            // 草稿和库里一模一样：没有恢复的意义，顺手清掉
            clearDraft();
            return;
        }
        pendingDraft = draft;
        var sub = el('designDraftSub');
        if (sub) {
            var time = draft.savedAt ? new Date(draft.savedAt) : null;
            sub.textContent = time
                ? ('发现 ' + time.getHours() + ':' + (time.getMinutes() < 10 ? '0' : '') + time.getMinutes() +
                    ' 的未保存草稿（' + (draft.doc.elements || []).length + ' 个元素）。')
                : '上次离开设计器时还有没保存的改动。';
        }
        openMask('designDraftMask');
    }

    function discardDraft() {
        closeMask('designDraftMask');
        pendingDraft = null;
        clearDraft();
    }

    function restoreDraft() {
        if (!pendingDraft || !pendingDraft.doc) {
            closeMask('designDraftMask');
            return;
        }
        var draft = pendingDraft;
        closeMask('designDraftMask');

        state.doc = engine.normalize(draft.doc);

        // 基础信息一起恢复（口径与 loadTemplateByCode 一致）：只恢复正文的话，恢复出来的模板
        // 没有编码/名称/分类，templateId 也丢，接着点保存就会被当成新模板写入。
        // 老草稿没有这些字段，缺什么就跳过，不能把入口已经填好的编码清掉。
        if (draft.code && draft.code !== 'untitled') {
            el('designCode').value = draft.code;
        }
        if (draft.name) {
            state.doc.name = draft.name;
        }
        el('designName').value = state.doc.name || '';
        if (typeof draft.category === 'string') {
            el('designCategory').value = draft.category;
        }
        var typeSelect = el('designTemplateType');
        if (typeSelect) {
            typeSelect.value = String(draft.templateType === 1 ? 1 : 0);
        }
        state.templateId = draft.templateId || '';
        state.version = draft.version || state.version || 1;

        state.selectedId = '';
        state.dirty = true;
        pendingDraft = null;
        renderPage();
        renderProps();
        renderParamList();
        pushHistory();
        toast('已恢复上次的草稿，确认无误后记得保存。');
    }

    /* ------------------------------------------------------------------ 工具 */

    function toast(message, isError) {
        var wrap = document.getElementById('printToastWrap');
        if (!wrap || !message) {
            return;
        }
        var node = document.createElement('div');
        node.className = 'bc-print-toast' + (isError ? ' is-error' : '');
        node.textContent = message;
        wrap.appendChild(node);
        setTimeout(function () { node.remove(); }, isError ? 4200 : 2200);
    }

    function apiPost(url, body) {
        return fetch(url, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' },
            body: JSON.stringify(body || {})
        }).then(function (response) {
            return response.text().then(function (raw) {
                var data = null;
                try { data = raw ? JSON.parse(raw) : null; } catch (e) { data = null; }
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
        });
    }

    function openMask(id) { var m = el(id); if (m) { m.classList.add('show'); } }
    function closeMask(id) { var m = el(id); if (m) { m.classList.remove('show'); } }

    function selected() {
        return (state.doc.elements || []).filter(function (item) { return item.id === state.selectedId; })[0] || null;
    }

    /* ------------------------------------------------------------------ 选择集 */

    function elementById(id) {
        return (state.doc.elements || []).filter(function (item) { return item.id === id; })[0] || null;
    }

    function isSelected(id) {
        return state.selectedIds.indexOf(id) >= 0;
    }

    /** 按文档顺序返回当前选中的元素（对齐/分布都要求顺序稳定） */
    function selectedItems() {
        return (state.doc.elements || []).filter(function (item) { return isSelected(item.id); });
    }

    function selectOnly(id) {
        state.selectedIds = id ? [id] : [];
        state.selectedId = id || '';
    }

    function addToSelection(id) {
        if (!id) {
            return;
        }
        if (!isSelected(id)) {
            state.selectedIds.push(id);
        }
        // 多选时属性面板显示「最后点的那个」，用户改字号/对齐有一个明确的目标
        state.selectedId = id;
    }

    function toggleSelection(id) {
        if (!id) {
            return;
        }
        var index = state.selectedIds.indexOf(id);
        if (index >= 0) {
            state.selectedIds.splice(index, 1);
            state.selectedId = state.selectedIds.length ? state.selectedIds[state.selectedIds.length - 1] : '';
        } else {
            addToSelection(id);
        }
    }

    function selectAll() {
        state.selectedIds = (state.doc.elements || []).map(function (item) { return item.id; });
        state.selectedId = state.selectedIds.length ? state.selectedIds[state.selectedIds.length - 1] : '';
        renderPage();
        renderProps();
        syncQuickbar();
    }

    function clearSelection() {
        state.selectedIds = [];
        state.selectedId = '';
    }

    /** 元素被删/被撤销后清掉悬空 id，避免对齐时按不存在的元素算包围盒 */
    function pruneSelection() {
        var alive = (state.doc.elements || []).map(function (item) { return item.id; });
        state.selectedIds = state.selectedIds.filter(function (id) { return alive.indexOf(id) >= 0; });
        if (state.selectedId && alive.indexOf(state.selectedId) < 0) {
            state.selectedId = state.selectedIds.length ? state.selectedIds[state.selectedIds.length - 1] : '';
        }
    }

    function syncQuickbar() {
        var bar = el('designQuickbar');
        if (!bar) {
            return;
        }
        var count = state.selectedIds.length;
        bar.classList.toggle('has-selection', count > 0);
        bar.classList.toggle('has-multi', count > 1);
        var label = el('designSelectionText');
        if (label) {
            if (count === 0) {
                label.textContent = '未选中元素';
            } else if (count === 1) {
                // 单选时顺手报出坐标与尺寸：和标尺同一套毫米口径（纸面左上角为 0,0），
                // 拖完不用再去右侧属性面板对照「到底落在哪」
                var one = selectedItems()[0];
                label.textContent = one
                    ? 'X ' + rulerRound(one.x).toFixed(1) + ' · Y ' + rulerRound(one.y).toFixed(1) +
                        ' · ' + rulerRound(one.w).toFixed(1) + '×' + rulerRound(one.h).toFixed(1) + ' mm'
                    : '已选中 1 个元素';
            } else {
                label.textContent = '已选中 ' + count + ' 个元素';
            }
        }
        bar.querySelectorAll('[data-need]').forEach(function (button) {
            var need = button.getAttribute('data-need');
            var ok = need === 'multi' ? count > 1 : count > 0;
            button.disabled = !ok;
        });
    }

    /* ------------------------------------------------------------------ 排列：对齐 / 分布 / 等大 / 层级 */

    /** 新建与再制共用：单次会话内时间戳 + 随机数就够唯一，.rtpf 不跨会话合并 */
    function newElementId() {
        return 'e' + Date.now().toString(36) + Math.floor(Math.random() * 1000);
    }

    /** 选中元素的包围盒（毫米）：用于标尺高亮带等「看范围」的地方，不再作为对齐基准 */
    function selectionBounds(items) {
        var box = { left: Infinity, top: Infinity, right: -Infinity, bottom: -Infinity };
        items.forEach(function (item) {
            box.left = Math.min(box.left, item.x);
            box.top = Math.min(box.top, item.y);
            box.right = Math.max(box.right, item.x + item.w);
            box.bottom = Math.max(box.bottom, item.y + item.h);
        });
        return box;
    }

    /** 单个元素对齐的是「可打印区」（纸面扣页边距），「左对齐」才不会把元素推到裁切线外 */
    function marginArea() {
        var page = state.doc.page;
        return {
            left: page.margin.left,
            top: page.margin.top,
            right: page.width - page.margin.right,
            bottom: page.height - page.margin.bottom
        };
    }

    /**
     * 「第一个选中」的元素。多选时 state.selectedIds 保留点选顺序（框选则是文档顺序），
     * 对齐（水平居中 / 垂直居中除外）/ 等大一律以它为准：用户总是先点那个「样板」，再按住 Shift 点其它。
     */
    function selectionAnchor(items) {
        var list = items || selectedItems();
        if (!list.length) {
            return null;
        }
        var firstId = state.selectedIds[0];
        for (var i = 0; i < list.length; i++) {
            if (firstId && list[i].id === firstId) {
                return list[i];
            }
        }
        return list[0];
    }

    /**
     * 对齐。左边/右边/顶边/底边/垂直居中：多选时对齐到「第一个选中」的元素，单选时对齐到可打印区 ——
     * 只有多选才有「互相」可言，单选时用户要的是「贴到纸张左边」，而不是原地不动。
     *
     * 为什么不再用包围盒：两个等宽文本（比如标题 + 说明）的包围盒左右边就是它们自己的边，
     * 「右对齐」算出的坐标和原来一模一样，点了看着就是没反应；用样板元素做基准，
     * 对齐结果永远等于「照第一个的样子摆」，和「同大小」是同一套口径。
     *
     * 水平居中 / 垂直居中是例外：「以画布为准」——相对可打印区的左右边、上下边居中，
     * 多选时每个元素各自摆到纸面正中，而不是围着第一个选中的元素叠成一摞。
     */
    function alignSelection(mode) {
        var items = selectedItems();
        if (!items.length) {
            return false;
        }
        var pageCentered = mode === 'hcenter' || mode === 'vcenter';
        var anchor = items.length > 1 && !pageCentered ? selectionAnchor(items) : null;
        var box = anchor
            ? { left: anchor.x, top: anchor.y, right: anchor.x + anchor.w, bottom: anchor.y + anchor.h }
            : marginArea();
        items.forEach(function (item) {
            if (mode === 'left') {
                item.x = box.left;
            } else if (mode === 'hcenter') {
                item.x = box.left + (box.right - box.left - item.w) / 2;
            } else if (mode === 'right') {
                item.x = box.right - item.w;
            } else if (mode === 'top') {
                item.y = box.top;
            } else if (mode === 'vcenter') {
                item.y = box.top + (box.bottom - box.top - item.h) / 2;
            } else if (mode === 'bottom') {
                item.y = box.bottom - item.h;
            }
            item.x = roundHalfMm(Math.max(0, Math.min(item.x, Math.max(0, state.doc.page.width - item.w))));
            item.y = roundHalfMm(Math.max(0, Math.min(item.y, Math.max(0, state.doc.page.height - item.h))));
        });
        markDirty();
        return true;
    }

    /** 等距分布：首尾不动，中间元素按「间距相等」重排（少于 3 个没有分布的意义） */
    function distributeSelection(axis) {
        var items = selectedItems();
        if (items.length < 3) {
            return false;
        }
        var sorted = items.slice().sort(function (a, b) {
            return axis === 'h'
                ? (a.x + a.w / 2) - (b.x + b.w / 2)
                : (a.y + a.h / 2) - (b.y + b.h / 2);
        });
        var first = sorted[0];
        var last = sorted[sorted.length - 1];
        var span = axis === 'h' ? (last.x + last.w) - first.x : (last.y + last.h) - first.y;
        var total = sorted.reduce(function (sum, item) {
            return sum + (axis === 'h' ? item.w : item.h);
        }, 0);
        var gap = (span - total) / (sorted.length - 1);
        var cursor = axis === 'h' ? first.x : first.y;

        sorted.forEach(function (item, index) {
            var size = axis === 'h' ? item.w : item.h;
            if (index === 0) {
                cursor += size;
                return;
            }
            if (index === sorted.length - 1) {
                return;
            }
            cursor += gap;
            if (axis === 'h') {
                item.x = roundHalfMm(cursor);
            } else {
                item.y = roundHalfMm(cursor);
            }
            cursor += size;
        });
        markDirty();
        return true;
    }

    /** 等大：以第一个选中的元素为基准（用户总是先点「想要的样子」再框住其它元素） */
    function matchSelectionSize(mode) {
        var items = selectedItems();
        if (items.length < 2) {
            return false;
        }
        var base = selectionAnchor(items) || items[0];
        items.forEach(function (item) {
            if (item === base) {
                return;
            }
            if (mode !== 'h') {
                item.w = base.w;
            }
            if (mode !== 'w') {
                item.h = base.h;
            }
            item.x = Math.min(item.x, Math.max(0, state.doc.page.width - item.w));
            item.y = Math.min(item.y, Math.max(0, state.doc.page.height - item.h));
        });
        markDirty();
        return true;
    }

    /** 层级：数组顺序就是绘制顺序（后画的盖在上面），只动下标、不重建 DOM */
    function reorderSelection(mode) {
        var items = selectedItems();
        if (!items.length) {
            return false;
        }
        var ids = items.map(function (item) { return item.id; });
        var all = state.doc.elements;
        var picked = all.filter(function (item) { return ids.indexOf(item.id) >= 0; });
        var rest = all.filter(function (item) { return ids.indexOf(item.id) < 0; });

        if (mode === 'front') {
            state.doc.elements = rest.concat(picked);
        } else if (mode === 'back') {
            state.doc.elements = picked.concat(rest);
        } else {
            // 上移/下移一层：与相邻的「非选中」元素交换，多选时整组保持相对次序一起走
            var list = all.slice();
            var step = mode === 'up' ? 1 : -1;
            var indices = list.map(function (item, index) {
                return ids.indexOf(item.id) >= 0 ? index : -1;
            }).filter(function (index) { return index >= 0; });
            if (step > 0) {
                indices = indices.reverse();
            }
            indices.forEach(function (index) {
                var target = index + step;
                if (target < 0 || target >= list.length) {
                    return;
                }
                if (ids.indexOf(list[target].id) >= 0) {
                    return;
                }
                var tmp = list[index];
                list[index] = list[target];
                list[target] = tmp;
            });
            state.doc.elements = list;
        }
        markDirty();
        return true;
    }

    /* ------------------------------------------------------------------ 元素操作：复制 / 再制 / 删除 / 微移 */

    var clipboard = null;

    function cloneElement(item) {
        var copy = JSON.parse(JSON.stringify(item));
        copy.id = newElementId();
        return copy;
    }

    function deleteSelection() {
        var items = selectedItems();
        if (!items.length) {
            return false;
        }
        var ids = items.map(function (item) { return item.id; });
        state.doc.elements = state.doc.elements.filter(function (item) { return ids.indexOf(item.id) < 0; });
        clearSelection();
        markDirty();
        return true;
    }

    function duplicateSelection() {
        var items = selectedItems();
        if (!items.length) {
            return false;
        }
        var copies = items.map(function (item) {
            var copy = cloneElement(item);
            copy.x = Math.min(item.x + 4, Math.max(0, state.doc.page.width - copy.w));
            copy.y = Math.min(item.y + 4, Math.max(0, state.doc.page.height - copy.h));
            return copy;
        });
        state.doc.elements = state.doc.elements.concat(copies);
        state.selectedIds = copies.map(function (item) { return item.id; });
        state.selectedId = state.selectedIds[state.selectedIds.length - 1];
        markDirty();
        return true;
    }

    function copySelection() {
        var items = selectedItems();
        if (!items.length) {
            return false;
        }
        // 内部剪贴板而不是系统剪贴板：不需要授权，也不会把 .rtpf 结构塞进用户的粘贴板历史
        clipboard = JSON.parse(JSON.stringify(items));
        toast('已复制 ' + items.length + ' 个元素');
        return true;
    }

    function pasteClipboard() {
        if (!clipboard || !clipboard.length) {
            return false;
        }
        var copies = clipboard.map(function (source) {
            var copy = cloneElement(source);
            copy.x = Math.min(source.x + 4, Math.max(0, state.doc.page.width - copy.w));
            copy.y = Math.min(source.y + 4, Math.max(0, state.doc.page.height - copy.h));
            return copy;
        });
        state.doc.elements = state.doc.elements.concat(copies);
        state.selectedIds = copies.map(function (item) { return item.id; });
        state.selectedId = state.selectedIds[state.selectedIds.length - 1];
        markDirty();
        return true;
    }

    function cutSelection() {
        if (!copySelection()) {
            return false;
        }
        return deleteSelection();
    }

    /** 方向键微移：1mm，Shift 走 5mm（贴边时夹回纸内，不会把元素推到纸外再也点不到） */
    function nudgeSelection(dx, dy) {
        var items = selectedItems();
        if (!items.length) {
            return false;
        }
        items.forEach(function (item) {
            item.x = roundHalfMm(Math.max(0, Math.min(item.x + dx, Math.max(0, state.doc.page.width - item.w))));
            item.y = roundHalfMm(Math.max(0, Math.min(item.y + dy, Math.max(0, state.doc.page.height - item.h))));
        });
        markDirty();
        return true;
    }

    function centerSelectionOnPage() {
        var items = selectedItems();
        if (!items.length) {
            return false;
        }
        var box = selectionBounds(items);
        var dx = (state.doc.page.width - (box.right - box.left)) / 2 - box.left;
        var dy = (state.doc.page.height - (box.bottom - box.top)) / 2 - box.top;
        items.forEach(function (item) {
            item.x = roundHalfMm(Math.max(0, Math.min(item.x + dx, Math.max(0, state.doc.page.width - item.w))));
            item.y = roundHalfMm(Math.max(0, Math.min(item.y + dy, Math.max(0, state.doc.page.height - item.h))));
        });
        markDirty();
        return true;
    }

    /* ------------------------------------------------------------------ 右键菜单 */

    var CONTEXT_MENU_ID = 'designContextMenu';

    function closeContextMenu() {
        var menu = el(CONTEXT_MENU_ID);
        if (!menu) {
            return;
        }
        menu.classList.remove('show');
        menu.innerHTML = '';
    }

    function menuButton(label, hint, action, disabled) {
        var button = document.createElement('button');
        button.type = 'button';
        button.className = 'bc-design-menu-item';
        button.innerHTML = '<span>' + label + '</span>' + (hint ? '<em>' + hint + '</em>' : '');
        button.disabled = !!disabled;
        button.addEventListener('click', function (event) {
            event.preventDefault();
            event.stopPropagation();
            closeContextMenu();
            if (!button.disabled) {
                action();
            }
        });
        return button;
    }

    function menuTitle(menu, text) {
        var title = document.createElement('div');
        title.className = 'bc-design-menu-title';
        title.textContent = text;
        menu.appendChild(title);
    }

    function menuSep(menu) {
        var line = document.createElement('div');
        line.className = 'bc-design-menu-sep';
        menu.appendChild(line);
    }

    /**
     * 打开右键菜单。菜单项按选中情况裁剪：
     * 单选也能对齐（对到可打印区），但分布/等大要多个元素才有意义，直接禁用而不是隐藏（位置稳定，不会点空）。
     */
    function openContextMenu(clientX, clientY) {
        var menu = el(CONTEXT_MENU_ID);
        if (!menu) {
            return;
        }
        menu.innerHTML = '';
        var count = state.selectedIds.length;
        var none = count === 0;

        if (!none) {
            // 对准表格控件右键：列关系是它最常改的参数，单独给一组放在最上面，
            // 不用先点属性面板里的按钮（表格常被别的元素盖住，右键是最快的入口）
            var onlyItem = count === 1 ? selected() : null;
            if (onlyItem && onlyItem.type === 'table') {
                menuTitle(menu, '表格列');
                menu.appendChild(menuButton('列设置…', '列名 / 字段 / 宽度 / 对齐', function () {
                    openColumnsDialog(onlyItem);
                }));
                menu.appendChild(menuButton('添加一列', '', function () {
                    appendColumn(onlyItem);
                }));
                menuSep(menu);
            }

            menuTitle(menu, '已选中 ' + count + ' 个元素');
            menu.appendChild(menuButton('剪切', 'Ctrl+X', cutSelection));
            menu.appendChild(menuButton('复制', 'Ctrl+C', copySelection));
            menu.appendChild(menuButton('再制', 'Ctrl+D', duplicateSelection));
            menu.appendChild(menuButton('删除', 'Delete', deleteSelection));
            menuSep(menu);

            menuTitle(menu, '对齐');
            menu.appendChild(menuButton('左对齐', '', function () { alignSelection('left'); }));
            menu.appendChild(menuButton('水平居中', '', function () { alignSelection('hcenter'); }));
            menu.appendChild(menuButton('右对齐', '', function () { alignSelection('right'); }));
            menu.appendChild(menuButton('顶对齐', '', function () { alignSelection('top'); }));
            menu.appendChild(menuButton('垂直居中', '', function () { alignSelection('vcenter'); }));
            menu.appendChild(menuButton('底对齐', '', function () { alignSelection('bottom'); }));
            menuSep(menu);

            menuTitle(menu, '分布与尺寸');
            menu.appendChild(menuButton('水平等距', '', function () { distributeSelection('h'); }, count < 3));
            menu.appendChild(menuButton('垂直等距', '', function () { distributeSelection('v'); }, count < 3));
            menu.appendChild(menuButton('同宽', '', function () { matchSelectionSize('w'); }, count < 2));
            menu.appendChild(menuButton('同高', '', function () { matchSelectionSize('h'); }, count < 2));
            menu.appendChild(menuButton('同大小', '', function () { matchSelectionSize('both'); }, count < 2));
            menu.appendChild(menuButton('居中于页面', '', centerSelectionOnPage));
            menuSep(menu);

            menuTitle(menu, '层级');
            menu.appendChild(menuButton('置于顶层', '', function () { reorderSelection('front'); }));
            menu.appendChild(menuButton('上移一层', '', function () { reorderSelection('up'); }));
            menu.appendChild(menuButton('下移一层', '', function () { reorderSelection('down'); }));
            menu.appendChild(menuButton('置于底层', '', function () { reorderSelection('back'); }));
            // 被上层控件（大表格/矩形）盖住时右键菜单也进不来，这里给「往下穿一层」的入口
            menu.appendChild(menuButton('选取下层元素', 'Alt+点击', selectUnderSelection, count !== 1));
            menuSep(menu);
        }

        menuTitle(menu, '编辑');
        menu.appendChild(menuButton('粘贴', 'Ctrl+V', pasteClipboard, !clipboard || !clipboard.length));
        menu.appendChild(menuButton('全选', 'Ctrl+A', selectAll));
        menu.appendChild(menuButton(state.grid ? '隐藏网格' : '显示网格', 'G', toggleGrid));

        // 先显示再量尺寸：display:none 的节点 offsetWidth 是 0，贴不到屏幕上
        menu.style.left = clientX + 'px';
        menu.style.top = clientY + 'px';
        menu.classList.add('show');

        var rect = menu.getBoundingClientRect();
        var maxLeft = window.innerWidth - rect.width - 8;
        var maxTop = window.innerHeight - rect.height - 8;
        menu.style.left = Math.max(8, Math.min(clientX, maxLeft)) + 'px';
        menu.style.top = Math.max(8, Math.min(clientY, maxTop)) + 'px';
        syncQuickbar();
    }

    /**
     * 右键菜单与快捷条共用的命令表：按钮只带 data-cmd，逻辑集中在这一处。
     * 返回值 = 是否真的改了文档（true 才会刷新快捷条状态）。
     */
    var COMMANDS = {
        'cut': cutSelection,
        'copy': copySelection,
        'paste': pasteClipboard,
        'duplicate': duplicateSelection,
        'delete': deleteSelection,
        'select-all': function () { selectAll(); return true; },
        'align-left': function () { return alignSelection('left'); },
        'align-hcenter': function () { return alignSelection('hcenter'); },
        'align-right': function () { return alignSelection('right'); },
        'align-top': function () { return alignSelection('top'); },
        'align-vcenter': function () { return alignSelection('vcenter'); },
        'align-bottom': function () { return alignSelection('bottom'); },
        'distribute-h': function () { return distributeSelection('h'); },
        'distribute-v': function () { return distributeSelection('v'); },
        'same-width': function () { return matchSelectionSize('w'); },
        'same-height': function () { return matchSelectionSize('h'); },
        'same-size': function () { return matchSelectionSize('both'); },
        'center-page': centerSelectionOnPage,
        'front': function () { return reorderSelection('front'); },
        'forward': function () { return reorderSelection('up'); },
        'backward': function () { return reorderSelection('down'); },
        'back': function () { return reorderSelection('back'); },
        'grid': function () { toggleGrid(); return true; }
    };

    function runCommand(name) {
        var fn = COMMANDS[name];
        if (!fn) {
            return;
        }
        if (fn() !== false) {
            syncQuickbar();
        }
    }

    function toggleGrid() {
        state.grid = !state.grid;
        writeGridPreference(state.grid);
        syncGridButton();
        renderPage();
    }

    function markDirty() {
        state.dirty = true;
        renderPage();
        renderProps();
        renderParamList();
        // 连续改动（拖动手柄、滑块、键入）走防抖合并成一条历史 + 一次草稿落盘
        scheduleHistory();
    }

    /* 网格开关记忆：localStorage 只决定「下次进来记不记得」，读写失败（无痕模式/禁用存储）不影响当前功能 */
    var GRID_KEY = 'bc.design.grid';

    function readGridPreference() {
        try {
            return window.localStorage.getItem(GRID_KEY) !== '0';
        } catch (e) {
            return true;
        }
    }

    function writeGridPreference(on) {
        try {
            window.localStorage.setItem(GRID_KEY, on ? '1' : '0');
        } catch (e) {
            /* 忽略：开关本身已经生效，只是下次打开不记得 */
        }
    }

    function syncGridButton() {
        var button = el('designGridBtn');
        if (!button) {
            return;
        }
        button.classList.toggle('is-on', !!state.grid);
        button.setAttribute('aria-pressed', state.grid ? 'true' : 'false');
        button.title = state.grid ? '隐藏 5mm 网格' : '显示 5mm 网格';
    }

    /* ------------------------------------------------------------------ 画布 */

    function elementCss(item) {
        return 'left:' + item.x + 'mm;top:' + item.y + 'mm;width:' + item.w + 'mm;height:' + item.h + 'mm;' +
            'font-size:' + item.fontSize + 'pt;color:' + item.color + ';' +
            'font-weight:' + (item.bold ? 700 : 400) + ';font-style:' + (item.italic ? 'italic' : 'normal') + ';' +
            'text-align:' + item.align + ';line-height:1.25;';
    }

    /** 边框线型：只认实线/虚线/点线，旧模板没有 borderStyle 时按实线画 */
    function borderStyleOf(item) {
        var style = String((item && item.borderStyle) || 'solid');
        return style === 'dashed' || style === 'dotted' ? style : 'solid';
    }

    /**
     * 元素边框默认粗细：线条/矩形本身就是「用边框画出来的图形」，表格默认有外框，
     * 其余控件默认 0（不画边框）。必须和 rtpf-render.js 的 defaultBorderWidth 一致，
     * 否则画布上看到的边框和打印出来的对不上。
     */
    function defaultBorderWidthOf(item) {
        var type = item && item.type;
        return (type === 'rect' || type === 'line' || type === 'table') ? 0.2 : 0;
    }

    /**
     * 边框粗细：显式写成 0 就是 0。
     * 这里不能用 `item.borderWidth || 0.2`：0 是假值，会把「去掉边框」悄悄顶回 0.2mm，
     * 画布上看着还有框、打印时却是 0（渲染内核用的是 parseFloat 判 0），用户就会觉得改了没反应。
     */
    function borderWidthOf(item) {
        var width = parseFloat(item && item.borderWidth);
        return isFinite(width) ? Math.max(0, width) : defaultBorderWidthOf(item);
    }

    /**
     * 「显示边框」勾回来时恢复的粗细。只记在本次编辑里、不写进模板：
     * 模板里只认 borderWidth 一个字段（rtpf-render 会把不认识的键丢掉），
     * 多存一个 backup 字段既会在保存时污染 .rtpf，也容易和真值不同步。
     */
    var lastBorderWidth = {};

    /**
     * 画布元素的叠放基准层级。
     * 叠放顺序只认「层级列表」（state.doc.elements 的下标）：renderPage 给每个节点写 z-index = 基准 + 下标。
     * 为什么不能靠 CSS 的 `.dsg-el{z-index:1}` + `.is-selected{z-index:2}`：所有元素同层级时顺序靠 DOM，
     * 可一旦选中，被选中的那个就跳到 2、压住其它全部——大控件（表格/矩形）一选中，里面的小控件既看不见也点不到。
     */
    var LAYER_Z_BASE = 10;

    function drawElement(item) {
        var node = document.createElement('div');
        node.className = 'dsg-el' + (isSelected(item.id) ? ' is-selected' : '') +
            (isSelected(item.id) && state.selectedIds.length > 1 ? ' is-multi' : '');
        node.setAttribute('data-id', item.id);
        node.setAttribute('data-type', item.type);
        node.style.cssText = elementCss(item);

        if (item.type === 'line') {
            node.style.height = '0';
            node.style.top = (item.y + item.h / 2) + 'mm';
            node.style.borderTop = borderWidthOf(item) + 'mm ' + borderStyleOf(item) + ' ' + (item.borderColor || '#9aa3af');
        } else if (item.type === 'rect') {
            node.style.border = borderWidthOf(item) + 'mm ' + borderStyleOf(item) + ' ' + (item.borderColor || '#9aa3af');
            node.style.borderRadius = '1mm';
        } else if (item.type === 'image') {
            node.innerHTML = '<span style="display:flex;align-items:center;justify-content:center;width:100%;height:100%;' +
                'background:#f1f5f9;color:#94a3b8;font-size:9pt;">图片 ' +
                engine.escapeHtml(item.binding || item.src || '') + '</span>';
        } else if (item.type === 'qrcode' || item.type === 'barcode') {
            // 设计器里没有真实参数值，用「参数默认值」当预览数据：绑了数据源的二维码才会显示成真实长相，
            // 而不是永远一张 123456 的占位图（绑没绑上就看不出来了）。
            // 取不到内容时仍退化成 "123456"：否则后端直接 400，画布上只剩一个破图标，
            // 分不清是「还没填」还是「渲染坏了」。
            var canvasData = engine.sampleData(state.doc || {});
            var codeItem = engine.barcodeContent(item, canvasData) ? item
                : Object.assign({}, item, { content: '123456', source: '' });
            var barcodeImg = document.createElement('img');
            barcodeImg.className = 'rtpf-barcode dsg-barcode';
            barcodeImg.src = engine.barcodeUrl(codeItem, canvasData);
            barcodeImg.alt = '';
            // 不设 false 的话，图片会被浏览器当成「可单独拖拽的素材」抢走指针事件
            barcodeImg.draggable = false;
            // 一维码要和打印结果一致地横向撑满（拉伸由后端 SVG 的 preserveAspectRatio="none" 负责），
            // 二维码用 contain 保持方正；两者都不裁切
            barcodeImg.style.cssText = 'display:block;width:100%;height:100%;pointer-events:none;object-fit:' +
                (engine.oneDimension(item.kind) ? 'fill' : 'contain') + ';';
            node.appendChild(barcodeImg);
            node.style.overflow = 'hidden';
        } else if (item.type === 'table') {
            var html = '<table><thead><tr>';
            (item.columns || []).forEach(function (column) {
                html += '<th style="width:' + column.width + 'mm;text-align:' + column.align + ';height:' +
                    item.headerHeight + 'mm;">' + engine.escapeHtml(column.title) + '</th>';
            });
            html += '</tr></thead><tbody>';
            for (var row = 0; row < 3; row++) {
                html += '<tr>';
                (item.columns || []).forEach(function (column) {
                    html += '<td style="height:' + item.rowHeight + 'mm;text-align:' + column.align + ';color:#94a3b8;">' +
                        engine.escapeHtml(column.field) + '</td>';
                });
                html += '</tr>';
            }
            html += '</tbody></table>';
            node.innerHTML = html;
            node.style.overflow = 'hidden';
        } else if (item.type === 'field') {
            node.textContent = '{{' + (item.binding || '参数') + '}}';
            node.style.color = '#2563eb';
            node.style.background = 'rgba(37, 99, 235, .06)';
        } else if (item.type === 'pageinfo') {
            node.textContent = item.text === 'total' ? '共 N 页' : '第 N 页';
            node.style.color = '#2563eb';
        } else {
            // 绑了数据源的文本在设计器里无法取真实值，用 {{参数名}} 占位提示，打印时替换
            node.textContent = item.source ? '{{' + item.source + '}}' : (item.text || '文本');
        }

        // 通用控件边框（rect/line 本身就用边框画图形，这里跳过，避免把 1mm 圆角矩形画成方框叠两层）
        var borderWidth = borderWidthOf(item);
        if (item.type !== 'line' && item.type !== 'rect' && borderWidth > 0) {
            node.style.border = borderWidth + 'mm ' + borderStyleOf(item) + ' ' + (item.borderColor || '#9aa3af');
            node.style.boxSizing = 'border-box';
        }

        if (item.id === state.selectedId) {
            // 条码/表格靠 overflow:hidden 裁切正文，但选中态要能画出手柄，所以这里强制放开
            node.style.overflow = 'visible';
            // 八个手柄：四角 + 四边；data-handle 决定拉伸方向（onPointerMove 里按含 n/s/e/w 判定）
            ['nw', 'n', 'ne', 'w', 'e', 'sw', 's', 'se'].forEach(function (handle) {
                var knob = document.createElement('span');
                knob.className = 'dsg-handle';
                knob.setAttribute('data-handle', handle);
                node.appendChild(knob);
            });
        }

        return node;
    }

    // 网格与页边距是纸面底纹：必须在元素之前插入，保证永远压在内容下面；
    // 两者都是 pointer-events:none，不会抢走元素/手柄的指针事件（见 print.css）。
    function drawGrid() {
        var grid = document.createElement('div');
        grid.className = 'bc-design-grid';
        return grid;
    }

    function drawMarginBox(config) {
        var box = document.createElement('div');
        box.className = 'bc-design-margin';
        var margin = config.margin || { top: 0, right: 0, bottom: 0, left: 0 };
        box.style.top = margin.top + 'mm';
        box.style.right = margin.right + 'mm';
        box.style.bottom = margin.bottom + 'mm';
        box.style.left = margin.left + 'mm';
        return box;
    }

    function renderPage() {
        var page = el('designPage');
        if (!page) {
            return;
        }
        var config = state.doc.page;
        var stage = el('designStage');
        // 重绘会清空纸面 DOM（高度瞬间塌成 0），滚动容器被浏览器夹回顶部：改个属性画布就跳回原点。
        // 这里先把滚动位置量下来，重绘完再接回去。
        var scrollLeft = stage ? stage.scrollLeft : 0;
        var scrollTop = stage ? stage.scrollTop : 0;
        // 纸面宽高按 mm 写死，不依赖容器宽度：容器尺寸为 0 时百分比元素会全部塌陷，绝对定位的 mm 不会
        page.style.width = config.width + 'mm';
        page.style.height = config.height + 'mm';
        page.innerHTML = '';

        if (state.grid) {
            page.appendChild(drawGrid());
        }
        page.appendChild(drawMarginBox(config));

        (state.doc.elements || []).forEach(function (item, index) {
            var node = drawElement(item);
            // 层级 = 列表下标：后加的在下标更大处，自然压在先加的上面；
            // 选中只改描边/手柄，不再抬层级（否则被选中的大控件会把里面的小控件盖死）。
            node.style.zIndex = String(LAYER_Z_BASE + index);
            page.appendChild(node);
        });

        // 纸面尺寸可能刚被「页面设置」改过：自动档要按新纸面重算比例，缩略图也要跟着重画
        syncAutoZoom();
        // 选中态是画在节点上的（.is-selected）：重绘后同步底部快捷条的可点状态
        syncQuickbar();
        // 左栏两个列表都受「画布内容 + 选中集」影响：重绘时一起同步，选中高亮才不会慢一拍
        renderElementList();
        renderParamList();
        // 接回滚动位置（重绘期间被夹到 0 了），顺带重画标尺：刻度是按「纸面相对视口」算的
        if (stage) {
            stage.scrollLeft = scrollLeft;
            stage.scrollTop = scrollTop;
        }
        scheduleRulerPaint();
    }

    /* ------------------------------------------------------------------ 坐标标尺 */

    // 标尺是「看图辅助」：不进 .rtpf、不进历史、不进 dirty。刻度按毫米，横尺原点对齐纸面左边缘、
    // 竖尺对齐上边缘；纸面滚动/缩放/换纸张时重画，所以刻度始终贴着纸边走。
    // 为什么用 canvas：22px 宽的窄条里要画几十条刻度加数字，用 DOM 节点会又重又对不齐像素。
    var RULER_STEPS = [1, 2, 5, 10, 20, 25, 50, 100, 200, 500]; // 主刻度候选（毫米）
    var RULER_LABEL_GAP = 44; // 相邻两个数字之间至少留这么多屏幕像素，不然数字会叠在一起
    var rulerCursorMm = null; // 指针处的毫米坐标；指针在纸外或没进画布时为 null
    var rulerPaintFrame = 0;
    var rulerOverlayFrame = 0;

    function rulerRound(value) {
        return Math.round(value * 10) / 10;
    }

    /** 主刻度间隔：缩放越小间隔越大（0.2 倍时一个数字要管 100mm），放大后细到 1mm */
    function rulerStepMm(pxPerMm) {
        for (var i = 0; i < RULER_STEPS.length; i++) {
            if (RULER_STEPS[i] * pxPerMm >= RULER_LABEL_GAP) {
                return RULER_STEPS[i];
            }
        }
        return RULER_STEPS[RULER_STEPS.length - 1];
    }

    /** canvas 按「CSS 像素 × dpr」设尺寸，再整体缩放坐标系：高分屏上刻度线才不会糊成两像素 */
    function rulerSurface(host) {
        var canvas = host.querySelector('canvas');
        if (!canvas) {
            return null;
        }
        var width = host.clientWidth;
        var height = host.clientHeight;
        if (width <= 0 || height <= 0) {
            return null;
        }
        var dpr = window.devicePixelRatio || 1;
        var pixelWidth = Math.round(width * dpr);
        var pixelHeight = Math.round(height * dpr);
        if (canvas.width !== pixelWidth || canvas.height !== pixelHeight) {
            canvas.width = pixelWidth;
            canvas.height = pixelHeight;
        }
        var ctx = canvas.getContext ? canvas.getContext('2d') : null;
        if (!ctx) {
            return null;
        }
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        ctx.clearRect(0, 0, width, height);
        return { ctx: ctx, width: width, height: height };
    }

    /**
     * 画一条尺子。originPx = 纸面左（上）边缘在尺子坐标系里的像素位置（跟着滚动量走）；
     * pxPerMm = 当前缩放比例下 1mm 的像素数（= 纸面 rect 边长 / 纸面毫米数）；pageMm = 纸面尺寸。
     */
    function paintRuler(host, vertical, originPx, pxPerMm, pageMm) {
        var surface = rulerSurface(host);
        if (!surface || !isFinite(pxPerMm) || pxPerMm <= 0 || !isFinite(pageMm) || pageMm <= 0) {
            return;
        }
        var ctx = surface.ctx;
        var width = surface.width;
        var height = surface.height;

        // 底色：纸外深、纸面区间浅，一眼能看出纸从哪儿开始到哪儿结束
        ctx.fillStyle = '#20252d';
        ctx.fillRect(0, 0, width, height);
        ctx.fillStyle = '#2b323c';
        if (vertical) {
            ctx.fillRect(0, originPx, width, pageMm * pxPerMm);
        } else {
            ctx.fillRect(originPx, 0, pageMm * pxPerMm, height);
        }

        var major = rulerStepMm(pxPerMm);
        var minor = major >= 5 ? major / 5 : major / 2;
        ctx.font = '9px ui-monospace, SFMono-Regular, Consolas, monospace';
        ctx.textBaseline = 'middle';

        // 纸面末边缘封一条亮线：翻页/放大后纸边常被滚动条切在外面，有这条线才知道边界在哪
        ctx.beginPath();
        ctx.strokeStyle = '#3d4653';
        var edge = Math.round(originPx + pageMm * pxPerMm) + 0.5;
        if (vertical) {
            ctx.moveTo(0, edge);
            ctx.lineTo(width, edge);
        } else {
            ctx.moveTo(edge, 0);
            ctx.lineTo(edge, height);
        }
        ctx.stroke();

        var ticks = Math.floor(pageMm / minor + 1e-6);
        for (var i = 0; i <= ticks; i++) {
            var mm = i * minor;
            var pos = Math.round(originPx + mm * pxPerMm) + 0.5;
            if (pos < -2 || pos > (vertical ? height : width) + 2) {
                continue;
            }
            var isMajor = Math.abs(mm / major - Math.round(mm / major)) < 1e-6;
            var length = isMajor ? 9 : 4;
            ctx.beginPath();
            ctx.strokeStyle = isMajor ? '#8b95a5' : '#5a6472';
            if (vertical) {
                ctx.moveTo(width - length, pos);
                ctx.lineTo(width, pos);
            } else {
                ctx.moveTo(pos, height - length);
                ctx.lineTo(pos, height);
            }
            ctx.stroke();
            if (!isMajor) {
                continue;
            }
            ctx.fillStyle = '#b3bcc9';
            var label = String(Math.round(mm));
            if (vertical) {
                // 竖尺数字沿刻度方向竖排：22px 宽的条里横排数字会挤成一团
                ctx.save();
                ctx.translate(width - 12, pos - 3);
                ctx.rotate(-Math.PI / 2);
                ctx.textAlign = 'left';
                ctx.fillText(label, 0, 0);
                ctx.restore();
            } else {
                ctx.textAlign = 'left';
                ctx.fillText(label, pos + 3, (height - 9) / 2);
            }
        }
    }

    /** 重画两条尺子：纸面滚动、缩放、换纸张、窗口尺寸变化之后都要来一次 */
    function drawRulers() {
        var pageEl = el('designPage');
        var rulerH = el('designRulerH');
        var rulerV = el('designRulerV');
        if (!pageEl || !rulerH || !rulerV) {
            return;
        }
        var pageRect = pageEl.getBoundingClientRect();
        var rectH = rulerH.getBoundingClientRect();
        var rectV = rulerV.getBoundingClientRect();
        var page = state.doc.page;
        if (pageRect.width <= 0 || pageRect.height <= 0 || rectH.width <= 0 || rectV.height <= 0) {
            return;
        }
        // 横尺只看水平、竖尺只看垂直：两个方向各自按自己的 rect 换算，非等比缩放下也能对齐纸边
        paintRuler(rulerH, false, pageRect.left - rectH.left, pageRect.width / page.width, page.width);
        paintRuler(rulerV, true, pageRect.top - rectV.top, pageRect.height / page.height, page.height);
        syncRulerOverlays();
    }

    /** 选中范围高亮带 + 指针十字线 + 左下角读数：只跟「选中/指针」走，不重画 canvas，拖动时逐帧都便宜 */
    function syncRulerOverlays() {
        var pageEl = el('designPage');
        var rulerH = el('designRulerH');
        var rulerV = el('designRulerV');
        if (!pageEl || !rulerH || !rulerV) {
            return;
        }
        var pageRect = pageEl.getBoundingClientRect();
        var rectH = rulerH.getBoundingClientRect();
        var rectV = rulerV.getBoundingClientRect();
        var page = state.doc.page;
        if (pageRect.width <= 0 || pageRect.height <= 0) {
            return;
        }
        var originX = pageRect.left - rectH.left;
        var originY = pageRect.top - rectV.top;
        var pxPerMmX = pageRect.width / page.width;
        var pxPerMmY = pageRect.height / page.height;

        var bounds = state.selectedIds.length ? selectionBounds(selectedItems()) : null;
        if (bounds && (!isFinite(bounds.left) || !isFinite(bounds.right))) {
            bounds = null;
        }
        placeRulerBand(el('designRulerHBand'), false, bounds ? bounds.left : null, bounds ? bounds.right : null, originX, pxPerMmX);
        placeRulerBand(el('designRulerVBand'), true, bounds ? bounds.top : null, bounds ? bounds.bottom : null, originY, pxPerMmY);

        // 指针读数只在「进过纸面」时有值：纸外显示「—」，不要留旧数字误导人
        placeRulerCursor(el('designRulerHCursor'), false, rulerCursorMm ? originX + rulerCursorMm.x * pxPerMmX : null);
        placeRulerCursor(el('designRulerVCursor'), true, rulerCursorMm ? originY + rulerCursorMm.y * pxPerMmY : null);
        renderCoordReadout();
    }

    function placeRulerBand(node, vertical, fromMm, toMm, originPx, pxPerMm) {
        if (!node) {
            return;
        }
        if (fromMm === null || !isFinite(fromMm) || !isFinite(toMm)) {
            node.style.display = 'none';
            return;
        }
        var from = originPx + fromMm * pxPerMm;
        var to = originPx + toMm * pxPerMm;
        node.style.display = 'block';
        if (vertical) {
            node.style.top = from + 'px';
            node.style.height = Math.max(2, to - from) + 'px';
        } else {
            node.style.left = from + 'px';
            node.style.width = Math.max(2, to - from) + 'px';
        }
    }

    function placeRulerCursor(node, vertical, pos) {
        if (!node) {
            return;
        }
        if (pos === null || !isFinite(pos)) {
            node.style.display = 'none';
            return;
        }
        node.style.display = 'block';
        if (vertical) {
            node.style.top = pos + 'px';
        } else {
            node.style.left = pos + 'px';
        }
    }

    /** 左下角读数（毫米，一位小数）：标尺上只有整数刻度，真要量 12.5mm 得看这里 */
    function renderCoordReadout() {
        var x = el('designCoordX');
        var y = el('designCoordY');
        if (!x || !y) {
            return;
        }
        x.textContent = rulerCursorMm ? rulerRound(rulerCursorMm.x).toFixed(1) : '—';
        y.textContent = rulerCursorMm ? rulerRound(rulerCursorMm.y).toFixed(1) : '—';
    }

    /** 指针在纸面上的毫米坐标；在纸外（或纸面还没渲染出来）返回 null */
    function cursorMmFromEvent(event) {
        var pageEl = el('designPage');
        if (!pageEl) {
            return null;
        }
        var rect = pageEl.getBoundingClientRect();
        var page = state.doc.page;
        if (rect.width <= 0 || rect.height <= 0) {
            return null;
        }
        var x = (event.clientX - rect.left) / (rect.width / page.width);
        var y = (event.clientY - rect.top) / (rect.height / page.height);
        if (x < 0 || y < 0 || x > page.width || y > page.height) {
            return null;
        }
        return { x: x, y: y };
    }

    function scheduleRulerOverlaySync() {
        if (rulerOverlayFrame) {
            return;
        }
        rulerOverlayFrame = window.requestAnimationFrame(function () {
            rulerOverlayFrame = 0;
            syncRulerOverlays();
        });
    }

    function scheduleRulerPaint() {
        if (rulerPaintFrame) {
            return;
        }
        rulerPaintFrame = window.requestAnimationFrame(function () {
            rulerPaintFrame = 0;
            drawRulers();
        });
    }

    function bindRulers() {
        var wrap = document.querySelector('.bc-design-stage-wrap');
        if (!wrap) {
            return;
        }
        // 挂在整块机架上（不是只有滚动区）：指针扫到尺子上时十字线也要跟着走
        wrap.addEventListener('pointermove', function (event) {
            rulerCursorMm = cursorMmFromEvent(event);
            scheduleRulerOverlaySync();
        });
        wrap.addEventListener('pointerleave', function () {
            rulerCursorMm = null;
            scheduleRulerOverlaySync();
        });
        // 滚动 = 纸面在尺子坐标系里位移，刻度要重画（rAF 节流，一次滚动只画一帧）
        var stage = el('designStage');
        if (stage) {
            stage.addEventListener('scroll', scheduleRulerPaint, { passive: true });
        }
    }

    /* ------------------------------------------------------------------ 画布缩放 / 缩略图 */

    // 缩放只改 #designPage 的 CSS zoom，元素坐标/尺寸始终是毫米：拖拽换算读的是
    // getBoundingClientRect()（缩放后 rect 跟着变），所以 onPointerMove 不需要再除一次比例，
    // 写回 .rtpf 的也仍然是毫米 —— 缩放纯粹是「看图」，不进 dirty、不进历史。
    var ZOOM_MIN = 0.2;
    var ZOOM_MAX = 8; // 800%：30×15 价签这类小纸面要放到能看清字号，1 倍上限等于永远「不适配」
    var MM_PX = 96 / 25.4; // 100% 缩放下 1mm 等于多少 CSS px（96dpi）
    var MINIMAP_MAX = 132; // 缩略图长边上限（px）

    function clampZoom(value) {
        return Math.min(ZOOM_MAX, Math.max(ZOOM_MIN, Math.round(value * 100) / 100));
    }

    /**
     * 缩放步长随比例放大：小比例时 0.1 一格刚好，放到 300% 以上还按 0.1 走要按几十次才动一下。
     * 和 AntV X6 / Figma 的滚轮缩放一样，比例越大步长越大。
     */
    function zoomStep() {
        if (state.zoom >= 4) {
            return 0.5;
        }
        if (state.zoom >= 1.5) {
            return 0.25;
        }
        return 0.1;
    }

    /** 当前纸面在 100% 缩放下占多少 CSS px */
    function pageSizePx() {
        return {
            width: state.doc.page.width * MM_PX,
            height: state.doc.page.height * MM_PX
        };
    }

    /**
     * 滚动条宽度（探针量一次就缓存）：`overflow:auto` 的滚动条只在真的溢出后才出现，
     * 而「算可用宽度」的那一刻它还没出现 —— 宽度档必然纵向溢出，必须提前把这份宽度扣掉，
     * 否则纸面正好宽出 15px，右边冒一条谁也没要的横向滚动条。
     */
    var scrollbarW = -1;

    function scrollbarWidth(stage) {
        if (scrollbarW >= 0) {
            return scrollbarW;
        }
        if (!stage) {
            return 0;
        }
        var probe = document.createElement('div');
        probe.style.cssText = 'position:absolute;top:0;left:0;width:60px;height:60px;overflow:scroll;visibility:hidden;pointer-events:none';
        stage.appendChild(probe);
        scrollbarW = Math.max(0, probe.offsetWidth - probe.clientWidth);
        stage.removeChild(probe);
        return scrollbarW;
    }

    /**
     * 画布可视内容区的真实像素尺寸：offsetWidth/Height 减边框与内边距。
     * 不用 clientWidth/clientHeight —— 那两个值随「当前有没有滚动条」变，
     * 上一个比例留下的滚动条会把可用宽高各吃掉一条，切档时比例就莫名偏小 2%。
     */
    function stageContentBox() {
        var stage = el('designStage');
        if (!stage) {
            return null;
        }
        var cs = window.getComputedStyle(stage);
        var px = function (value) {
            var n = parseFloat(value);
            return isNaN(n) ? 0 : n;
        };
        return {
            stage: stage,
            width: Math.max(0, stage.offsetWidth - px(cs.borderLeftWidth) - px(cs.borderRightWidth) -
                px(cs.paddingLeft) - px(cs.paddingRight)),
            height: Math.max(0, stage.offsetHeight - px(cs.borderTopWidth) - px(cs.borderBottomWidth) -
                px(cs.paddingTop) - px(cs.paddingBottom))
        };
    }

    /**
     * 自动档专用的夹取：向下取整到 0.5%，不用 clampZoom 的四舍五入。
     * 0.4266 进到 0.43 就是纸面多出 2px、顶出一条纵向滚动条（滚动条一出现，右边又被吃掉 15px）；
     * 向下取整最多少用 0.5%（A4 上不到 6px），肉眼看不出来，但绝不会出滚动条。
     */
    function clampFit(value) {
        return Math.min(ZOOM_MAX, Math.max(ZOOM_MIN, Math.floor(value * 200) / 200));
    }

    /**
     * 自动档比例（两档，语义和「预览」里的同名按钮保持一致）。
     * 'page' 适应整页 —— 整张纸完整落进可视区，**两个方向都算**：大纸缩下来（A4 横向 → 0.8 左右）、
     *   小纸放大上去（30×15 价签 → 7 倍上下）。这是各家画布编辑器的统一语义（AntV X6 的 zoomToFit
     *   就是「使内容充满视口」，上限只由 maxScale 兜底），不做「最多 100%」的裁切 —— 那样小标签
     *   永远只有巴掌大，字号、对齐都要靠猜，反而没法设计。
     * 'width' 适应宽度 —— 只让纸面横向铺满，纵向多出来的部分靠滚动。A4 纵向在宽屏上「整页」只有约
     *   55%，连字号都看不清；要看清楚又不手动缩，就用这一档（和预览默认档同一取舍）。
     */
    function fitZoom(mode) {
        var size = pageSizePx();
        var box = stageContentBox();
        if (!box || size.width <= 0 || size.height <= 0) {
            return 1;
        }
        // 再让 1px：纸面和可视区严丝合缝时，亚像素舍入就会顶出一条滚动条
        var availW = box.width - 1;
        var availH = box.height - 1;
        if (availW <= 0) {
            return 1;
        }
        if (mode === 'width') {
            // 宽度档只铺满横向，纵向一定溢出：纵向滚动条必然会占一条，先扣掉它
            return clampFit((availW - scrollbarWidth(box.stage)) / size.width);
        }
        if (availH <= 0) {
            return 1;
        }
        return clampFit(Math.min(availW / size.width, availH / size.height));
    }

    /** 把当前比例写进纸面样式，并同步工具栏文字/按钮与缩略图 */
    function applyZoom() {
        var page = el('designPage');
        if (!page) {
            return;
        }
        page.style.zoom = state.zoom;
        // 网格线、边距框、选中虚线和八个缩放手柄都是「屏幕 1px / 8px 级」的装饰，整体缩放会跟着变粗变大
        // （小标签放到 7 倍，手柄能有 60px），这里把比例的倒数传给 CSS，用 calc(Npx * var(--bc-inv)) 反算回去
        page.style.setProperty('--bc-zoom', state.zoom);
        page.style.setProperty('--bc-inv', 1 / state.zoom);
        if (!page.style.zoom) {
            // 老内核（Firefox < 126）没有 zoom：退回 transform，能看清但滚动范围仍按 100% 算，
            // 极端放大时要靠滚动条拖，属于可接受的降级
            page.style.transform = 'scale(' + state.zoom + ')';
            page.style.transformOrigin = 'top left';
        }

        var text = el('designZoomText');
        if (text) {
            text.textContent = Math.round(state.zoom * 100) + '%';
        }
        var out = el('designZoomOut');
        if (out) {
            out.disabled = state.zoom <= ZOOM_MIN + 0.0001;
        }
        var zin = el('designZoomIn');
        if (zin) {
            zin.disabled = state.zoom >= ZOOM_MAX - 0.0001;
        }
        // 两档自动档各自独立高亮：亮着的那档就是「现在按哪个方向自动算」
        var fit = el('designZoomFit');
        if (fit) {
            fit.classList.toggle('is-on', state.zoomFit === 'page');
            fit.setAttribute('aria-pressed', state.zoomFit === 'page' ? 'true' : 'false');
        }
        var fitWidth = el('designZoomWidth');
        if (fitWidth) {
            fitWidth.classList.toggle('is-on', state.zoomFit === 'width');
            fitWidth.setAttribute('aria-pressed', state.zoomFit === 'width' ? 'true' : 'false');
        }
        renderMinimap();
        // 比例一变，纸面每毫米占的像素也变了：标尺刻度必须重排（缩放后立即读，不能等 rAF，否则会抖一帧）
        drawRulers();
    }

    /** 自动档（「适应整页 / 适应宽度」亮着）每次重算比例；手动档只刷新缩略图，不动用户调好的比例 */
    function syncAutoZoom() {
        if (state.zoomFit) {
            state.zoom = fitZoom(state.zoomFit);
        }
        applyZoom();
    }

    /**
     * 切到某个比例。fitMode = 'page' / 'width' 表示进入对应自动档，'' 表示手动（± / 滚轮）。
     * 带 anchorX/anchorY（Ctrl+滚轮）时保持指针下的纸面位置不动，
     * 缩放看上去是「以鼠标为中心」，而不是纸面左上角乱跑。
     */
    function setZoom(value, fitMode, anchorX, anchorY) {
        var page = el('designPage');
        var stage = el('designStage');
        // 自动档的数值是 fitZoom 已经按可视区「向下取整」算好的，这里不能再走 clampZoom 的四舍五入：
        // 0.735 进到 0.74 就是纸面高 2px、立刻顶出一条纵向滚动条（横向同理多 15px）。
        var isFit = fitMode === 'page' || fitMode === 'width';
        var target = isFit ? clampFit(value) : clampZoom(value);
        state.zoomFit = isFit ? fitMode : '';
        if (!page || !stage) {
            state.zoom = target;
            applyZoom();
            return;
        }
        var before = page.getBoundingClientRect();
        var anchor = null;
        if (anchorX !== undefined && anchorY !== undefined && before.width > 0 && before.height > 0) {
            anchor = {
                fx: (anchorX - before.left) / before.width,
                fy: (anchorY - before.top) / before.height,
                x: anchorX,
                y: anchorY
            };
        }
        state.zoom = target;
        applyZoom();
        if (anchor) {
            var after = page.getBoundingClientRect();
            // 补偿滚动：让锚点缩放后仍落在原来的屏幕位置（画布是滚动容器，改 scrollLeft/Top 即生效）
            stage.scrollLeft += (after.left + anchor.fx * after.width) - anchor.x;
            stage.scrollTop += (after.top + anchor.fy * after.height) - anchor.y;
        }
        updateMinimapView();
    }

    function minimapSheetSize() {
        var page = state.doc.page;
        var ratio = page.width / page.height;
        if (!isFinite(ratio) || ratio <= 0) {
            return { width: MINIMAP_MAX, height: MINIMAP_MAX };
        }
        return ratio >= 1
            ? { width: MINIMAP_MAX, height: Math.round(MINIMAP_MAX / ratio) }
            : { width: Math.round(MINIMAP_MAX * ratio), height: MINIMAP_MAX };
    }

    /** 重画右下角缩略图：纸面色块 + 元素小方块（内容已经小到看不清，只用色块表示位置） */
    function renderMinimap() {
        var sheet = el('designMinimapSheet');
        if (!sheet) {
            return;
        }
        var size = minimapSheetSize();
        sheet.style.width = size.width + 'px';
        sheet.style.height = size.height + 'px';

        var page = state.doc.page;
        var html = '';
        (state.doc.elements || []).forEach(function (item) {
            var width = (item.w / page.width) * 100;
            var height = (item.h / page.height) * 100;
            html += '<i class="bc-design-minimap-el" data-type="' + engine.escapeHtml(item.type) +
                '" style="left:' + ((item.x / page.width) * 100).toFixed(2) +
                '%;top:' + ((item.y / page.height) * 100).toFixed(2) +
                '%;width:' + Math.max(width, 1.2).toFixed(2) +
                '%;height:' + Math.max(height, 1.2).toFixed(2) + '%;"></i>';
        });
        // 可视区框最后追加，保证压在色块上面
        sheet.innerHTML = html + '<span class="bc-design-minimap-view" id="designMinimapView"></span>';
        updateMinimapView();
    }

    /** 可视区框：纸面与画布可视矩形的交集，换算成纸面百分比 */
    function updateMinimapView() {
        var stage = el('designStage');
        var pageEl = el('designPage');
        var view = el('designMinimapView');
        if (!stage || !pageEl || !view) {
            return;
        }
        var pageRect = pageEl.getBoundingClientRect();
        var stageRect = stage.getBoundingClientRect();
        if (pageRect.width <= 0 || pageRect.height <= 0) {
            return;
        }
        var left = Math.max(pageRect.left, stageRect.left);
        var top = Math.max(pageRect.top, stageRect.top);
        var right = Math.min(pageRect.right, stageRect.right);
        var bottom = Math.min(pageRect.bottom, stageRect.bottom);
        if (right <= left || bottom <= top) {
            // 放大后把纸面拖出了可视区：藏框，别画成负宽度
            view.style.display = 'none';
            return;
        }
        var x0 = Math.min(1, Math.max(0, (left - pageRect.left) / pageRect.width));
        var y0 = Math.min(1, Math.max(0, (top - pageRect.top) / pageRect.height));
        var x1 = Math.min(1, Math.max(0, (right - pageRect.left) / pageRect.width));
        var y1 = Math.min(1, Math.max(0, (bottom - pageRect.top) / pageRect.height));
        view.style.display = 'block';
        view.style.left = (x0 * 100).toFixed(2) + '%';
        view.style.top = (y0 * 100).toFixed(2) + '%';
        view.style.width = ((x1 - x0) * 100).toFixed(2) + '%';
        view.style.height = ((y1 - y0) * 100).toFixed(2) + '%';
    }

    /** 缩略图拖拽 = 平移画布：让鼠标点对应的纸面位置落到可视区中央 */
    function panFromMinimap(event) {
        var sheet = el('designMinimapSheet');
        var stage = el('designStage');
        var page = el('designPage');
        if (!sheet || !stage || !page) {
            return;
        }
        var sheetRect = sheet.getBoundingClientRect();
        if (sheetRect.width <= 0 || sheetRect.height <= 0) {
            return;
        }
        var fx = Math.min(1, Math.max(0, (event.clientX - sheetRect.left) / sheetRect.width));
        var fy = Math.min(1, Math.max(0, (event.clientY - sheetRect.top) / sheetRect.height));
        var pageRect = page.getBoundingClientRect();
        var stageRect = stage.getBoundingClientRect();
        // 纸面左上角相对滚动内容的偏移 = 它在可视区里的位置 + 当前滚动量
        var originX = stage.scrollLeft + (pageRect.left - stageRect.left);
        var originY = stage.scrollTop + (pageRect.top - stageRect.top);
        stage.scrollLeft = originX + fx * pageRect.width - stage.clientWidth / 2;
        stage.scrollTop = originY + fy * pageRect.height - stage.clientHeight / 2;
        updateMinimapView();
    }

    function bindZoomAndMinimap() {
        var out = el('designZoomOut');
        if (out) {
            out.addEventListener('click', function () { setZoom(state.zoom - zoomStep(), ''); });
        }
        var zin = el('designZoomIn');
        if (zin) {
            zin.addEventListener('click', function () { setZoom(state.zoom + zoomStep(), ''); });
        }
        var fit = el('designZoomFit');
        if (fit) {
            fit.addEventListener('click', function () { setZoom(fitZoom('page'), 'page'); });
        }
        var fitWidth = el('designZoomWidth');
        if (fitWidth) {
            fitWidth.addEventListener('click', function () { setZoom(fitZoom('width'), 'width'); });
        }

        var stage = el('designStage');
        if (stage) {
            // Ctrl/⌘ + 滚轮 = 缩放（普通滚轮仍然只滚动，别抢用户的滚动操作）
            stage.addEventListener('wheel', function (event) {
                if (!event.ctrlKey && !event.metaKey) {
                    return;
                }
                event.preventDefault();
                setZoom(state.zoom + (event.deltaY > 0 ? -zoomStep() : zoomStep()), '', event.clientX, event.clientY);
            }, { passive: false });
            stage.addEventListener('scroll', updateMinimapView, { passive: true });
        }

        var host = el('designMinimap');
        if (host) {
            host.addEventListener('pointerdown', function (event) {
                if (event.button !== 0) {
                    return;
                }
                event.preventDefault();
                panFromMinimap(event);
                host.classList.add('is-dragging');
                if (host.setPointerCapture) {
                    try {
                        host.setPointerCapture(event.pointerId);
                    } catch (e) {
                        /* 指针已释放的内核会抛，拖动仍靠下面的 pointermove 兜底 */
                    }
                }
            });
            host.addEventListener('pointermove', function (event) {
                if (!host.classList.contains('is-dragging')) {
                    return;
                }
                event.preventDefault();
                panFromMinimap(event);
            });
            ['pointerup', 'pointercancel'].forEach(function (name) {
                host.addEventListener(name, function () {
                    host.classList.remove('is-dragging');
                });
            });
        }

        window.addEventListener('resize', function () {
            syncAutoZoom();
            updateMinimapView();
        });

        // 画布自己的盒子变了（后台 iframe 从隐藏变可见、页签切换、侧栏收起、主区被挤窄）时窗口尺寸没变，
        // window.resize 不会触发 —— 只靠它的话自动档会一直停在「按旧尺寸算出来的比例」上。
        // 观察机架而不是画布：画布的滚动条有无不影响机架尺寸，不会自己触发自己。
        var wrap = document.querySelector('.bc-design-stage-wrap');
        if (wrap && typeof window.ResizeObserver === 'function') {
            var fitFrame = 0;
            var observer = new window.ResizeObserver(function () {
                if (fitFrame) {
                    return;
                }
                fitFrame = window.requestAnimationFrame(function () {
                    fitFrame = 0;
                    syncAutoZoom();
                    updateMinimapView();
                });
            });
            observer.observe(wrap);
        }
    }

    /* ------------------------------------------------------------------ 属性面板 */


    function fieldHtml(label, id, value, type, step) {
        return '<label class="bc-print-field"><span>' + label + '</span>' +
            '<input type="' + (type || 'text') + '" class="form-control" id="' + id + '" value="' +
            engine.escapeHtml(value) + '"' + (step ? ' step="' + step + '"' : '') + ' /></label>';
    }

    function selectHtml(label, id, value, options) {
        var html = '<label class="bc-print-field"><span>' + label + '</span><select class="form-select" id="' + id + '">';
        options.forEach(function (option) {
            html += '<option value="' + option[0] + '"' + (String(value) === String(option[0]) ? ' selected' : '') + '>' +
                engine.escapeHtml(option[1]) + '</option>';
        });
        return html + '</select></label>';
    }

    // 码制键名与后端 /api/print/barcode 的 kind 一一对应（后端是唯一真源，这里只是界面 label）。
    // 改这里之前先确认后端 PrintBarcode 支持，否则前端选得出、后端出不了图。
    var ENCODE_KINDS = [
        ['qr', '二维码（QR）'],
        ['datamatrix', 'Data Matrix'],
        ['aztec', 'Aztec'],
        ['pdf417', 'PDF417'],
        ['code128', 'Code 128'],
        ['code39', 'Code 39'],
        ['code93', 'Code 93'],
        ['ean13', 'EAN-13'],
        ['ean8', 'EAN-8'],
        ['upca', 'UPC-A'],
        ['itf', 'ITF（交叉二五码）'],
        ['codabar', 'Codabar']
    ];

    /** 属性面板里的整数夹取：越界贴边，非法值回 NaN 让调用方忽略（与拖动时的取整规则一致） */
    function clampInteger(raw, min, max) {
        var value = parseInt(raw, 10);
        if (!isFinite(value)) {
            return NaN;
        }
        return Math.min(max, Math.max(min, value));
    }

    // 属性面板按「元素 / 位置与尺寸 / 字体 / 内容 / 数据绑定 / 条码 / 表格」分组，
    // 分组只是包一层 .bc-design-props-group（标题 + 虚线分隔），字段 id 与 bindProps 全部保持不变。
    var PROP_TYPE_LABELS = {
        text: '文本', field: '字段', line: '线条', rect: '矩形',
        image: '图片', table: '表格', qrcode: '二维码', barcode: '条形码', pageinfo: '页码'
    };

    // 上一轮属性面板画的是哪个（哪几个）元素：同一个元素重绘时保留滚动位置，换元素才回到顶部
    var propsOwnerKey = '';

    function renderProps() {
        var container = el('designProps');
        var item = selected();
        // 滚动容器是外层的 aside.bc-design-props（#designProps 自己没有 overflow，
        // 直接写它的 scrollTop 不起作用），所以这里先量后还原。
        var panel = container.closest ? container.closest('.bc-design-props') : null;
        // 只有「换了选中元素」才把面板滚回顶部：改属性 → markDirty → renderProps 也会走到这里，
        // 如果每次都归零，用户滚到下面几组字段里改一个值，面板立刻跳回最上面的「类型」那一行。
        var ownerKey = item ? state.selectedIds.join(',') : '';
        var keepScroll = ownerKey === propsOwnerKey && panel ? panel.scrollTop : 0;
        propsOwnerKey = ownerKey;

        if (!item) {
            container.innerHTML = '<p class="bc-design-tip">未选中元素。点击画布上的元素后可在这里调整坐标、尺寸、字体与内容；' +
                '拖动元素本体改位置，拖八个蓝色手柄改大小。</p>';
            return;
        }

        var html = '';
        if (state.selectedIds.length > 1) {
            // 多选时属性面板只有「边框」那一组会作用到全部选中元素（整份模板统一去边框是常见诉求），
            // 其余字段只对最后点中的那个生效，不写清楚用户会以为改字号没反应
            html += '<p class="bc-design-tip bc-design-multi-tip">已选中 ' + state.selectedIds.length +
                ' 个元素：「边框」那一组会作用到全部选中元素，其余属性只作用于最后点中的这个；' +
                '对齐/分布/层级/复制请用底部快捷条或右键菜单。</p>';
        }
        html += '<div class="bc-design-props-group"><h5>元素</h5>' +
            '<label class="bc-print-field"><span>类型</span><input type="text" class="form-control" value="' +
            engine.escapeHtml(PROP_TYPE_LABELS[item.type] || item.type) + '" disabled /></label></div>';

        html += '<div class="bc-design-props-group"><h5>位置与尺寸（mm）</h5>' +
            '<div class="bc-design-props-row">' +
            fieldHtml('X', 'propX', item.x, 'number', '0.5') +
            fieldHtml('Y', 'propY', item.y, 'number', '0.5') +
            '</div><div class="bc-design-props-row">' +
            fieldHtml('宽', 'propW', item.w, 'number', '0.5') +
            fieldHtml('高', 'propH', item.h, 'number', '0.5') +
            '</div></div>';

        // 控件边框：rect/line 就是「用边框画的图形」，其余控件默认粗细 0（不画边框）。
        // 「显示边框」勾掉 = 粗细置 0，勾回来 = 恢复上一次的粗细；多选时这一组作用到全部选中元素。
        var borderWidth = borderWidthOf(item);
        var multiBorder = state.selectedIds.length > 1;
        html += '<div class="bc-design-props-group"><h5>边框' +
            (multiBorder ? '（作用于全部 ' + state.selectedIds.length + ' 个）' : '') + '</h5>' +
            '<label class="bc-print-check"><input type="checkbox" id="propBorderVisible"' +
            (borderWidth > 0 ? ' checked' : '') + ' /><span>显示边框（线条 / 矩形取消勾选等于隐藏）</span></label>' +
            '<div class="bc-design-props-row">' +
            fieldHtml('粗细 (mm)', 'propBorderWidth', borderWidth, 'number', '0.1') +
            selectHtml('样式', 'propBorderStyle', item.borderStyle || 'solid',
                [['solid', '实线'], ['dashed', '虚线'], ['dotted', '点线']]) +
            '</div>' +
            '<label class="bc-print-field"><span>颜色</span><input type="color" class="bc-design-color" id="propBorderColor" value="' +
            engine.escapeHtml(item.borderColor || '#9aa3af') + '" /></label></div>';

        if (item.type !== 'table' && item.type !== 'qrcode' && item.type !== 'barcode') {
            html += '<div class="bc-design-props-group"><h5>字体</h5>';
            html += '<div class="bc-design-props-row">' +
                fieldHtml('字号 (pt)', 'propFontSize', item.fontSize, 'number', '0.5') +
                selectHtml('对齐', 'propAlign', item.align, [['left', '左对齐'], ['center', '居中'], ['right', '右对齐']]) +
                '</div>';
            html += '<label class="bc-print-field"><span>颜色</span><input type="color" class="bc-design-color" id="propColor" value="' +
                engine.escapeHtml(item.color) + '" /></label>';
            html += '<label class="bc-print-check"><input type="checkbox" id="propBold"' +
                (item.bold ? ' checked' : '') + ' /><span>加粗</span></label>';
            html += '<label class="bc-print-check"><input type="checkbox" id="propItalic"' +
                (item.italic ? ' checked' : '') + ' /><span>斜体</span></label>';
            html += '</div>';
        }

        if (item.type === 'text') {
            html += '<div class="bc-design-props-group"><h5>内容</h5>' +
                '<label class="bc-print-field"><span>文本（支持 {{参数名}}）</span>' +
                '<textarea class="form-control" rows="3" id="propText">' + engine.escapeHtml(item.text) + '</textarea></label></div>';
        }

        if (item.type === 'field' || item.type === 'image') {
            var options = '<option value="">（未绑定）</option>';
            (state.doc.params || []).forEach(function (param) {
                options += '<option value="' + engine.escapeHtml(param.name) + '"' +
                    (item.binding === param.name ? ' selected' : '') + '>' +
                    engine.escapeHtml(param.label + ' · ' + param.name) + '</option>';
            });
            html += '<div class="bc-design-props-group"><h5>' + (item.type === 'field' ? '数据绑定' : '图片') + '</h5>';
            html += '<label class="bc-print-field"><span>绑定参数</span><select class="form-select" id="propBinding">' +
                options + '</select></label>';
            if (item.type === 'field') {
                html += '<label class="bc-print-field"><span>或直接写字面量</span><input type="text" class="form-control" id="propText" value="' +
                    engine.escapeHtml(item.text) + '" /></label>';
            } else {
                html += '<label class="bc-print-field"><span>或图片地址</span><input type="text" class="form-control" id="propSrc" value="' +
                    engine.escapeHtml(item.src) + '" /></label>';
            }
            html += '</div>';
        }

        if (item.type === 'pageinfo') {
            html += '<div class="bc-design-props-group"><h5>内容</h5>' +
                selectHtml('显示', 'propPageInfo', item.text === 'total' ? 'total' : 'index', [['index', '第 N 页'], ['total', '共 N 页']]) +
                '</div>';
        }

        if (item.type === 'qrcode' || item.type === 'barcode') {
            html += '<div class="bc-design-props-group"><h5>条码</h5>';
            // 条码内容允许写占位符：打印时由渲染内核用当前参数值替换，设计器里只能用占位内容预览
            html += selectHtml('码制', 'propKind', item.kind, ENCODE_KINDS);
            html += '<label class="bc-print-field"><span>内容（可写 {参数名}）</span>' +
                '<textarea class="form-control" rows="3" id="propContent" placeholder="如 {订单号}；留空时画布用 123456 占位预览">' +
                engine.escapeHtml(item.content) + '</textarea></label>';
            html += '<div class="bc-design-props-row">' +
                fieldHtml('码元像素 1-32', 'propScale', item.scale, 'number', '1') +
                fieldHtml('高度 px 1-600', 'propBarHeight', item.height, 'number', '1') +
                '</div>';
            html += '<div class="bc-design-props-row">' +
                '<label class="bc-print-field"><span>前景色</span><input type="color" class="bc-design-color" id="propForeground" value="' +
                engine.escapeHtml(item.foreground) + '" /></label>' +
                '<label class="bc-print-field"><span>背景色</span><input type="color" class="bc-design-color" id="propBackground" value="' +
                engine.escapeHtml(item.background) + '" /></label></div>';
            html += '</div>';
        }

        // 参数下拉：模板参数里没有、但元素上已经保存了 source 时（老模板/参数被删），
        // 必须把原值补进选项，否则 select 落回空项，用户一保存就把绑定冲掉。
        var paramOptions = (state.doc.params || []).map(function (param) {
            return [param.name, param.label + ' · ' + param.name];
        });
        if (item.source && !paramOptions.some(function (option) { return option[0] === item.source; })) {
            paramOptions.push([item.source, item.source + '（已保存，未在参数中）']);
        }

        if (item.type === 'table') {
            html += '<div class="bc-design-props-group"><h5>表格</h5>';
            html += selectHtml('数据来源（参数名）', 'propSource', item.source, [['', '（未绑定）']].concat(paramOptions));
            html += '<div class="bc-design-props-row">' +
                fieldHtml('行高', 'propRowHeight', item.rowHeight, 'number', '0.5') +
                fieldHtml('表头高', 'propHeaderHeight', item.headerHeight, 'number', '0.5') +
                '</div>';
            html += fieldHtml('字号 (pt)', 'propFontSize', item.fontSize, 'number', '0.5');
            html += '<label class="bc-print-check"><input type="checkbox" id="propShowHeader"' +
                (item.showHeader ? ' checked' : '') + ' /><span>显示表头</span></label>';
            // 列关系在模板里本来就是 JSON（[{title,field,width,align}]），这里不做文本域：
            // 竖线文本既要求用户记格式，也表达不了「对齐」和「上移/下移」，改由弹窗按行编辑（打开列设置）。
            var tableColumns = engine.normalizeColumns(item.columns);
            html += '<div class="bc-design-columns">' +
                '<div class="bc-design-columns-head">' +
                '<span>列（' + tableColumns.length + '）</span>' +
                '<button type="button" class="btn btn-outline-secondary btn-sm" id="propColumnEdit">列设置…</button>' +
                '</div>' +
                '<p class="bc-design-columns-sum">' + (tableColumns.length
                    ? engine.escapeHtml(tableColumns.map(function (column) {
                        return (column.title || column.field) + '·' + column.width + 'mm';
                    }).join('  '))
                    : '还没有列，点「列设置…」添加列名与字段') + '</p>' +
                '</div>';
            html += '</div>';
        }

        // 数据源下拉：字段（绑定参数）、图片、表格本来就有入口；文本/条码/二维码也允许直接选参数，
        // 布局元素（线条/矩形）没有可绑定的内容，不显示这一组。
        if (item.type === 'text' || item.type === 'qrcode' || item.type === 'barcode') {
            html += '<div class="bc-design-props-group"><h5>数据源</h5>' +
                selectHtml('数据源（参数名）', 'propSource', item.source, [['', '（不使用，按正文渲染）']].concat(paramOptions)) +
                '</div>';
        }

        html += '<p class="bc-design-tip">方向键微调位置（Shift 加大步长），Delete 删除元素；顶部「网格」按钮开关纸面网格。' +
            '被别的控件（大表格/矩形）盖住时，按住 Alt 点一下会往下一层选，也可以右键「选取下层元素」。</p>';
        container.innerHTML = html;
        if (panel) {
            panel.scrollTop = keepScroll;
        }
        bindProps(item);
    }

    function bindProps(item) {
        var bindNumber = function (id, key, parse) {
            var node = el(id);
            if (!node) { return; }
            node.addEventListener('change', function () {
                var value = parse ? parse(node.value) : parseFloat(node.value);
                if (isFinite(value)) {
                    item[key] = value;
                    markDirty();
                }
            });
        };

        bindNumber('propX', 'x');
        bindNumber('propY', 'y');
        bindNumber('propW', 'w');
        bindNumber('propH', 'h');

        // 边框的三项（粗细/线型/颜色）在多选时作用到全部选中元素：
        // 之前只改 selected()，全选后调粗细看着「没生效」，其实只改了最后点中的那一个。
        var borderTargets = function () {
            return state.selectedIds.length > 1 ? selectedItems() : [item];
        };

        var borderVisibleNode = el('propBorderVisible');
        if (borderVisibleNode) {
            borderVisibleNode.addEventListener('change', function () {
                borderTargets().forEach(function (target) {
                    if (borderVisibleNode.checked) {
                        target.borderWidth = lastBorderWidth[target.id] || 0.2;
                    } else {
                        var current = borderWidthOf(target);
                        if (current > 0) {
                            lastBorderWidth[target.id] = current;
                        }
                        target.borderWidth = 0;
                    }
                });
                markDirty();
            });
        }

        var borderWidthNode = el('propBorderWidth');
        if (borderWidthNode) {
            borderWidthNode.addEventListener('change', function () {
                var value = parseFloat(borderWidthNode.value);
                // 输入 0 也算有效值（勾选框会随 markDirty 重绘成未勾选），非法值忽略不动数据
                if (!isFinite(value)) {
                    return;
                }
                value = Math.min(5, Math.max(0, value));
                borderTargets().forEach(function (target) {
                    if (value > 0) {
                        lastBorderWidth[target.id] = value;
                    } else if (borderWidthOf(target) > 0) {
                        lastBorderWidth[target.id] = borderWidthOf(target);
                    }
                    target.borderWidth = value;
                });
                markDirty();
            });
        }

        var borderStyleNode = el('propBorderStyle');
        if (borderStyleNode) {
            borderStyleNode.addEventListener('change', function () {
                borderTargets().forEach(function (target) {
                    target.borderStyle = borderStyleNode.value;
                });
                markDirty();
            });
        }

        // 注意：bindColor 是下面的函数表达式（var），必须在定义之后调用，
        // 否则这里抛 TypeError 会中断整个 bindProps —— 之后的数据源/对齐/加粗等监听都不会挂上。
        bindNumber('propFontSize', 'fontSize');        bindNumber('propRowHeight', 'rowHeight');
        bindNumber('propHeaderHeight', 'headerHeight');
        // 条码的两个尺寸字段有硬边界（后端 1-32 / 1-600），越界直接贴边而不是让请求失败
        bindNumber('propScale', 'scale', function (raw) { return clampInteger(raw, 1, 32); });
        bindNumber('propBarHeight', 'height', function (raw) { return clampInteger(raw, 1, 600); });

        var kind = el('propKind');
        if (kind) {
            kind.addEventListener('change', function () { item.kind = kind.value; markDirty(); });
        }

        var contentNode = el('propContent');
        if (contentNode) {
            contentNode.addEventListener('change', function () { item.content = contentNode.value; markDirty(); });
        }

        // 原生取色器在拖动过程中会连续触发 input：这里只重画画布、不重建属性面板，
        // 否则每来一次 input 就把 <input type="color"> 换成新节点，系统的调色板会立刻关掉
        var bindColor = function (id, key) {
            var node = el(id);
            if (!node) { return; }
            node.addEventListener('input', function () {
                item[key] = node.value;
                state.dirty = true;
                renderPage();
            });
            node.addEventListener('change', function () { markDirty(); });
        };

        bindColor('propForeground', 'foreground');
        bindColor('propBackground', 'background');

        // 边框颜色同样要批量作用（bindColor 只写单个 item，这里单独挂）
        var borderColorNode = el('propBorderColor');
        if (borderColorNode) {
            borderColorNode.addEventListener('input', function () {
                borderTargets().forEach(function (target) {
                    target.borderColor = borderColorNode.value;
                });
                state.dirty = true;
                renderPage();
            });
            borderColorNode.addEventListener('change', function () { markDirty(); });
        }

        var align = el('propAlign');
        if (align) {
            align.addEventListener('change', function () { item.align = align.value; markDirty(); });
        }

        var color = el('propColor');
        if (color) {
            color.addEventListener('input', function () { item.color = color.value; markDirty(); });
        }

        var bold = el('propBold');
        if (bold) {
            bold.addEventListener('change', function () { item.bold = bold.checked; markDirty(); });
        }

        var italic = el('propItalic');
        if (italic) {
            italic.addEventListener('change', function () { item.italic = italic.checked; markDirty(); });
        }

        var textNode = el('propText');
        if (textNode) {
            textNode.addEventListener('change', function () { item.text = textNode.value; markDirty(); });
        }

        var binding = el('propBinding');
        if (binding) {
            binding.addEventListener('change', function () { item.binding = binding.value; markDirty(); });
        }

        var src = el('propSrc');
        if (src) {
            src.addEventListener('change', function () { item.src = src.value; markDirty(); });
        }

        var source = el('propSource');
        if (source) {
            source.addEventListener('change', function () {
                item.source = source.value;
                markDirty();
                // 文本/条码/二维码在设计器里用 {{参数名}} 预览，切数据源后要重画才看得到
                renderPage();
            });
        }

        var showHeader = el('propShowHeader');
        if (showHeader) {
            showHeader.addEventListener('change', function () { item.showHeader = showHeader.checked; markDirty(); });
        }

        var pageInfo = el('propPageInfo');
        if (pageInfo) {
            pageInfo.addEventListener('change', function () { item.text = pageInfo.value; markDirty(); });
        }

        // 列定义不再用文本域：点按钮打开「表格列设置」弹窗（一行一列，可增删/排序/改对齐）
        var columnEdit = el('propColumnEdit');
        if (columnEdit) {
            columnEdit.addEventListener('click', function () {
                openColumnsDialog(item);
            });
        }
    }

    /* ------------------------------------------------------------------ 表格列设置弹窗 */

    /**
     * 正在编辑列的表格元素。弹窗打开时记住它，点「确定」才写回文档：
     * 这样「取消」天然什么都不改，不用自己维护一份撤销用的旧值。
     */
    var columnDialogItem = null;

    function columnDialogRows() {
        var tbody = el('designColumnsTbody');
        return tbody ? Array.prototype.slice.call(tbody.querySelectorAll('tr')) : [];
    }

    /** 读弹窗里的原始输入（不做归一化：编辑中途允许「列名/字段都还空着」的行存在） */
    function readColumnInputs() {
        return columnDialogRows().map(function (tr) {
            var pick = function (name) {
                var node = tr.querySelector('[data-col="' + name + '"]');
                return node ? node.value : '';
            };
            return {
                title: pick('title'),
                field: pick('field'),
                width: pick('width'),
                align: pick('align') || 'left'
            };
        });
    }

    function columnRowHtml(column, index, total) {
        var align = column.align === 'center' || column.align === 'right' ? column.align : 'left';
        return '<tr>' +
            '<td><input type="text" class="form-control form-control-sm" data-col="title" value="' +
            engine.escapeHtml(column.title || '') + '" placeholder="如 商品" /></td>' +
            '<td><input type="text" class="form-control form-control-sm" data-col="field" value="' +
            engine.escapeHtml(column.field || '') + '" placeholder="如 name（可写 row.name）" /></td>' +
            '<td><input type="number" class="form-control form-control-sm" data-col="width" min="5" max="600" step="1" value="' +
            column.width + '" /></td>' +
            '<td><select class="form-select form-select-sm" data-col="align">' +
            '<option value="left"' + (align === 'left' ? ' selected' : '') + '>左</option>' +
            '<option value="center"' + (align === 'center' ? ' selected' : '') + '>中</option>' +
            '<option value="right"' + (align === 'right' ? ' selected' : '') + '>右</option>' +
            '</select></td>' +
            '<td class="bc-design-col-ops">' +
            '<button type="button" class="btn btn-sm btn-outline-secondary" data-col-op="up" title="上移"' +
            (index === 0 ? ' disabled' : '') + '>↑</button>' +
            '<button type="button" class="btn btn-sm btn-outline-secondary" data-col-op="down" title="下移"' +
            (index === total - 1 ? ' disabled' : '') + '>↓</button>' +
            '<button type="button" class="btn btn-sm btn-outline-danger" data-col-op="remove" title="删除这一列">×</button>' +
            '</td></tr>';
    }

    function renderColumnRows(columns) {
        var tbody = el('designColumnsTbody');
        if (!tbody) {
            return;
        }
        tbody.innerHTML = columns.map(function (column, index) {
            return columnRowHtml(column, index, columns.length);
        }).join('');
    }

    /**
     * 打开列设置弹窗。item 是画布上的表格元素；列先过一遍 normalizeColumns，
     * 所以老模板里存成「标题|字段|宽度」文本的，打开弹窗时也已经拆成一行一列。
     */
    function openColumnsDialog(item) {
        if (!item || item.type !== 'table') {
            return;
        }
        columnDialogItem = item;
        var title = el('designColumnsTitle');
        if (title) {
            title.textContent = '表格列设置';
        }
        var sub = el('designColumnsSub');
        if (sub) {
            sub.textContent = '一行一列；宽度单位 mm（表格宽 ' + item.w + 'mm，列宽合计超过它会按比例压缩）';
        }
        var columns = engine.normalizeColumns(item.columns);
        renderColumnRows(columns.length ? columns : [{ title: '', field: '', width: 30, align: 'left' }]);
        openMask('designColumnsMask');
        // 打开就先聚焦第一行的列名，省一次点击
        var first = el('designColumnsTbody') && el('designColumnsTbody').querySelector('[data-col="title"]');
        if (first) {
            first.focus();
        }
    }

    /** 弹窗里的增删与排序：先读回当前输入再重排，避免「改了一半又重排」把未提交的输入冲掉 */
    function handleColumnDialogAction(event) {
        var button = event.target.closest('button[data-col-op]');
        if (!button) {
            return;
        }
        event.preventDefault();
        var rows = readColumnInputs();
        var tr = button.closest('tr');
        var index = columnDialogRows().indexOf(tr);
        if (index < 0) {
            return;
        }
        var op = button.getAttribute('data-col-op');
        if (op === 'remove') {
            rows.splice(index, 1);
        } else if (op === 'up' && index > 0) {
            rows.splice(index - 1, 0, rows.splice(index, 1)[0]);
        } else if (op === 'down' && index < rows.length - 1) {
            rows.splice(index + 1, 0, rows.splice(index, 1)[0]);
        }
        renderColumnRows(rows);
    }

    /** 写回表格元素的 columns（统一成 JSON 对象数组），并让画布/属性面板/草稿一起更新 */
    function applyColumnsDialog() {
        var item = columnDialogItem;
        columnDialogItem = null;
        closeMask('designColumnsMask');
        if (!item) {
            return;
        }
        item.columns = engine.normalizeColumns(readColumnInputs());
        markDirty();
    }

    /** 右键菜单「添加一列」：追加一行空白列后直接打开弹窗，接着填列名和字段 */
    function appendColumn(item) {
        if (!item || item.type !== 'table') {
            return;
        }
        var columns = engine.normalizeColumns(item.columns);
        columns.push({ title: '', field: '', width: 30, align: 'left' });
        item.columns = columns;
        markDirty();
        openColumnsDialog(item);
    }

    /* ------------------------------------------------------------------ 参数列表（左栏摘要） */

    /* ------------------------------------------------ 左栏：控件列表 / 参数列表 */

    var ELEMENT_TYPE_LABELS = {
        text: '文本', field: '字段', table: '表格', pageinfo: '页码',
        image: '图片', qrcode: '二维码', barcode: '条形码', line: '线条', rect: '矩形'
    };

    var ELEMENT_TYPE_GLYPHS = {
        text: 'T', field: 'P', table: '▦', pageinfo: '#', image: '▣',
        qrcode: '▩', barcode: 'ǁ', line: '—', rect: '▭'
    };

    function elementTypeLabel(item) {
        return ELEMENT_TYPE_LABELS[item && item.type] || (item && item.type) || '元素';
    }

    /** 参数名 → 界面上的「名称」（label）；参数被删了就退回参数名 */
    function paramLabelOf(name) {
        var hit = (state.doc.params || []).filter(function (param) { return param.name === name; })[0];
        return hit && hit.label ? hit.label : name;
    }

    /**
     * 元素绑定的参数名（没绑定返回空串）。
     * 字段/图片走 binding，表格/文本/条码走 source；文本与条码内容里的 {{参数名}} / {参数名}
     * 也算绑定——打印时内核会替换，不认它就会出现「参数点了选不到控件」。
     */
    function elementBoundParam(item) {
        if (!item) { return ''; }
        if (item.binding) { return String(item.binding); }
        if (item.source) { return String(item.source); }
        var text = item.type === 'qrcode' || item.type === 'barcode' ? item.content : item.text;
        if (typeof text !== 'string' || !text) { return ''; }
        var match = text.match(/\{\{\s*([A-Za-z_][\w.-]*)\s*\}\}/) || text.match(/\{\s*([A-Za-z_][\w.-]*)\s*\}/);
        return match ? match[1] : '';
    }

    function elementsBoundToParam(name) {
        return (state.doc.elements || []).filter(function (item) { return elementBoundParam(item) === name; });
    }

    /** 控件列表里的显示名：内容有字就显示内容，字段/图片显示绑定的参数名 */
    function elementDisplayName(item) {
        if (item.type === 'field') {
            var bound = elementBoundParam(item);
            return bound ? paramLabelOf(bound) : (item.text || '字段');
        }
        if (item.type === 'image') { return item.binding ? paramLabelOf(item.binding) : '图片'; }
        if (item.type === 'table') {
            var source = elementBoundParam(item);
            return source ? '表格 · ' + paramLabelOf(source) : '表格';
        }
        if (item.type === 'pageinfo') { return item.text === 'total' ? '共 N 页' : '第 N 页'; }
        if (item.type === 'text' || item.type === 'qrcode' || item.type === 'barcode') {
            var plain = String((item.type === 'text' ? item.text : item.content) || '').replace(/\s+/g, ' ').trim();
            return plain || elementTypeLabel(item);
        }
        return elementTypeLabel(item);
    }

    function renderElementList() {
        var list = el('designElementList');
        if (!list) { return; }
        var items = state.doc.elements || [];
        if (!items.length) {
            list.innerHTML = '<span class="bc-design-tip">画布还没有控件：点上面的按钮新增一个。</span>';
            return;
        }
        // 倒序显示：数组末尾是「最上层」，列表也从上层往下排，和右键菜单的层级语义一致
        list.innerHTML = items.slice().reverse().map(function (item) {
            var bound = elementBoundParam(item);
            var meta = elementTypeLabel(item) + (bound ? ' · ' + paramLabelOf(bound) : '');
            var size = roundHalfMm(item.x) + ',' + roundHalfMm(item.y) + ' · ' +
                roundHalfMm(item.w) + '×' + roundHalfMm(item.h) + 'mm';
            return '<button type="button" class="bc-design-el' + (isSelected(item.id) ? ' is-on' : '') +
                '" data-el-select="' + engine.escapeHtml(item.id) + '" data-tone="' + engine.escapeHtml(item.type) +
                '" title="' + engine.escapeHtml(meta + ' · ' + size) + '">' +
                '<i class="bc-design-el-glyph" aria-hidden="true">' +
                engine.escapeHtml(ELEMENT_TYPE_GLYPHS[item.type] || '□') + '</i>' +
                '<span class="bc-design-el-name">' + engine.escapeHtml(elementDisplayName(item)) + '</span>' +
                '<span class="bc-design-el-meta">' + engine.escapeHtml(bound ? paramLabelOf(bound) : elementTypeLabel(item)) + '</span>' +
                '</button>';
        }).join('');
    }

    function renderParamList() {
        var list = el('designParamList');
        if (!list) { return; }
        if (!(state.doc.params || []).length) {
            list.innerHTML = '<span class="bc-design-tip">还没有参数，点上方「参数定义」添加。</span>';
            return;
        }
        list.innerHTML = state.doc.params.map(function (param) {
            var bound = elementsBoundToParam(param.name);
            var title = param.label + ' · 参数名 ' + param.name +
                (bound.length ? '，已绑定 ' + bound.length + ' 个控件（点一下选中它们）' : '，还没有控件绑定');
            return '<button type="button" class="bc-design-param' + (bound.length ? ' has-binding' : '') +
                '" data-param-select="' + engine.escapeHtml(param.name) + '" title="' + engine.escapeHtml(title) + '">' +
                '<span class="bc-design-param-name">' + engine.escapeHtml(param.label) + '</span>' +
                '<span class="bc-design-param-key">{{' + engine.escapeHtml(param.name) + '}}</span>' +
                (bound.length ? '<span class="bc-design-param-count">' + bound.length + '</span>' : '') +
                '</button>';
        }).join('');
    }

    /** 列表里点控件：Ctrl/⌘/Shift 叠加多选，普通点击单选；选完把纸面滚到能看见它 */
    function selectFromList(id, additive) {
        if (!id || !elementById(id)) { return; }
        if (additive) { toggleSelection(id); } else { selectOnly(id); }
        renderPage();
        renderProps();
        syncQuickbar();
        revealElement(id);
    }

    /** 参数点一下：选中所有绑定了它的控件；没绑定时给提示，不改当前选中 */
    function selectParamBinding(name) {
        if (!name) { return; }
        var bound = elementsBoundToParam(name);
        if (!bound.length) {
            toast('参数「' + paramLabelOf(name) + '」还没有控件绑定：把字段/表格的数据源选成它，或在文本里写 {{' + name + '}}。');
            return;
        }
        state.selectedIds = bound.map(function (item) { return item.id; });
        state.selectedId = state.selectedIds[state.selectedIds.length - 1];
        renderPage();
        renderProps();
        syncQuickbar();
        revealElement(state.selectedId);
    }

    /** 把元素滚进可视区：左栏选中时控件可能在纸面视野之外，只改选中会像「没反应」 */
    function revealElement(id) {
        var stage = el('designStage');
        var node = document.querySelector('#designPage .dsg-el[data-id="' + id + '"]');
        if (!stage || !node) { return; }
        var stageRect = stage.getBoundingClientRect();
        var rect = node.getBoundingClientRect();
        var pad = 16;
        if (rect.top < stageRect.top + pad) {
            stage.scrollTop -= (stageRect.top + pad - rect.top);
        } else if (rect.bottom > stageRect.bottom - pad) {
            stage.scrollTop += (rect.bottom - (stageRect.bottom - pad));
        }
        if (rect.left < stageRect.left + pad) {
            stage.scrollLeft -= (stageRect.left + pad - rect.left);
        } else if (rect.right > stageRect.right - pad) {
            stage.scrollLeft += (rect.right - (stageRect.right - pad));
        }
        updateMinimapView();
    }

    function bindLists() {
        var elements = el('designElementList');
        if (elements) {
            elements.addEventListener('click', function (event) {
                var button = event.target.closest ? event.target.closest('[data-el-select]') : null;
                if (!button) { return; }
                selectFromList(button.getAttribute('data-el-select'), event.ctrlKey || event.metaKey || event.shiftKey);
            });
        }
        var params = el('designParamList');
        if (params) {
            params.addEventListener('click', function (event) {
                var button = event.target.closest ? event.target.closest('[data-param-select]') : null;
                if (!button) { return; }
                selectParamBinding(button.getAttribute('data-param-select'));
            });
        }
    }

    /* ------------------------------------------------------------------ 拖拽 / 选中 */

    /** 位置/尺寸统一吸附到 0.5mm，避免拖出来的坐标带着一串小数 */
    function roundHalfMm(value) {
        return Math.round(value * 2) / 2;
    }

    function startDrag(event, item, mode, handle) {
        event.preventDefault();
        event.stopPropagation();
        var page = el('designPage');
        var rect = page.getBoundingClientRect();
        // mm → px 的比例（1mm = 96/25.4 px，但页面被缩放时要按实际尺寸折算）
        var pxPerMmX = rect.width / state.doc.page.width || 1;
        var pxPerMmY = rect.height / state.doc.page.height || 1;

        // 选中态由 bindCanvas 决定（Ctrl 点选/取消、拖已选中的元素保持整组），这里不再无条件单选
        if (!isSelected(item.id)) {
            selectOnly(item.id);
        }

        // 整组拖动：只有「移动」支持多选，拉伸手柄永远是单选（多元素同时拉伸没有明确语义）
        var group = mode === 'move' ? selectedItems().map(function (target) {
            return { item: target, originX: target.x, originY: target.y, originW: target.w, originH: target.h };
        }) : [];

        state.dragging = {
            mode: mode,
            handle: handle || '',
            item: item,
            items: group.length ? group : [{ item: item, originX: item.x, originY: item.y, originW: item.w, originH: item.h }],
            startX: event.clientX,
            startY: event.clientY,
            originX: item.x,
            originY: item.y,
            originW: item.w,
            originH: item.h,
            pxPerMmX: pxPerMmX,
            pxPerMmY: pxPerMmY
        };

        // 指针捕获挂在纸面上：按下手柄后 renderPage() 会重建节点，捕获若挂在手柄上会被一起换掉
        if (page.setPointerCapture) {
            try {
                page.setPointerCapture(event.pointerId);
            } catch (e) {
                /* 指针已释放的内核会抛，忽略即可；document 上的 pointermove 仍然收得到 */
            }
        }
        renderPage();
        renderProps();
    }

    /** 框选：在纸面空白处按下并拖动，画出橡皮筋矩形，松手时把与它相交的元素整批选中 */
    function startMarquee(event, additive) {
        var page = el('designPage');
        var node = document.createElement('div');
        node.className = 'dsg-marquee';
        page.appendChild(node);

        state.dragging = {
            mode: 'marquee',
            startX: event.clientX,
            startY: event.clientY,
            page: page,
            additive: !!additive,
            baseSelection: additive ? state.selectedIds.slice() : [],
            node: node,
            moved: false
        };
        renderProps();
    }

    /**
     * 纸面几何（client 坐标 + 当前缩放）。
     * 为什么不能只存一次 getBoundingClientRect：拖动过程中画布可能被滚动，矩形得跟着实时算；
     * 而纸面身上有 CSS zoom，client 位移是「视觉像素」，橡皮筋却挂在纸面内部，还得再除回 zoom。
     */
    function marqueePageGeometry(drag) {
        var page = drag.page || el('designPage');
        var rect = page.getBoundingClientRect();
        var zoom = page.offsetWidth ? rect.width / page.offsetWidth : 1;
        if (!(zoom > 0)) {
            zoom = 1;
        }
        return { rect: rect, zoom: zoom };
    }

    function updateMarqueeNode(drag, event) {
        var geo = marqueePageGeometry(drag);
        var rect = geo.rect;
        var zoom = geo.zoom;
        // 先算 client 空间的矩形，再夹进纸面（拖出纸外时不画到深灰底上），最后换回纸面局部像素
        var left = Math.max(rect.left, Math.min(drag.startX, event.clientX));
        var top = Math.max(rect.top, Math.min(drag.startY, event.clientY));
        var right = Math.min(rect.right, Math.max(drag.startX, event.clientX));
        var bottom = Math.min(rect.bottom, Math.max(drag.startY, event.clientY));
        var width = Math.max(0, right - left);
        var height = Math.max(0, bottom - top);
        if (width > 1 || height > 1) {
            drag.moved = true;
        }
        drag.node.style.left = ((left - rect.left) / zoom) + 'px';
        drag.node.style.top = ((top - rect.top) / zoom) + 'px';
        drag.node.style.width = (width / zoom) + 'px';
        drag.node.style.height = (height / zoom) + 'px';
    }

    /** 客户端坐标 → 纸面毫米；框选命中判断统一折算成纸面坐标，缩放后也不会错位 */
    function clientToPageMm(drag, clientX, clientY) {
        var rect = marqueePageGeometry(drag).rect;
        var pxPerMmX = rect.width / state.doc.page.width || 1;
        var pxPerMmY = rect.height / state.doc.page.height || 1;
        return {
            x: (clientX - rect.left) / pxPerMmX,
            y: (clientY - rect.top) / pxPerMmY
        };
    }

    function finishMarquee(drag, event) {
        var from = clientToPageMm(drag, drag.startX, drag.startY);
        var to = clientToPageMm(drag, event.clientX, event.clientY);
        var box = {
            x: Math.min(from.x, to.x),
            y: Math.min(from.y, to.y),
            w: Math.abs(to.x - from.x),
            h: Math.abs(to.y - from.y)
        };

        var hits = (state.doc.elements || []).filter(function (item) {
            return item.x < box.x + box.w && item.x + item.w > box.x &&
                item.y < box.y + box.h && item.y + item.h > box.y;
        }).map(function (item) { return item.id; });

        if (drag.additive) {
            var merged = drag.baseSelection.slice();
            hits.forEach(function (id) { if (merged.indexOf(id) < 0) { merged.push(id); } });
            state.selectedIds = merged;
        } else {
            state.selectedIds = hits;
        }
        state.selectedId = state.selectedIds.length ? state.selectedIds[state.selectedIds.length - 1] : '';
    }

    function onPointerMove(event) {
        var drag = state.dragging;
        if (!drag) {
            return;
        }

        if (drag.mode === 'marquee') {
            updateMarqueeNode(drag, event);
            return;
        }

        var page = state.doc.page;
        var dx = (event.clientX - drag.startX) / drag.pxPerMmX;
        var dy = (event.clientY - drag.startY) / drag.pxPerMmY;
        var item = drag.item;

        if (drag.mode === 'resize') {
            var handle = drag.handle || 'se';
            var left = drag.originX;
            var top = drag.originY;
            var width = drag.originW;
            var height = drag.originH;

            if (handle.indexOf('e') >= 0) { width = drag.originW + dx; }
            if (handle.indexOf('s') >= 0) { height = drag.originH + dy; }
            if (handle.indexOf('w') >= 0) { width = drag.originW - dx; left = drag.originX + dx; }
            if (handle.indexOf('n') >= 0) { height = drag.originH - dy; top = drag.originY + dy; }

            // 左/上边被拖过头时把溢出折回宽高，元素既不会「翻面」也不会跑出纸面
            if (width < 2) {
                if (handle.indexOf('w') >= 0) { left = drag.originX + drag.originW - 2; }
                width = 2;
            }
            if (height < 1) {
                if (handle.indexOf('n') >= 0) { top = drag.originY + drag.originH - 1; }
                height = 1;
            }
            left = Math.min(Math.max(0, left), Math.max(0, page.width - 2));
            top = Math.min(Math.max(0, top), Math.max(0, page.height - 1));
            width = Math.min(roundHalfMm(width), Math.max(2, page.width - left));
            height = Math.min(roundHalfMm(height), Math.max(1, page.height - top));

            item.x = roundHalfMm(left);
            item.y = roundHalfMm(top);
            item.w = width;
            item.h = height;
        } else {
            // 整组拖动：同一个位移量套到每个元素上，再各自夹回纸面内（不让任何一个跑出纸外）
            var targets = drag.items && drag.items.length ? drag.items : [{ item: item, originX: drag.originX, originY: drag.originY }];
            targets.forEach(function (entry) {
                var target = entry.item;
                target.x = Math.min(Math.max(0, roundHalfMm(entry.originX + dx)), Math.max(0, page.width - target.w));
                target.y = Math.min(Math.max(0, roundHalfMm(entry.originY + dy)), Math.max(0, page.height - target.h));
                if (target.x !== entry.originX || target.y !== entry.originY) {
                    drag.moved = true;
                }
            });
        }

        var node = el('designPage').querySelector('[data-id="' + item.id + '"]');
        if (node) {
            // line 元素的 top 是「线的中心」（y + h/2）、视觉高度为 0，必须和 drawElement 用同一套写法
            node.style.left = item.x + 'mm';
            node.style.top = (item.type === 'line' ? item.y + item.h / 2 : item.y) + 'mm';
            node.style.width = item.w + 'mm';
            node.style.height = (item.type === 'line' ? 0 : item.h) + 'mm';
        }

        // 多选拖动时其余元素只更新自身节点，不重建整页（重建会丢掉指针捕获的手感）
        if (drag.mode === 'move' && drag.items && drag.items.length > 1) {
            drag.items.forEach(function (entry) {
                if (entry.item.id === item.id) {
                    return;
                }
                var sibling = el('designPage').querySelector('[data-id="' + entry.item.id + '"]');
                if (!sibling) {
                    return;
                }
                sibling.style.left = entry.item.x + 'mm';
                sibling.style.top = (entry.item.type === 'line' ? entry.item.y + entry.item.h / 2 : entry.item.y) + 'mm';
            });
        }

        // 只点一下不拖不算改动：否则光选中元素就会触发 beforeunload 的「未保存」拦截
        if (item.x !== drag.originX || item.y !== drag.originY || item.w !== drag.originW || item.h !== drag.originH) {
            drag.moved = true;
        }

        // 拖动/拉伸过程中就地刷新标尺高亮带与底部读数：这两样是「看清自己放到哪」的即时反馈，
        // 等 pointerup 的 renderPage 再更新就晚了一整段拖动
        syncRulerOverlays();
        syncQuickbar();
    }

    function onPointerUp(event) {
        var drag = state.dragging;
        if (!drag) {
            return;
        }
        state.dragging = null;

        if (drag.mode === 'marquee') {
            if (drag.node && drag.node.parentNode) {
                drag.node.parentNode.removeChild(drag.node);
            }
            // 只是点了一下空白（没拖出矩形）就当作「取消选中」，不要顺手全选
            if (drag.moved) {
                finishMarquee(drag, event);
            } else if (!drag.additive) {
                clearSelection();
            }
            renderPage();
            renderProps();
            return;
        }

        if (drag.moved) {
            state.dirty = true;
        }
        renderPage();
        renderProps();
    }

    /* ------------------------------------------------------- 调色板 → 画布 拖拽 */

    // 自定义 MIME 承载「要加哪种元素」；用自定义类型而不是只认 text/plain，
    // 是为了不和「从别处拖一段文字进来」混淆（后者不该凭空多出一个元素）
    var DND_TYPE = 'application/x-rtpf-element';
    var DND_FALLBACK = 'text/plain';

    /**
     * 当前拖动的是不是调色板里的元素。
     * 为什么只能看 dataTransfer.types：dragover 阶段规范规定 getData() 一律返回空串
     * （防止页面在悬停时偷看拖拽内容），能读的只有类型清单。
     */
    function draggingElement(event) {
        var types = (event.dataTransfer && event.dataTransfer.types) || [];
        return Array.prototype.indexOf.call(types, DND_TYPE) >= 0 ||
            Array.prototype.indexOf.call(types, DND_FALLBACK) >= 0;
    }

    /** 从 dataTransfer 取元素类型：drop 阶段才允许读内容，取到的值必须是已知类型 */
    function draggedType(event) {
        var transfer = event.dataTransfer;
        if (!transfer) {
            return '';
        }
        var type = transfer.getData(DND_TYPE) || transfer.getData(DND_FALLBACK) || '';
        return DEFAULTS[type] ? type : '';
    }

    /**
     * 把鼠标落点换算成画布内的毫米坐标。
     * 为什么用 getBoundingClientRect 折算而不是写死 96dpi：画布可能被外层容器缩放（小屏预览），
     * 只有「实际渲染宽度 / 页面毫米数」才能保证缩放后落点仍然对得上。
     */
    function dropPointMm(event) {
        var page = el('designPage');
        var rect = page.getBoundingClientRect();
        if (!rect.width || !rect.height) {
            return null;
        }
        return {
            x: (event.clientX - rect.left) / (rect.width / state.doc.page.width),
            y: (event.clientY - rect.top) / (rect.height / state.doc.page.height)
        };
    }

    /**
     * 指针下压着的元素，按层级从上到下（层级列表靠后 = 更上层，所以倒序遍历）。
     * 为什么按 client 坐标现算而不是用 event.target：控件互相重叠时 target 只会给最上面那个，
     * 而被盖住的正是「选不中」的那一个——这里要的是整摞，才能一层层往下穿。
     */
    function elementsUnderPoint(clientX, clientY) {
        var page = el('designPage');
        if (!page || !state.doc || !state.doc.page) {
            return [];
        }
        var rect = page.getBoundingClientRect();
        if (!rect.width || !rect.height) {
            return [];
        }
        // 画布可能被 CSS zoom / 容器缩放，只能用「渲染宽高 ÷ 毫米数」折算回毫米
        var x = (clientX - rect.left) / (rect.width / state.doc.page.width);
        var y = (clientY - rect.top) / (rect.height / state.doc.page.height);
        return (state.doc.elements || []).slice().reverse().filter(function (item) {
            return x >= item.x && x <= item.x + item.w && y >= item.y && y <= item.y + item.h;
        });
    }

    /**
     * Alt+点击：在指针下的那摞元素里往下穿一层（到最底层后回到最上层）。
     * 用途：大控件（表格/矩形）盖住里面的小控件时，普通点击永远命中大控件，用它可以选到被盖住的小控件。
     */
    function selectUnderPoint(clientX, clientY) {
        var under = elementsUnderPoint(clientX, clientY);
        if (!under.length) {
            return false;
        }
        var index = -1;
        for (var i = 0; i < under.length; i++) {
            if (isSelected(under[i].id)) {
                index = i;
                break;
            }
        }
        var next = under[(index + 1) % under.length];
        if (!next) {
            return false;
        }
        selectOnly(next.id);
        renderPage();
        renderProps();
        return true;
    }

    /**
     * 右键菜单的「选取下层元素」：以当前选中元素为锚，沿它中心点那一摞往下穿一层。
     * 为什么锚点用选中元素中心：菜单是被选中元素弹出来的，用户的心智是「从这一个往下一层」。
     */
    function selectUnderSelection() {
        if (state.selectedIds.length !== 1) {
            return false;
        }
        var current = (state.doc.elements || []).filter(function (item) { return item.id === state.selectedIds[0]; })[0];
        if (!current) {
            return false;
        }
        var page = el('designPage');
        var rect = page.getBoundingClientRect();
        var clientX = rect.left + (current.x + current.w / 2) / state.doc.page.width * rect.width;
        var clientY = rect.top + (current.y + current.h / 2) / state.doc.page.height * rect.height;
        var under = elementsUnderPoint(clientX, clientY);
        if (under.length < 2) {
            return false;
        }
        var index = -1;
        for (var i = 0; i < under.length; i++) {
            if (under[i].id === current.id) {
                index = i;
                break;
            }
        }
        var next = under[(index + 1) % under.length];
        if (!next || next.id === current.id) {
            return false;
        }
        selectOnly(next.id);
        renderPage();
        renderProps();
        return true;
    }

    function bindCanvas() {
        var page = el('designPage');

        page.addEventListener('pointerdown', function (event) {
            // 右键由 contextmenu 单独处理：这里只认左键/触摸，否则右键会先改选中态再弹菜单
            if (event.button !== undefined && event.button !== 0) {
                return;
            }
            closeContextMenu();
            var target = event.target;
            var additive = event.ctrlKey || event.metaKey || event.shiftKey;
            // Alt+点击 = 往下一层选：大控件盖住小控件时，普通点击只会命中上层那个
            if (event.altKey && selectUnderPoint(event.clientX, event.clientY)) {
                return;
            }
            var node = target.closest ? target.closest('.dsg-el') : null;
            if (!node) {
                // 空白处按下：开始框选（Ctrl/Shift 时叠加到已有选中集），单击不拖再算「取消选中」
                if (!additive) {
                    clearSelection();
                }
                startMarquee(event, additive);
                return;
            }
            var item = (state.doc.elements || []).filter(function (el) { return el.id === node.getAttribute('data-id'); })[0];
            if (!item) {
                return;
            }
            // 八个手柄各自决定拉伸方向（nw/n/ne/w/e/sw/s/se），点到元素本体则是移动
            var isHandle = target.classList && target.classList.contains('dsg-handle');
            if (isHandle) {
                selectOnly(item.id);
            } else if (additive) {
                toggleSelection(item.id);
            } else if (!isSelected(item.id)) {
                selectOnly(item.id);
            }
            startDrag(event, item, isHandle ? 'resize' : 'move', isHandle ? target.getAttribute('data-handle') : '');
        });

        // 拖放监听挂在「滚动容器」上而不是纸面：纸面外的深灰区域同样是画布，
        // 落点再按纸面坐标折算并夹进纸内，否则拖到纸边/纸外松手会看起来毫无反应。
        var stage = el('designStage');

        // 为什么 dragover 一定要 preventDefault：HTML5 拖放的默认行为是「此区域不接受放置」，
        // 不取消默认行为，浏览器就不会派发 drop——这里漏一行就是「拖过去松手没反应」。
        stage.addEventListener('dragover', function (event) {
            if (!draggingElement(event)) {
                return;
            }
            event.preventDefault();
            if (event.dataTransfer) {
                event.dataTransfer.dropEffect = 'copy';
            }
            page.classList.add('is-drop-target');
        });

        // dragleave 会在子元素之间反复触发（从画布移到元素上也算 leave），
        // 所以只在真正离开整个画布区域时撤掉提示，否则光标还在画布上提示就闪没了
        stage.addEventListener('dragleave', function (event) {
            if (!stage.contains(event.relatedTarget)) {
                page.classList.remove('is-drop-target');
            }
        });

        stage.addEventListener('drop', function (event) {
            var type = draggedType(event);
            page.classList.remove('is-drop-target');
            if (!type) {
                // 不是调色板拖进来的东西：不拦默认行为，让浏览器按自己的规则处理
                return;
            }
            event.preventDefault();
            // 落点可能落在纸面外（深灰区域），addElement 里会把坐标夹回纸内
            addElement(type, dropPointMm(event));
        });

        // 画布内取消浏览器自带右键：右键点元素就选中它（点在多选集合里则保持整组），
        // 点空白则按 Esc 语义清空选中，再弹自定义菜单（复制/层级/对齐/分布都在里面）
        stage.addEventListener('contextmenu', function (event) {
            var insidePage = page.contains(event.target);
            if (!insidePage) {
                return;
            }
            event.preventDefault();
            event.stopPropagation();

            var node = event.target.closest ? event.target.closest('.dsg-el') : null;
            var additive = event.ctrlKey || event.metaKey || event.shiftKey;
            if (node) {
                var id = node.getAttribute('data-id');
                if (additive) {
                    toggleSelection(id);
                } else if (!isSelected(id)) {
                    selectOnly(id);
                }
                renderPage();
                renderProps();
            } else if (!additive) {
                clearSelection();
                renderPage();
                renderProps();
            }
            openContextMenu(event.clientX, event.clientY);
        });

        // 点菜单以外的地方要收起来：pointerdown 用捕获阶段，免得被画布自己的处理先吞掉
        document.addEventListener('pointerdown', function (event) {
            var menu = el(CONTEXT_MENU_ID);
            if (menu && menu.classList.contains('show') && !menu.contains(event.target)) {
                closeContextMenu();
            }
        }, true);

        document.addEventListener('pointermove', onPointerMove);
        document.addEventListener('pointerup', onPointerUp);

        document.addEventListener('keydown', function (event) {
            var tag = (event.target && event.target.tagName) || '';
            if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') {
                return;
            }
            if (event.target && event.target.isContentEditable) {
                return;
            }

            if (event.key === 'Escape') {
                closeContextMenu();
                if (state.selectedIds.length) {
                    clearSelection();
                    renderPage();
                    renderProps();
                }
                return;
            }

            var ctrl = event.ctrlKey || event.metaKey;
            if (ctrl && (event.key === 'a' || event.key === 'A')) {
                event.preventDefault();
                selectAll();
                return;
            }
            if (ctrl && (event.key === 'c' || event.key === 'C')) {
                event.preventDefault();
                copySelection();
                return;
            }
            if (ctrl && (event.key === 'x' || event.key === 'X')) {
                event.preventDefault();
                cutSelection();
                return;
            }
            if (ctrl && (event.key === 'v' || event.key === 'V')) {
                event.preventDefault();
                pasteClipboard();
                return;
            }
            if (ctrl && (event.key === 'd' || event.key === 'D')) {
                event.preventDefault();
                duplicateSelection();
                return;
            }
            // Ctrl+Z / Ctrl+Y 由 bind() 里那套撤销重做统一处理，这里只放行
            if (ctrl) {
                return;
            }
            if (!state.selectedIds.length) {
                return;
            }
            if (event.key === 'Delete' || event.key === 'Backspace') {
                event.preventDefault();
                deleteSelection();
                return;
            }
            var step = event.shiftKey ? 5 : 0.5;
            if (event.key === 'ArrowLeft') {
                event.preventDefault();
                nudgeSelection(-step, 0);
            } else if (event.key === 'ArrowRight') {
                event.preventDefault();
                nudgeSelection(step, 0);
            } else if (event.key === 'ArrowUp') {
                event.preventDefault();
                nudgeSelection(0, -step);
            } else if (event.key === 'ArrowDown') {
                event.preventDefault();
                nudgeSelection(0, step);
            }
        });
    }

    /* ------------------------------------------------------------------ 新增元素 */

    var DEFAULTS = {
        text: function (index) {
            return { type: 'text', w: 60, h: 8, text: '文本内容', fontSize: 10 };
        },
        field: function (index) {
            return { type: 'field', w: 50, h: 8, binding: '', fontSize: 10 };
        },
        line: function (index) {
            return { type: 'line', w: 80, h: 4, borderWidth: 0.3 };
        },
        rect: function (index) {
            return { type: 'rect', w: 60, h: 24, borderWidth: 0.2 };
        },
        image: function (index) {
            return { type: 'image', w: 40, h: 24, binding: '' };
        },
        table: function (index) {
            return {
                type: 'table', w: 190, h: 60, fontSize: 9, rowHeight: 7, headerHeight: 8,
                source: '',
                columns: [
                    { title: '列1', field: 'col1', width: 60, align: 'left' },
                    { title: '列2', field: 'col2', width: 40, align: 'right' }
                ]
            };
        },
        qrcode: function () {
            // 按常见标签尺寸（25×25mm）放；content 给短内容占位，一出现就能看到图而不是破图标
            return { type: 'qrcode', w: 25, h: 25, kind: 'qr', content: '123456', scale: 4, height: 80 };
        },
        barcode: function () {
            // 条形码是「宽而矮」的形状，一维码的最终高度由 height（像素）换算后被拉伸到底边
            return { type: 'barcode', w: 50, h: 14, kind: 'code128', content: '123456', scale: 4, height: 80 };
        },
        pageinfo: function () {
            // 页码元素没有正文，text 只决定画「第 N 页」还是「共 N 页」
            return { type: 'pageinfo', w: 30, h: 6, text: 'index', fontSize: 9, align: 'center' };
        }
    };

    /** 位置吸附到 0.5mm 并夹在页面内（与拖动元素时的取整、越界规则保持一致） */
    function snapMm(value, max) {
        var snapped = Math.round(value * 2) / 2;
        return Math.min(Math.max(0, snapped), Math.max(0, max));
    }

    /**
     * 新增元素。
     * point 是「从调色板拖进画布」时鼠标落点换算出的毫米坐标；不传则沿用原先的「按序号往下堆叠」位置。
     * 为什么要减去半个宽高：落点代表元素中心，否则不管拖到哪，元素都从落点往右下长，看起来总是放偏。
     */
    function addElement(type, point) {
        var factory = DEFAULTS[type];
        if (!factory) {
            return;
        }
        var base = engine.normalizeElement(factory(), state.doc.elements.length);
        // 小纸面（条码/价签 30×15、40×20 等）容不下调色板的默认尺寸：落纸前先把宽高压到版心内，
        // 否则控件一出场就比纸还宽，用户得先拖手柄缩回去才能看到完整边框
        var pageWidth = state.doc.page.width;
        var pageHeight = state.doc.page.height;
        if (base.w > pageWidth) {
            base.w = Math.max(2, roundHalfMm(pageWidth));
        }
        if (base.h > pageHeight) {
            base.h = Math.max(1, roundHalfMm(pageHeight));
        }
        if (point && isFinite(point.x) && isFinite(point.y)) {
            // 落点可能落在纸面外（画布深灰区域）：先把中心夹进纸内，再减半个宽高，
            // 这样拖到纸边之外松手也能落在最近的页边，而不是算出负数坐标被 snapMm 压到 0
            var centerX = Math.min(Math.max(0, point.x), state.doc.page.width);
            var centerY = Math.min(Math.max(0, point.y), state.doc.page.height);
            base.x = snapMm(centerX - base.w / 2, state.doc.page.width - base.w);
            base.y = snapMm(centerY - base.h / 2, state.doc.page.height - base.h);
        } else {
            base.x = state.doc.page.margin.left;
            base.y = state.doc.page.margin.top + (state.doc.elements.length % 12) * 8;
        }
        base.id = newElementId();
        state.doc.elements.push(base);
        // 新增即单选：多选状态下拖入新元素，用户期望的是「现在在操作这个新元素」
        selectOnly(base.id);
        markDirty();
    }

    /* ------------------------------------------------------------------ 页面设置 */

    function openPageSetup() {
        var config = state.doc.page;
        el('designPageWidth').value = config.width;
        el('designPageHeight').value = config.height;
        el('designPageMt').value = config.margin.top;
        el('designPageMb').value = config.margin.bottom;
        el('designPageMl').value = config.margin.left;
        el('designPageMr').value = config.margin.right;

        // 预设下拉的 value 是「宽x高」（如 210x297），而 engine.presets 的键是 a4/a4l/a5/ticket，
        // 拿 width+'x'+height 去查 presets 永远查不到，A4 会一路落到「自定义」——这里改成按尺寸反查键名。
        var select = el('designPagePreset');
        var matched = '';
        Object.keys(engine.presets).forEach(function (key) {
            var size = engine.presets[key];
            if (matched || !size) {
                return;
            }
            if (Math.abs(size.width - config.width) < 0.01 && Math.abs(size.height - config.height) < 0.01) {
                matched = size.width + 'x' + size.height;
            }
        });
        select.value = matched || 'custom';
        if (!Array.prototype.some.call(select.options, function (option) { return option.value === select.value; })) {
            select.value = 'custom';
        }
        openMask('designPageMask');
    }

    function applyPageSetup() {
        // 下限 10mm：条码/价签纸常见 30×15、40×20，按 40mm 卡会把小标签直接顶大
        state.doc.page.width = Math.max(10, parseFloat(el('designPageWidth').value) || 210);
        state.doc.page.height = Math.max(10, parseFloat(el('designPageHeight').value) || 297);
        state.doc.page.margin.top = Math.max(0, parseFloat(el('designPageMt').value) || 0);
        state.doc.page.margin.bottom = Math.max(0, parseFloat(el('designPageMb').value) || 0);
        state.doc.page.margin.left = Math.max(0, parseFloat(el('designPageMl').value) || 0);
        state.doc.page.margin.right = Math.max(0, parseFloat(el('designPageMr').value) || 0);
        // 改纸张是「换画面」：回到「适应整页」自动档，让新纸面立刻整张显示（手动调过的比例或
        // 只按宽度的比例都不该沿用给另一种纸）
        state.zoomFit = 'page';
        // 纸变小（比如从 A4 换成 40×20 条码纸）时把已有控件收进新版心，宽高一起缩，避免元素整体跑到纸外
        var pageWidth = state.doc.page.width;
        var pageHeight = state.doc.page.height;
        (state.doc.elements || []).forEach(function (item) {
            item.w = Math.min(roundHalfMm(item.w), Math.max(2, pageWidth));
            item.h = Math.min(roundHalfMm(item.h), Math.max(1, pageHeight));
            item.x = Math.min(Math.max(0, item.x), Math.max(0, pageWidth - item.w));
            item.y = Math.min(Math.max(0, item.y), Math.max(0, pageHeight - item.h));
        });
        closeMask('designPageMask');
        markDirty();
    }

    /* ------------------------------------------------------------------ 参数定义弹窗 */

    var editingParams = [];

    function openParams() {
        editingParams = (state.doc.params || []).map(function (param) {
            return {
                name: param.name,
                label: param.label,
                type: param.type,
                defaultValue: param.defaultValue,
                required: !!param.required
            };
        });
        renderParamsRows();
        openMask('designParamsMask');
    }

    /* 默认值的「多行查看 / 编辑」小窗：记住当前写回哪一行（表格里那格 input 的 data-row） */
    var paramTextRow = -1;

    function openParamTextEditor(index) {
        var row = el('designParamsTbody').querySelector('tr[data-index="' + index + '"]');
        var input = row ? row.querySelector('[data-key="defaultValue"]') : null;
        if (!input) {
            return;
        }
        paramTextRow = index;
        var nameInput = row.querySelector('[data-key="name"]');
        var labelInput = row.querySelector('[data-key="label"]');
        var title = (labelInput && labelInput.value) || (nameInput && nameInput.value) || '默认值';
        el('designParamTextTitle').textContent = title + ' · 默认值';
        var area = el('designParamTextArea');
        area.value = input.value || '';
        openMask('designParamTextMask');
        // 打开就能直接粘贴/全选：多行值的场景就是「替换掉旧值」，光标放末尾更顺手
        window.requestAnimationFrame(function () {
            area.focus();
            area.setSelectionRange(area.value.length, area.value.length);
        });
    }

    function closeParamTextEditor() {
        closeMask('designParamTextMask');
        paramTextRow = -1;
    }

    function commitParamTextEditor() {
        var area = el('designParamTextArea');
        if (paramTextRow >= 0) {
            var row = el('designParamsTbody').querySelector('tr[data-index="' + paramTextRow + '"]');
            var input = row ? row.querySelector('[data-key="defaultValue"]') : null;
            if (input) {
                input.value = area.value;
            }
        }
        closeParamTextEditor();
    }

    function renderParamsRows() {
        var tbody = el('designParamsTbody');
        var html = '';
        editingParams.forEach(function (param, index) {
            html += '<tr data-index="' + index + '">' +
                '<td><input type="text" class="form-control" data-key="name" value="' + engine.escapeHtml(param.name) + '" /></td>' +
                '<td><input type="text" class="form-control" data-key="label" value="' + engine.escapeHtml(param.label) + '" /></td>' +
                '<td><select class="form-select" data-key="type">' +
                ['text', 'number', 'date', 'boolean', 'array', 'json'].map(function (type) {
                    return '<option value="' + type + '"' + (param.type === type ? ' selected' : '') + '>' + type + '</option>';
                }).join('') + '</select></td>' +
                // 默认值用 textarea（rows=1，外观和 input 一样）：<input type="text"> 会按 HTML 规范
                // 把换行丢掉，多行默认值（JSON 数组那种）根本存不住；textarea 才留得住换行，
                // 也允许直接把整段文本粘进表格这一格（粘贴时的换行不会被吃掉）。
                '<td><div class="bc-param-default"><textarea class="form-control bc-param-value" rows="1" spellcheck="false" data-key="defaultValue">' + engine.escapeHtml(param.defaultValue) + '</textarea>' +
                '<button type="button" class="bc-param-multiline" data-multiline="' + index + '" title="多行查看 / 编辑（可复制粘贴）" aria-label="多行查看默认值">多行</button></div></td>' +
                '<td style="text-align:center"><input type="checkbox" data-key="required"' + (param.required ? ' checked' : '') + ' /></td>' +
                '<td><button type="button" class="btn btn-outline-danger btn-sm" data-remove="' + index + '">删除</button></td>' +
                '</tr>';
        });
        if (!html) {
            html = '<tr><td colspan="6" class="bc-print-empty-cell">还没有参数，点下面的「+ 添加参数」。</td></tr>';
        }
        tbody.innerHTML = html;
    }

    function collectParamsFromTable() {
        var rows = el('designParamsTbody').querySelectorAll('tr[data-index]');
        var result = [];
        Array.prototype.forEach.call(rows, function (row) {
            var index = parseInt(row.getAttribute('data-index'), 10);
            var param = editingParams[index] || {};
            row.querySelectorAll('[data-key]').forEach(function (node) {
                var key = node.getAttribute('data-key');
                param[key] = node.type === 'checkbox' ? node.checked : node.value;
            });
            if (param.name) {
                result.push(param);
            }
        });
        return result;
    }

    /* ------------------------------------------------------------------ 预览 / 保存 */

    function previewCurrent() {
        var container = el('designPreviewStage');
        container.innerHTML = '';
        try {
            var result = engine.renderInto(container, state.doc, engine.sampleData(state.doc));
            var pageCount = result ? result.pages.length : 0;
            container.setAttribute('data-pages', String(pageCount));
            var hint = el('designPreviewHint');
            if (hint) {
                hint.textContent = pageCount > 1
                    ? '共 ' + pageCount + ' 页：预览默认「适应宽度」，多页可滚动；看整页版式点「适应整页」。'
                    : '放大后可滚动查看细节；打印按真实 mm 出图，与这里的缩放无关。';
            }
            // 每次打开都回到「适应宽度」（默认口径）：既不会只看一角（上次 200%），也不会小到看不清字
            state.previewZoomMode = 'width';
            openMask('designPreviewMask');
            // 弹窗刚加 .show：这一帧的 clientWidth/Height 还是 0，等布局完成再算比例
            window.requestAnimationFrame(function () { applyPreviewZoom('width'); });
        } catch (error) {
            toast('预览失败：' + error.message, true);
        }
    }

    var PREVIEW_ZOOM_MIN = 0.2;
    var PREVIEW_ZOOM_MAX = 4;
    var PREVIEW_ZOOM_STEP = 0.1;

    /**
     * 预览缩放：默认「适应整页」，另给「适应宽度 / 100% / ± 步进」，看不清字时自己放大看细节。
     * 早先多页是「按页数纵向平分高度」，3 页 A4 算出 0.18、被 0.2 下限夹住 ⇒ 纸面巴掌大、字全糊；
     * 现在比例只按**一张纸**算，多页让 .bc-print-preview-stage 纵向滚动。
     * 缩放写在 .rtpf-page 的 CSS zoom 上（页面本身仍是 mm 尺寸），打印时克隆体里会被清掉，所以不影响出纸尺寸。
     */
    function previewStageMetrics() {
        var stage = el('designPreviewStage');
        if (!stage || !stage.querySelector('.rtpf-page')) {
            return null;
        }
        // 这里不能再用 clientWidth/clientHeight：它们会随「当前有没有滚动条」变。
        // 第一次点「适应宽度」时还没有滚动条 → 按全宽算出 112%；纸面把纵向撑出滚动条后，
        // 同一个按钮第二次点就按 110% 算 —— 「点两次两个数」就是这么来的。
        // 所以量的是不含滚动条的固定内容盒（offset - border - padding），需要滚动的那一轴再显式扣掉滚动条宽度。
        var style = window.getComputedStyle(stage);
        var px = function (value) {
            return parseFloat(value) || 0;
        };
        var availW = stage.offsetWidth - px(style.borderLeftWidth) - px(style.borderRightWidth)
            - px(style.paddingLeft) - px(style.paddingRight) - 1;
        var availH = stage.offsetHeight - px(style.borderTopWidth) - px(style.borderBottomWidth)
            - px(style.paddingTop) - px(style.paddingBottom) - 1;
        if (availW <= 0 || availH <= 0) {
            return null;
        }
        return {
            stage: stage,
            availW: availW,
            availH: availH,
            scrollbar: scrollbarWidth(stage),
            widthPx: state.doc.page.width * MM_PX,
            heightPx: state.doc.page.height * MM_PX
        };
    }

    function clampPreviewZoom(value) {
        // 自动档必须向下取整：Math.round 向上进 1% 就会让纸面比可视区宽出 1~2px，滚出多余的滚动条；
        // 顺带把「点两次两个数」彻底掐掉。+1e-6 是给 1.1000000000000001 这类浮点尾巴留的余量。
        return Math.floor(Math.max(PREVIEW_ZOOM_MIN, Math.min(PREVIEW_ZOOM_MAX, value)) * 100 + 1e-6) / 100;
    }

    /** mode: 'fit' 适应整页 / 'width' 适应宽度 / 'actual' 100% / 'custom' 指定比例（value） */
    function applyPreviewZoom(mode, value) {
        var metrics = previewStageMetrics();
        if (!metrics) {
            return;
        }
        var zoom;
        if (mode === 'fit') {
            zoom = Math.min(metrics.availW / metrics.widthPx, metrics.availH / metrics.heightPx);
        } else if (mode === 'width') {
            // 「适应宽度」= 纸面横向铺满。A4 纵向一定超出，会出现纵向滚动条占掉十几像素：
            // 先按满宽试算，一旦确认纵向会溢出就把它扣掉，否则铺满后又宽出一条横向滚动条，
            // 或者再点一次时量到窄了 15px 的宽度 → 110%。
            var full = metrics.availW / metrics.widthPx;
            zoom = metrics.heightPx * full > metrics.availH
                ? (metrics.availW - metrics.scrollbar) / metrics.widthPx
                : full;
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
        state.previewZoom = clampPreviewZoom(zoom);

        Array.prototype.forEach.call(metrics.stage.querySelectorAll('.rtpf-page'), function (page) {
            page.style.zoom = state.previewZoom;
        });
        metrics.stage.setAttribute('data-zoom', String(state.previewZoom));
        // 放大到超出可视宽度时改成左对齐：flex 的 align-items:center 会把超宽内容顶进负向溢出区，
        // overflow:auto 滚不到左边（浏览器不给负 scrollLeft），表现为「左半页看不见」。
        metrics.stage.classList.toggle('is-overflow-x', metrics.widthPx * state.previewZoom > metrics.availW + 1);

        var text = el('designPreviewZoomText');
        if (text) {
            var label = mode === 'fit' ? '适应整页' : mode === 'width' ? '适应宽度' : mode === 'actual' ? '100%' : '';
            text.textContent = label
                ? label + ' · ' + Math.round(state.previewZoom * 100) + '%'
                : Math.round(state.previewZoom * 100) + '%';
        }
    }

    /** 兼容旧调用点：无参等价于「按当前模式重算」，未知模式按默认的「适应宽度」 */
    function fitPreviewZoom() {
        if (state.previewZoomMode === 'width') {
            applyPreviewZoom('width');
            return;
        }
        if (state.previewZoomMode === 'actual' || state.previewZoomMode === 'custom') {
            applyPreviewZoom(state.previewZoomMode, state.previewZoom);
            return;
        }
        applyPreviewZoom('fit');
    }

    /** 当前选择的模板类型：0=网页打印、1=蓝牙打印（CPCL）；下拉缺失时按网页打印 */
    function currentTemplateType() {
        var select = el('designTemplateType');
        if (!select) {
            return 0;
        }
        return String(select.value) === '1' ? 1 : 0;
    }

    /**
     * 保存模板。返回 Promise<boolean>：保存成功 true —— 「保存并离开」要等它的结果再决定关不关页面。
     */
    function save() {
        var code = el('designCode').value.trim();
        var name = el('designName').value.trim();
        if (!code) {
            toast('请先填写模板编码。', true);
            el('designCode').focus();
            return Promise.resolve(false);
        }
        if (!name) {
            toast('请先填写模板名称。', true);
            el('designName').focus();
            return Promise.resolve(false);
        }
        if (code.length > 20 || name.length > 20) {
            toast('编码与名称都不能超过 20 个字符。', true);
            return Promise.resolve(false);
        }

        state.doc.name = name;
        state.doc.params = (state.doc.params || []).filter(function (param) { return !!param.name; });

        var body = {
            code: code,
            name: name,
            category: el('designCategory').value.trim(),
            // 模板类型：0=网页打印、1=蓝牙打印（CPCL）。字段名与后端 SysPrintTemplateSaveDto.TemplateType 对齐
            templateType: currentTemplateType(),
            paramsDef: JSON.stringify(state.doc.params),
            content: JSON.stringify(state.doc)
        };
        // 新建时不能带 id：BaseCore 的 SaveDto.Id 是非空 decimal，传 null 会被反序列化拒成 400
        //（$.id: The JSON value could not be converted to System.Decimal），整条保存链路就断了。
        if (state.templateId) {
            body.id = state.templateId;
        }

        el('designSaveBtn').disabled = true;
        return apiPost('/api/print/templates/save', body).then(function () {
            toast('模板已保存。');
            state.dirty = false;
            // 新建保存成功后地址上不再保留 new=1：刷新页面按已有模板载入，而不是又生成一张空白纸
            leaveNewMode(code);
            // 已落库就没有草稿了：不清掉的话下次打开会拿旧草稿问「要不要恢复」
            clearDraft();
            return loadTemplateByCode(code).catch(function () { /* 重新加载失败不影响保存结果 */ })
                .then(function () { return true; });
        }).catch(function (error) {
            toast(error.message, true);
            return false;
        }).then(function (ok) {
            el('designSaveBtn').disabled = false;
            return ok;
        });
    }

    function loadTemplateByCode(code) {
        return apiPost('/api/print/templates/payload', { code: code }).then(function (result) {
            var payload = result.template || {};
            var doc;
            try {
                doc = JSON.parse(payload.content || '{}');
            } catch (e) {
                throw new Error('模板正文不是合法的 .rtpf 内容。');
            }
            state.doc = engine.normalize(doc);
            state.doc.name = payload.title || payload.name || state.doc.name;
            state.templateId = payload.id || '';
            state.version = payload.version || 1;
            el('designCode').value = payload.code || code;
            el('designName').value = state.doc.name;
            el('designCategory').value = payload.category || '';
            // 老模板没有 templateType 列值（后端默认 0），载入时按网页打印回填
            var typeSelect = el('designTemplateType');
            if (typeSelect) {
                typeSelect.value = String(payload.templateType === 1 ? 1 : 0);
            }
            clearSelection();
            renderPage();
            renderProps();
            renderParamList();
            // 从库里载入的内容是「干净起点」：清空历史，避免 Ctrl+Z 一步退回到上一个模板/空白纸
            history.stack = [];
            history.index = -1;
            history.timer = null;
            state.dirty = false;
            pushHistory();
            return state.doc;
        });
    }

    /* ------------------------------------------------------------------ 初始化 */

    function bind() {
        el('designSaveBtn').addEventListener('click', save);
        el('designPreviewBtn').addEventListener('click', previewCurrent);
        el('designPageSetupBtn').addEventListener('click', openPageSetup);
        el('designParamsBtn').addEventListener('click', openParams);

        el('designPageClose').addEventListener('click', function () { closeMask('designPageMask'); });
        el('designPageCancel').addEventListener('click', function () { closeMask('designPageMask'); });
        el('designPageOk').addEventListener('click', applyPageSetup);
        el('designPagePreset').addEventListener('change', function () {
            var value = el('designPagePreset').value;
            if (value === 'custom') {
                return;
            }
            var parts = value.split('x');
            el('designPageWidth').value = parts[0];
            el('designPageHeight').value = parts[1];
        });

        el('designParamsClose').addEventListener('click', function () { closeMask('designParamsMask'); });
        el('designParamsCancel').addEventListener('click', function () { closeMask('designParamsMask'); });
        el('designParamsAdd').addEventListener('click', function () {
            editingParams = collectParamsFromTable();
            editingParams.push({
                name: 'p' + (editingParams.length + 1),
                label: '参数' + (editingParams.length + 1),
                type: 'text',
                defaultValue: '',
                required: false
            });
            renderParamsRows();
        });
        el('designParamsTbody').addEventListener('click', function (event) {
            var multiline = event.target.closest('button[data-multiline]');
            if (multiline) {
                openParamTextEditor(parseInt(multiline.getAttribute('data-multiline'), 10));
                return;
            }
            var button = event.target.closest('button[data-remove]');
            if (!button) {
                return;
            }
            editingParams = collectParamsFromTable();
            editingParams.splice(parseInt(button.getAttribute('data-remove'), 10), 1);
            renderParamsRows();
        });
        el('designParamsOk').addEventListener('click', function () {
            state.doc.params = collectParamsFromTable();
            closeMask('designParamsMask');
            markDirty();
        });

        el('designParamTextClose').addEventListener('click', closeParamTextEditor);
        el('designParamTextCancel').addEventListener('click', closeParamTextEditor);
        el('designParamTextOk').addEventListener('click', commitParamTextEditor);

        // 表格列设置弹窗：行列操作走同一个委托（按钮只带 data-col-op），
        // 增删/排序都要先读回输入再重排，见 handleColumnDialogAction
        el('designColumnsClose').addEventListener('click', function () { closeMask('designColumnsMask'); });
        el('designColumnsCancel').addEventListener('click', function () { closeMask('designColumnsMask'); });
        el('designColumnsOk').addEventListener('click', applyColumnsDialog);
        el('designColumnsTbody').addEventListener('click', handleColumnDialogAction);
        el('designColumnsAdd').addEventListener('click', function () {
            var rows = readColumnInputs();
            rows.push({ title: '', field: '', width: 30, align: 'left' });
            renderColumnRows(rows);
            var inputs = el('designColumnsTbody').querySelectorAll('[data-col="title"]');
            if (inputs.length) {
                inputs[inputs.length - 1].focus();
            }
        });
        el('designColumnsClear').addEventListener('click', function () {
            renderColumnRows([]);
        });
        // Esc 关弹窗：上面那个 document keydown 遇到 INPUT/SELECT 会直接 return，
        // 用户正停在列名输入框里时按 Esc 就没反应，所以这里单独挂一条（命中弹窗才处理）
        document.addEventListener('keydown', function (event) {
            if (event.key !== 'Escape') {
                return;
            }
            var mask = el('designColumnsMask');
            if (mask && mask.classList.contains('show')) {
                closeMask('designColumnsMask');
            }
        });

        el('designPreviewClose').addEventListener('click', function () { closeMask('designPreviewMask'); });
        el('designPreviewCancel').addEventListener('click', function () { closeMask('designPreviewMask'); });
        el('designPreviewPrint').addEventListener('click', function () {
            var stage = el('designPreviewStage');
            if (!stage.querySelector('.rtpf-page')) {
                toast('还没有可打印的内容。', true);
                return;
            }
            var root = document.createElement('div');
            root.id = 'printPrintRoot';
            document.body.appendChild(root);
            Array.prototype.forEach.call(stage.querySelectorAll('.rtpf-page'), function (page) {
                var clone = page.cloneNode(true);
                // 预览里的自适应缩放不能带进打印：inline zoom/transform 一并清掉，纸面按真实 mm 出图
                clone.style.zoom = '';
                clone.style.transform = '';
                root.appendChild(clone);
            });
            var style = document.createElement('style');
            style.textContent = '@page { size: ' + state.doc.page.width + 'mm ' + state.doc.page.height + 'mm; margin: 0; }';
            document.head.appendChild(style);
            window.addEventListener('afterprint', function cleanup() {
                window.removeEventListener('afterprint', cleanup);
                root.remove();
                style.remove();
            });
            window.print();
            setTimeout(function () {
                root.remove();
                style.remove();
            }, 1500);
        });

        // 预览缩放工具条：默认「适应整页」，看不清字就切「适应宽度 / 100%」或按 ± 步进
        // （这里改的只是预览的可视比例，打印前 clone 会把内联 zoom 清掉，出纸始终按真实 mm）
        (function bindPreviewZoomButtons() {
            var pairs = [
                ['designPreviewZoomOut', function () { applyPreviewZoom('custom', state.previewZoom - PREVIEW_ZOOM_STEP); }],
                ['designPreviewZoomIn', function () { applyPreviewZoom('custom', state.previewZoom + PREVIEW_ZOOM_STEP); }],
                ['designPreviewZoomFit', function () { applyPreviewZoom('fit'); }],
                ['designPreviewZoomWidth', function () { applyPreviewZoom('width'); }],
                ['designPreviewZoomActual', function () { applyPreviewZoom('actual'); }]
            ];
            pairs.forEach(function (pair) {
                var button = el(pair[0]);
                if (button) {
                    button.addEventListener('click', pair[1]);
                }
            });
        })();

        // 网格开关：纯看图辅助，不写进 .rtpf、不参与 dirty，只在本机记一份偏好
        state.grid = readGridPreference();        syncGridButton();
        // 取不到按钮就跳过（老页面缓存/单独部署 wwwroot 时不该让整段 bind 抛错停掉后续监听）
        var gridBtn = el('designGridBtn');
        if (gridBtn) {
            gridBtn.addEventListener('click', toggleGrid);
        }

        // 底部快捷条：只挂一个委托，按钮靠 data-cmd 找到命令表里的实现（以后加按钮不必再改 JS）
        var quickbar = el('designQuickbar');
        if (quickbar) {
            quickbar.addEventListener('click', function (event) {
                var button = event.target.closest ? event.target.closest('[data-cmd]') : null;
                if (!button || button.disabled) {
                    return;
                }
                event.preventDefault();
                runCommand(button.getAttribute('data-cmd'));
            });
        }

        // 模板类型：切到蓝牙打印时给一句提示（CPCL 按点阵输出，复杂版式与网页打印会有细微差异）
        var typeSelect = el('designTemplateType');
        if (typeSelect) {
            typeSelect.addEventListener('change', function () {
                markDirty();
                if (currentTemplateType() === 1) {
                    toast('蓝牙打印按 CPCL 指令输出：文字/表格/图片会转成点阵，条码与二维码仍走原生指令。');
                }
            });
        }

        // 预览弹窗开着时窗口尺寸变了要重算自适应比例（否则拉窄窗口后预览会横向溢出）
        window.addEventListener('resize', function () {
            var mask = el('designPreviewMask');
            if (mask && mask.classList.contains('show')) {
                fitPreviewZoom();
            }
        });
        syncQuickbar();

        document.querySelectorAll('.bc-design-palette-item').forEach(function (button) {
            // 按钮默认不可拖（只有图片/链接/选中文本可拖），必须显式打开 draggable，
            // 这样老调色板按钮不用改 HTML 也能拖
            button.draggable = true;
            button.setAttribute('draggable', 'true');

            button.addEventListener('click', function () {
                addElement(button.getAttribute('data-add'));
            });

            // 两种入口并存：轻点 = 按默认位置新增（老习惯、键盘可达），拖动 = 落到鼠标位置。
            // 为什么 dragstart 必须 setData：浏览器要求拖动携带数据，不带数据在部分浏览器里
            // 直接被判定为拖动失败，drop 永远不会触发。
            button.addEventListener('dragstart', function (event) {
                var type = button.getAttribute('data-add');
                if (!DEFAULTS[type] || !event.dataTransfer) {
                    return;
                }
                event.dataTransfer.effectAllowed = 'copy';
                event.dataTransfer.setData(DND_TYPE, type);
                // 兼容只认 text/plain 的浏览器；值仍是类型键名，drop 侧会校验是不是已知类型
                event.dataTransfer.setData(DND_FALLBACK, type);
                button.classList.add('is-dragging');
            });

            button.addEventListener('dragend', function () {
                button.classList.remove('is-dragging');
                var page = el('designPage');
                if (page) {
                    page.classList.remove('is-drop-target');
                }
            });
        });

        // 编码/名称变更同步到 doc.name
        el('designName').addEventListener('change', function () {
            state.doc.name = el('designName').value.trim() || '未命名模板';
        });

        /* ---------- 撤销 / 重做 ---------- */
        var undoBtn = el('designUndoBtn');
        if (undoBtn) {
            undoBtn.addEventListener('click', undo);
        }
        var redoBtn = el('designRedoBtn');
        if (redoBtn) {
            redoBtn.addEventListener('click', redo);
        }
        document.addEventListener('keydown', function (event) {
            // 输入框/下拉里按 Ctrl+Z 保留浏览器自己的文本撤销：改字段就改字段，别把画布一起倒回去
            var target = event.target;
            if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' ||
                target.tagName === 'SELECT' || target.isContentEditable)) {
                return;
            }
            if (!(event.ctrlKey || event.metaKey)) {
                return;
            }
            var key = (event.key || '').toLowerCase();
            if (key === 'z' && !event.shiftKey) {
                event.preventDefault();
                undo();
            } else if (key === 'y' || (key === 'z' && event.shiftKey)) {
                event.preventDefault();
                redo();
            }
        });

        /* ---------- 离开确认（自建弹窗，不用浏览器的系统对话框） ---------- */
        el('designLeaveClose').addEventListener('click', function () { closeMask('designLeaveMask'); });
        el('designLeaveCancel').addEventListener('click', function () { closeMask('designLeaveMask'); });
        el('designLeaveDiscard').addEventListener('click', function () {
            // 不保存也先落一份草稿：下次打开还能恢复，等于「离开」不等于「丢弃」
            flushHistory();
            saveDraft();
            performLeave();
        });
        el('designLeaveSave').addEventListener('click', function () {
            var btn = el('designLeaveSave');
            btn.disabled = true;
            save().then(function (ok) {
                btn.disabled = false;
                if (ok) {
                    performLeave();
                }
            });
        });

        var back = document.querySelector('.bc-design-back');
        if (back) {
            // 走自己的确认弹窗，别直接跳走把改动丢了
            back.addEventListener('click', function (event) {
                event.preventDefault();
                requestLeave(function () { window.location.href = back.getAttribute('href') || '/print'; });
            });
        }
        var exitBtn = el('designExitBtn');
        if (exitBtn) {
            exitBtn.addEventListener('click', function () {
                requestLeave(closeDesignerWindow);
            });
        }

        /* ---------- 草稿恢复 ---------- */
        el('designDraftClose').addEventListener('click', function () { discardDraft(); });
        el('designDraftCloseBtn').addEventListener('click', function () { discardDraft(); });
        el('designDraftRestore').addEventListener('click', restoreDraft);

        // 关标签页不再挂 beforeunload（那个系统对话框改不了文案、也不好看，用户明确不要）。
        // 换法是：每次改动都往 localStorage 落一份草稿，下次打开自动问「要不要恢复」——
        // 万一用户直接关掉标签页，改动也不会丢，而且全程没有浏览器弹框。
    }

    /**
     * 空白模板也要有内容：至少画出纸面 + 一条示例文本。
     * 新建模板与「按 code 载入失败」都走这里——否则打开 /design 看到的就是一张空纸，
     * 分不清是「模板本来就是空的」还是「渲染没跑起来」。
     */
    function seedBlankTemplate() {
        state.doc = engine.create('未命名模板');
        state.selectedId = '';
        state.templateId = '';
        state.version = 1;
        state.doc.elements.push(Object.assign(engine.normalizeElement({
            type: 'text', x: 20, y: 18, w: 170, h: 12, text: '{{标题}}', fontSize: 18, bold: true, align: 'center'
        }, 0), { id: 'e-title' }));
        state.doc.elements.push(Object.assign(engine.normalizeElement({
            type: 'text', x: 20, y: 36, w: 170, h: 7, align: 'left',
            text: '示例文本：从左侧拖入控件，或在右侧属性面板修改内容。', fontSize: 9, color: '#475569'
        }, 1), { id: 'e-hint' }));
        state.doc.params = [{ name: '标题', label: '标题', type: 'text', defaultValue: '打印预览', required: false }];
        renderPage();
        renderProps();
        renderParamList();
        // 空白纸也是历史的起点：撤销不能从这里再往回退
        history.stack = [];
        history.index = -1;
        history.timer = null;
        state.dirty = false;
        pushHistory();
    }

    /** 「新增模板」默认编码：TPL + 年月日 + 4 位随机（15 字符，编码上限 20） */
    function suggestTemplateCode() {
        var now = new Date();
        var pad = function (n) { return (n < 10 ? '0' : '') + n; };
        var stamp = String(now.getFullYear()) + pad(now.getMonth() + 1) + pad(now.getDate());
        var rand = Math.random().toString(36).slice(2, 6).toUpperCase();
        return 'TPL' + stamp + rand;
    }

    /**
     * 从后台「新增模板」进来时（/design?new=1）的初始化信息：编码、名称、分类预填。
     * 地址上也可以带 code/name/category 覆盖默认值；纸面尺寸用引擎默认（B5 横向）。
     * 新建时 templateId 为空，保存会走 BaseCore 的 Add，创建人由令牌在服务端写。
     */
    function prefillNewTemplate(params) {
        isNewTemplate = true;
        var code = (params.get('code') || '').trim() || suggestTemplateCode();
        var name = (params.get('name') || '').trim() || '新模板';
        var category = (params.get('category') || '').trim();
        el('designCode').value = code;
        el('designName').value = name;
        el('designCategory').value = category;
        state.doc.name = name;
        state.templateId = '';
        state.version = 1;
        state.selectedId = '';
        renderPage();
        renderProps();
        // 预填的编码/名称是初始值，不是用户改的：保持"干净"，离开时不提示未保存
        state.dirty = false;
    }

    /** 新建保存成功后把地址上的 new=1 换成 code=…，刷新/再保存就按已有模板走 Upd */
    function leaveNewMode(code) {
        if (!isNewTemplate) {
            return;
        }
        isNewTemplate = false;
        try {
            var url = new URL(window.location.href);
            url.searchParams.delete('new');
            url.searchParams.set('code', code);
            window.history.replaceState(null, document.title, url.pathname + url.search);
        } catch (e) {
            /* 老内核不支持 URL：地址不改也能用，state.templateId 已经拿到 */
        }
    }

    function init() {
        bind();
        bindCanvas();
        bindZoomAndMinimap();
        bindRulers();
        bindLists();
        renderPage();
        renderProps();
        renderParamList();

        var params = new URLSearchParams(window.location.search);
        var code = params.get('code');
        var newTemplate = params.get('new') === '1';
        // 后台直达链接是 /design?code=…&embed=1#Token=…：令牌要先由 ticket.js 落会话，
        // 它成功后 reload 一次（令牌从地址上消失），那之后的这次加载才去取模板；
        // 否则会在会话建立之前打接口，先弹一个「登录状态已失效」的错误提示。
        var carryingToken = !!(params.get('token') || params.get('Token')) ||
            /(?:^#|&)(?:Token|token)=/.test(window.location.hash || '');
        if (carryingToken) {
            seedBlankTemplate();
            offerDraftRestore();
            return;
        }
        // 「新增模板」：空白纸 + 预填编码/名称，保存走 Add（创建人由令牌在服务端写）
        if (newTemplate) {
            seedBlankTemplate();
            prefillNewTemplate(params);
            offerDraftRestore();
            return;
        }
        if (!code) {
            seedBlankTemplate();
            offerDraftRestore();
            return;
        }
        el('designCode').value = code;
        loadTemplateByCode(code).catch(function (error) {
            toast(error.message, true);
            // 载入失败（模板不存在/接口异常）也要留一张可用的空白纸，不能停在空画布上
            seedBlankTemplate();
        }).then(function () {
            // 库里的内容画出来之后再看有没有本机草稿（顺序不能反：草稿要覆盖的是库里的版本）
            offerDraftRestore();
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();
