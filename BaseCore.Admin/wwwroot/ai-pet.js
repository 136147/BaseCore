/*
 * AI 智能宠物：悬浮球拖拽 + 贴边隐藏 + 页面动作执行（白名单）。
 *
 * 只负责「浏览器里的事」：拖动位置、贴边收进半张脸、按字段标题填表单、把当前表格读成文本。
 * 对话与动作决策在 C#（UiAiController）里，模型给的动作先由服务端过滤一遍，
 * 到这里再按白名单执行一次——两边都不允许跳出 navigate / fill / readTable 这三种。
 */
(function () {
    'use strict';

    var STORAGE_KEY = 'bc.aiPet.pos';
    var EDGE_HIDE_RATIO = 0.62;   // 贴边时藏起多少（留 38% 露在外面，还能点回来）
    var DRAG_THRESHOLD = 5;       // 位移小于这个值算点击，不算拖拽
    var EDGE_SNAP_DISTANCE = 32;  // 松手时离屏幕边缘小于这个距离才收进边缘
    var EDGE_MARGIN = 8;          // 收到边缘后留的缝

    var state = {
        initialized: false,
        root: null,
        dotNetRef: null,
        side: 'right',
        hidden: false,
        position: null
    };

    function clamp(value, min, max) {
        return value < min ? min : value > max ? max : value;
    }

    function readStored() {
        try {
            var raw = window.localStorage.getItem(STORAGE_KEY);
            if (!raw) { return null; }
            var parsed = JSON.parse(raw);
            if (parsed && typeof parsed.x === 'number' && typeof parsed.y === 'number') {
                return parsed;
            }
        } catch (e) { }
        return null;
    }

    function storePosition(x, y) {
        try {
            window.localStorage.setItem(STORAGE_KEY, JSON.stringify({ x: x, y: y }));
        } catch (e) { }
    }

    function viewport() {
        return {
            width: window.innerWidth || document.documentElement.clientWidth,
            height: window.innerHeight || document.documentElement.clientHeight
        };
    }

    function applyPosition(x, y) {
        if (!state.root) { return; }
        var vp = viewport();
        var anchor = state.root.querySelector('.bc-pet-anchor') || state.root;
        var rect = anchor.getBoundingClientRect();
        var width = rect.width || 56;
        var height = rect.height || 56;

        x = clamp(x, 8, Math.max(8, vp.width - width - 8));
        y = clamp(y, 8, Math.max(8, vp.height - height - 8));

        state.position = { x: x, y: y };
        anchor.style.left = x + 'px';
        anchor.style.top = y + 'px';
        anchor.style.right = 'auto';
        anchor.style.bottom = 'auto';
        // 拖到左半边就默认贴左边，松手收边方向跟随手指
        state.side = x + width / 2 < vp.width / 2 ? 'left' : 'right';
        state.root.setAttribute('data-pet-side', state.side);
        storePosition(x, y);
    }

    function setHidden(hidden) {
        if (!state.root) { return; }
        var anchor = state.root.querySelector('.bc-pet-anchor');
        if (!anchor) { return; }

        state.hidden = hidden;
        state.root.setAttribute('data-pet-side', state.side);
        anchor.classList.toggle('is-edge-hidden', hidden);
        anchor.classList.toggle('is-edge-left', state.side === 'left');
        anchor.classList.toggle('is-edge-right', state.side === 'right');

        var rect = anchor.getBoundingClientRect();
        var vp = viewport();
        var hiddenOffset = Math.round(rect.width * EDGE_HIDE_RATIO);

        if (hidden) {
            anchor.style.transform = state.side === 'left'
                ? 'translateX(-' + hiddenOffset + 'px)'
                : 'translateX(' + hiddenOffset + 'px)';
        } else {
            anchor.style.transform = 'translateX(0)';
        }
    }

    function restore() {
        var stored = readStored();
        if (stored) {
            applyPosition(stored.x, stored.y);
            return;
        }

        var vp = viewport();
        var anchor = state.root.querySelector('.bc-pet-anchor');
        var rect = anchor ? anchor.getBoundingClientRect() : { width: 56, height: 56 };
        applyPosition(vp.width - rect.width - 24, vp.height - rect.height - 96);
    }

    function bindDrag(anchor) {
        var dragging = false;
        var moved = false;
        var captured = false;
        var suppressClick = false;
        var pointerId = null;
        var startX = 0;
        var startY = 0;
        var originX = 0;
        var originY = 0;

        anchor.addEventListener('pointerdown', function (event) {
            if (event.button !== 0) { return; }
            if (event.target.closest('.bc-pet-close, .bc-pet-send, .bc-pet-action')) { return; }

            dragging = true;
            moved = false;
            captured = false;
            pointerId = event.pointerId;
            startX = event.clientX;
            startY = event.clientY;

            var rect = anchor.getBoundingClientRect();
            originX = rect.left;
            originY = rect.top;

            // 这里**不能**立刻 setPointerCapture：一旦捕获，真实鼠标松手时 click 的目标
            // 会变成被捕获的 anchor 本身，里面的 @onclick 收不到 —— 表现就是「点宠物没反应」。
            // 等确实拖动起来（超过阈值）再捕获。
            anchor.classList.add('is-dragging');
        });

        anchor.addEventListener('pointermove', function (event) {
            if (!dragging || event.pointerId !== pointerId) { return; }

            var dx = event.clientX - startX;
            var dy = event.clientY - startY;

            if (!moved && Math.abs(dx) + Math.abs(dy) < DRAG_THRESHOLD) { return; }
            moved = true;

            if (!captured) {
                captured = true;
                try { anchor.setPointerCapture(pointerId); } catch (e) { }
            }

            if (state.hidden) { setHidden(false); }
            applyPosition(originX + dx, originY + dy);
            event.preventDefault();
        });

        function endDrag(event) {
            if (!dragging || (pointerId !== null && event.pointerId !== pointerId)) { return; }

            dragging = false;
            pointerId = null;
            anchor.classList.remove('is-dragging');

            if (!moved) { return; }

            // 拖完松手浏览器还会补一个 click：吞掉它，否则拖动的同时面板会自己弹出来。
            suppressClick = true;
            setTimeout(function () { suppressClick = false; }, 0);

            // 只有「松手时已经贴着某一边」才收进边缘。
            // 以前是不管放哪儿都 setHidden(true)，等于给整块加 translateX(±62%)，
            // 在屏幕中间随便一放就自己往一侧挪半张脸（用户反馈「在中间怎么还会自动往右移动一点」）。
            var vp = viewport();
            var rect = anchor.getBoundingClientRect();
            var leftGap = rect.left;
            var rightGap = vp.width - rect.right;
            var nearLeft = leftGap <= EDGE_SNAP_DISTANCE;
            var nearRight = rightGap <= EDGE_SNAP_DISTANCE;

            if (!nearLeft && !nearRight) {
                setHidden(false);
                return;
            }

            state.side = nearLeft ? 'left' : 'right';
            applyPosition(
                nearLeft ? EDGE_MARGIN : vp.width - rect.width - EDGE_MARGIN,
                state.position ? state.position.y : rect.top);
            setHidden(true);
            if (state.dotNetRef) {
                state.dotNetRef.invokeMethodAsync('OnPetSnapped', state.side).catch(function () { });
            }
        }

        // 捕获阶段拦截：拖动结束那一次 click 不往 Blazor 走。
        anchor.addEventListener('click', function (event) {
            if (!suppressClick) { return; }
            suppressClick = false;
            event.preventDefault();
            event.stopPropagation();
        }, true);

        // 缩在边缘时点一下球：先把球展开回来，再让 Blazor 打开面板。
        // 不展开的话面板是弹出来了，球还半张脸贴在屏幕外，看着像「点了没反应」。
        anchor.addEventListener('click', function () {
            if (state.hidden) {
                setHidden(false);
            }
        });

        anchor.addEventListener('pointerup', endDrag);
        anchor.addEventListener('pointercancel', endDrag);

        anchor.addEventListener('dblclick', function () {
            setHidden(false);
            restore();
        });

        // 右键菜单在宠物上没有意义（会挡住面板、也容易误触），直接屏蔽。
        anchor.addEventListener('contextmenu', function (event) {
            event.preventDefault();
        });
    }

    function bindWindow() {
        window.addEventListener('resize', function () {
            if (!state.root || !state.position) { return; }
            applyPosition(state.position.x, state.position.y);
        });

        document.addEventListener('keydown', function (event) {
            if (event.key !== 'Escape') { return; }
            if (state.dotNetRef) {
                state.dotNetRef.invokeMethodAsync('OnEscapePressed').catch(function () { });
            }
        });
    }

    // ================= 页面动作（白名单） =================

    function findField(label) {
        if (!label) { return null; }
        var wanted = String(label).trim().replace(/[：:]\s*$/, '');
        if (!wanted) { return null; }

        var labels = Array.prototype.slice.call(document.querySelectorAll('.bc-content label, .bc-modal label, label'));
        for (var i = 0; i < labels.length; i++) {
            var text = (labels[i].textContent || '').trim().replace(/[：:]\s*$/, '');
            if (!text) { continue; }

            var matched = text === wanted || text.indexOf(wanted) >= 0 || wanted.indexOf(text) >= 0;
            if (!matched) { continue; }

            var container = labels[i].closest('.bc-form-row') || labels[i].parentElement;
            var field = container ? container.querySelector('input:not([type=hidden]):not([type=checkbox]):not([type=radio]), textarea, select') : null;
            if (field) { return field; }

            if (labels[i].htmlFor) {
                field = document.getElementById(labels[i].htmlFor);
                if (field) { return field; }
            }
        }

        return null;
    }

    function setNativeValue(element, value) {
        var proto = element.tagName === 'TEXTAREA'
            ? window.HTMLTextAreaElement.prototype
            : element.tagName === 'SELECT'
                ? window.HTMLSelectElement.prototype
                : window.HTMLInputElement.prototype;
        var descriptor = Object.getOwnPropertyDescriptor(proto, 'value');
        if (descriptor && descriptor.set) {
            descriptor.set.call(element, value);
        } else {
            element.value = value;
        }
        element.dispatchEvent(new Event('input', { bubbles: true }));
        element.dispatchEvent(new Event('change', { bubbles: true }));
    }

    function readTable() {
        var table = document.querySelector('.bc-content table');
        if (!table) { return ''; }

        var lines = [];
        var rows = table.querySelectorAll('tr');
        for (var i = 0; i < rows.length && lines.length < 200; i++) {
            var cells = rows[i].querySelectorAll('th, td');
            var texts = [];
            for (var c = 0; c < cells.length; c++) {
                var cell = (cells[c].innerText || '')
                    .replace(/[⇅▲▼↑↓]/g, ' ')
                    .replace(/\s+/g, ' ')
                    .trim();
                if (cell) { texts.push(cell); }
            }
            if (texts.length) { lines.push(texts.join(' | ')); }
        }

        return lines.join('\n');
    }

    // ================= 自动操作：填条件 / 点按钮 / 读结果 =================
    // 这一节是「宠物真的能替用户操作网页」的落点：
    // fill 过去只在表单 label 里找输入框，认不出网格的快捷查询条与表头查询行，
    // 所以「查 7 天内的操作日志」永远填不进去；click 则完全没有。
    // 现在一律按 data-* 属性定位（这些属性是 EntityCrud 自己渲染出来的稳定锚点），
    // 找不到才退回按可见文字匹配 —— 不依赖 DOM 顺序、也不碰 Blazor 的渲染树。

    function normText(value) {
        return String(value == null ? '' : value).replace(/[⇅▲▼↑↓]/g, ' ').replace(/\s+/g, ' ').trim();
    }

    function compactText(value) {
        return normText(value).replace(/\s+/g, '');
    }

    function isVisible(element) {
        if (!element) { return false; }
        if (element.getClientRects && element.getClientRects().length > 0) { return true; }
        return !!(element.offsetWidth || element.offsetHeight || element.offsetParent);
    }

    function isPetNode(element) {
        return !!(element && element.closest && element.closest('#bc-ai-pet'));
    }

    function contentScope() {
        return document.querySelector('.bc-content') || document.body;
    }

    function pad2(value) {
        return value < 10 ? '0' + value : '' + value;
    }

    function isoDate(date) {
        return date.getFullYear() + '-' + pad2(date.getMonth() + 1) + '-' + pad2(date.getDate());
    }

    function parseSingleDate(text) {
        var match = String(text || '').match(/^(\d{4})-(\d{1,2})(?:-(\d{1,2}))?$/);
        if (!match) { return ''; }
        return match[1] + '-' + pad2(parseInt(match[2], 10)) + '-' + pad2(parseInt(match[3] || '1', 10));
    }

    /**
     * 「近7天 / 最近七天 / 昨天 / 近一个月 / 2026-11-01 / 2026-11-01~2026-11-07」→ {from,to}。
     * 认不出来返回 null（调用方就只按纯文本填，不猜日期）。
     */
    function parseDateSpan(value) {
        var raw = compactText(value);
        if (!raw) { return null; }

        var parts = raw.split('~');
        if (parts.length !== 2) {
            parts = raw.split('至');
        }
        if (parts.length === 2) {
            var spanFrom = parseSingleDate(parts[0]);
            var spanTo = parseSingleDate(parts[1]);
            if (spanFrom && spanTo) { return { from: spanFrom, to: spanTo }; }
        }

        var single = parseSingleDate(raw);
        if (single) { return { from: single, to: single }; }

        var days = null;
        var dayMatch = raw.match(/(\d+)\s*(天|日)/);
        if (dayMatch) {
            days = parseInt(dayMatch[1], 10);
        } else if (/今天|今日/.test(raw)) {
            days = 0;
        } else if (/昨天|昨日/.test(raw)) {
            days = 1;
        } else if (/一周|一星期|七天|7天/.test(raw)) {
            days = 7;
        } else if (/半个月|半月|15天/.test(raw)) {
            days = 15;
        } else if (/一个月|30天/.test(raw)) {
            days = 30;
        }

        if (days === null) { return null; }

        var today = new Date();
        var from = new Date(today.getFullYear(), today.getMonth(), today.getDate() - days);
        return { from: isoDate(from), to: isoDate(today) };
    }

    /** 在 select 的选项里按 value 或文案找一项（「近7天」≈「近 7 天」）；找不到返回 null。 */
    function matchOption(select, value) {
        if (!select || !select.options) { return null; }
        var wanted = compactText(value);
        if (!wanted) { return null; }

        var loose = wanted.replace(/^(近|最近|过去|前)/, '');
        var partial = null;
        for (var i = 0; i < select.options.length; i++) {
            var option = select.options[i];
            var text = compactText(option.textContent);
            var val = compactText(option.value);
            if (!text && !val) { continue; }
            if (text === wanted || val === wanted) { return option; }
            if (!partial && loose) {
                if (text === loose || val === loose
                    || (text && text.indexOf(loose) >= 0)
                    || (loose && loose.indexOf(text) >= 0 && text.length >= 2)) {
                    partial = option;
                }
            }
        }

        return partial;
    }

    /** 快捷查询条里某一列的那一格（span.bc-quick-item[data-quick-field]）。 */
    function findQuickItem(field) {
        var wanted = compactText(field);
        if (!wanted) { return null; }

        var items = Array.prototype.slice.call(document.querySelectorAll('.bc-content [data-quick-field]'));
        var partial = null;
        for (var i = 0; i < items.length; i++) {
            var name = compactText(items[i].getAttribute('data-quick-field'));
            var title = compactText(items[i].getAttribute('title'));
            if (name === wanted || title === wanted) { return items[i]; }
            if (!partial && ((title && title.indexOf(wanted) >= 0) || (title && wanted.indexOf(title) >= 0) || (name && name.toLowerCase() === wanted.toLowerCase()))) {
                partial = items[i];
            }
        }

        return partial;
    }

    /** 表头查询行里某一列的那一格：先按控件上的字段名命中，再按表头文字定位列序号。 */
    function findFilterCell(field) {
        var row = document.querySelector('.bc-content tr.bc-filter-row');
        if (!row) { return null; }

        var wanted = compactText(field);
        if (!wanted) { return null; }

        var calls = row.children;
        var i;
        for (i = 0; i < calls.length; i++) {
            var input = calls[i].querySelector('[data-column-filter-input]');
            if (!input) { continue; }
            var name = compactText(input.getAttribute('data-column-filter-input'));
            if (name && (name === wanted || name.toLowerCase() === wanted.toLowerCase())) { return calls[i]; }
        }

        var headers = document.querySelectorAll('.bc-content thead tr:not(.bc-filter-row) th');
        for (i = 0; i < headers.length && i < calls.length; i++) {
            var text = compactText(headers[i].textContent);
            if (!text) { continue; }
            if (text === wanted || text.indexOf(wanted) >= 0 || (wanted.indexOf(text) >= 0 && text.length >= 2)) { return calls[i]; }
        }

        return null;
    }

    function setFilterValue(element, value) {
        element.focus();
        setNativeValue(element, value);
        element.blur();
    }

    /**
     * 往「查询条件」里填一个值：快捷查询条 → 表头查询行 → 表单字段，命中即返回一句描述（全部没命中返回空串）。
     * 描述会回显在宠物面板里（如「快捷查询 · 操作时间 = 近 7 天」），让用户看得见到底填了什么。
     */
    function applyFilter(field, value) {
        var text = value == null ? '' : String(value);
        var item = findQuickItem(field);
        if (item) {
            var label = normText(item.getAttribute('title')) || normText(field);
            var range = item.querySelector('[data-quick-range]');
            if (range) {
                var option = matchOption(range, text);
                if (option) {
                    setNativeValue(range, option.value);
                    return '快捷查询 · ' + label + ' = ' + normText(option.textContent);
                }
            }

            var dateInput = item.querySelector('[data-quick-date]');
            if (dateInput) {
                var span = parseDateSpan(text);
                if (!span && /^\d{4}-\d{2}-\d{2}$/.test(text.trim())) {
                    span = { from: text.trim(), to: '' };
                }
                if (span) {
                    setNativeValue(dateInput, span.from);
                    var dateTo = item.querySelector('[data-quick-date-to]');
                    if (dateTo && span.to) { setNativeValue(dateTo, span.to); }
                    return '快捷查询 · ' + label + ' = ' + (span.to ? span.from + '~' + span.to : span.from);
                }
            }

            var select = item.querySelector('[data-quick-select]');
            if (select) {
                var picked = matchOption(select, text);
                if (picked) {
                    setNativeValue(select, picked.value);
                    return '快捷查询 · ' + label + ' = ' + normText(picked.textContent);
                }
                return '';
            }

            var textInput = item.querySelector('[data-quick-text]');
            if (textInput) {
                setFilterValue(textInput, text);
                return '快捷查询 · ' + label + ' = ' + text;
            }
        }

        var cell = findFilterCell(field);
        if (cell) {
            var input = cell.querySelector('[data-column-filter-input]');
            if (input) {
                var title = normText(field);
                if (input.tagName === 'SELECT') {
                    var selected = matchOption(input, text);
                    if (selected) {
                        setNativeValue(input, selected.value);
                        return '表头查询 · ' + title + ' = ' + normText(selected.textContent);
                    }
                } else if (input.type === 'date') {
                    var cellSpan = parseDateSpan(text);
                    if (cellSpan) {
                        setNativeValue(input, cellSpan.from);
                        var cellTo = cell.querySelector('[data-column-filter-to]');
                        if (cellTo && cellSpan.to) { setNativeValue(cellTo, cellSpan.to); }
                        return '表头查询 · ' + title + ' = ' + (cellSpan.to ? cellSpan.from + '~' + cellSpan.to : cellSpan.from);
                    }
                } else {
                    setFilterValue(input, text);
                    return '表头查询 · ' + title + ' = ' + text;
                }
            }
        }

        var formField = findField(field);
        if (formField) {
            if (formField.tagName === 'SELECT') {
                var formOption = matchOption(formField, text);
                if (!formOption) { return ''; }
                setNativeValue(formField, formOption.value);
                return '表单 · ' + normText(field) + ' = ' + normText(formOption.textContent);
            }
            setFilterValue(formField, text);
            return '表单 · ' + normText(field) + ' = ' + text;
        }

        return '';
    }

    /** 按按钮文字（或受控 key）找可点的元素；跳过宠物面板自己与表头排序按钮。 */
    function findClickTarget(target) {
        var key = compactText(target);
        if (!key) { return null; }

        var scope = contentScope();
        var keyed = {
            '列设置': '[data-column-settings]',
            'columns': '[data-column-settings]',
            'columnsettings': '[data-column-settings]',
            '重置': '[data-reset-filters]',
            'reset': '[data-reset-filters]'
        };
        if (keyed[key]) {
            var keyedEl = scope.querySelector(keyed[key]);
            if (keyedEl) { return keyedEl; }
        }

        var candidates = Array.prototype.slice.call(scope.querySelectorAll('button, a, [role="button"]'));
        var partial = null;
        for (var i = 0; i < candidates.length; i++) {
            var element = candidates[i];
            if (isPetNode(element) || element.closest('thead') || !isVisible(element)) { continue; }
            var text = compactText(element.textContent);
            if (!text) { continue; }
            if (text === key) { return element; }
            if (!partial && (text.indexOf(key) >= 0 || (key.indexOf(text) >= 0 && text.length >= 2))) { partial = element; }
        }

        return partial;
    }

    /** 点一个按钮：返回它的文字；找不到返回空串；禁用返回「disabled:文字」。 */
    function clickTarget(target) {
        var element = findClickTarget(target);
        if (!element) { return ''; }

        var text = normText(element.textContent) || normText(target);
        if (element.disabled || element.getAttribute('aria-disabled') === 'true') {
            return 'disabled:' + text;
        }

        if (element.scrollIntoView) {
            try { element.scrollIntoView({ block: 'center' }); } catch (error) { /* 老浏览器不认参数，忽略 */ }
        }

        element.click();
        return text;
    }

    /**
     * 页面上「日期类查询条件」的候选：快捷查询条的日期列优先，其次表头查询行的日期框。
     * 返回 [{kind,label,element,item|cell}]，按页面顺序。
     */
    function dateColumnCandidates() {
        var scope = contentScope();
        var list = [];

        var quick = scope.querySelectorAll('.bc-toolbar[data-quick-bar] [data-quick-field]');
        for (var i = 0; i < quick.length; i++) {
            var item = quick[i];
            var control = item.querySelector('[data-quick-range]') || item.querySelector('[data-quick-date]') || item.querySelector('[data-quick-month]');
            if (!control) { continue; }
            var label = normText(item.getAttribute('title'));
            if (!label) {
                var labelNode = item.querySelector('.bc-quick-label');
                label = labelNode ? normText(labelNode.textContent) : '';
            }
            if (!label) { continue; }
            list.push({ kind: 'quick', label: label, element: control, item: item });
        }

        var row = scope.querySelector('tr.bc-filter-row');
        if (row) {
            var headers = scope.querySelectorAll('.bc-content thead tr:not(.bc-filter-row) th');
            var cells = row.children;
            for (var c = 0; c < cells.length; c++) {
                var input = cells[c].querySelector('input[type=date][data-column-filter-input]');
                if (!input) { continue; }
                var title = headers[c] ? normText(headers[c].textContent) : '';
                if (!title) { continue; }
                list.push({ kind: 'header', label: title, element: input, cell: cells[c] });
            }
        }

        return list;
    }

    /** 页面上有哪些日期条件（只报标题），给模型挑字段用。 */
    function dateFieldTitles() {
        var candidates = dateColumnCandidates();
        var titles = [];
        for (var i = 0; i < candidates.length; i++) {
            if (titles.indexOf(candidates[i].label) < 0) { titles.push(candidates[i].label); }
        }
        return titles;
    }

    /**
     * 自动挑页面上的日期条件填一个区间：快捷条的下拉（近 7 天）→ 快捷条日期框 → 表头查询行日期框。
     * 返回一句描述（如「发送时间 = 2026-11-18~2026-11-24」）；这一页没有日期条件时返回空串。
     */
    function autoDateFilter(value) {
        var text = value == null ? '' : String(value);
        var candidates = dateColumnCandidates();
        for (var i = 0; i < candidates.length; i++) {
            var candidate = candidates[i];

            if (candidate.kind === 'quick') {
                var range = candidate.item.querySelector('[data-quick-range]');
                if (range) {
                    var option = matchOption(range, text);
                    if (option) {
                        setNativeValue(range, option.value);
                        return candidate.label + ' = ' + normText(option.textContent);
                    }
                    continue;
                }

                var span = parseDateSpan(text);
                if (!span) { continue; }
                setNativeValue(candidate.element, span.from);
                var toInput = candidate.item.querySelector('[data-quick-date-to]');
                if (toInput && span.to) { setNativeValue(toInput, span.to); }
                return candidate.label + ' = ' + (span.to ? span.from + '~' + span.to : span.from);
            }

            var headerSpan = parseDateSpan(text);
            if (!headerSpan) { continue; }
            setNativeValue(candidate.element, headerSpan.from);
            var cellTo = candidate.cell.querySelector('[data-column-filter-to]');
            if (cellTo && headerSpan.to) { setNativeValue(cellTo, headerSpan.to); }
            return candidate.label + ' = ' + (headerSpan.to ? headerSpan.from + '~' + headerSpan.to : headerSpan.from);
        }

        return '';
    }

    /** 给模型的页面结构摘要：列名、行数、可点按钮、已有查询条件（JSON 字符串，过长截断）。 */
    function pageContext() {
        var scope = contentScope();
        var context = {
            path: location.pathname,
            title: normText(document.title),
            buttons: [],
            filters: []
        };

        var table = scope.querySelector('table');
        if (table) {
            var columns = [];
            var heads = table.querySelectorAll('thead th');
            for (var i = 0; i < heads.length && columns.length < 16; i++) {
                var headText = normText(heads[i].textContent);
                if (headText) { columns.push(headText); }
            }
            context.table = { columns: columns, rows: table.querySelectorAll('tbody tr').length };
        }

        var dates = dateFieldTitles();
        if (dates.length) { context.dateFields = dates; }

        var buttons = scope.querySelectorAll('button, a');
        for (var b = 0; b < buttons.length && context.buttons.length < 20; b++) {
            var element = buttons[b];
            if (isPetNode(element) || element.closest('thead') || !isVisible(element)) { continue; }
            var label = normText(element.textContent);
            if (!label || label.length < 2 || label.length > 12) { continue; }
            if (context.buttons.indexOf(label) < 0) { context.buttons.push(label); }
        }

        var filterRow = scope.querySelector('tr.bc-filter-row');
        if (filterRow) {
            var headers = scope.querySelectorAll('thead tr:not(.bc-filter-row) th');
            var cells = filterRow.children;
            for (var c = 0; c < cells.length; c++) {
                var input = cells[c].querySelector('[data-column-filter-input]');
                if (!input || !input.value) { continue; }
                var name = headers[c] ? normText(headers[c].textContent) : input.getAttribute('data-column-filter-input');
                var mode = input.tagName === 'SELECT' ? 'enum' : (input.type === 'date' ? 'date' : 'text');
                var value = input.value;
                var toInput = cells[c].querySelector('[data-column-filter-to]');
                if (toInput && toInput.value) { value = value + '~' + toInput.value; }
                context.filters.push({ name: name || '', mode: mode, value: value });
            }
        }

        var fuzzy = scope.querySelector('[data-quick-fuzzy]');
        if (fuzzy && fuzzy.value) { context.keyword = fuzzy.value; }

        try {
            var json = JSON.stringify(context);
            return json.length > 1500 ? json.substring(0, 1500) : json;
        } catch (error) {
            return '';
        }
    }

    /** 只读表头 + 前几行：自动执行完查询后给用户看一眼结果，不把 20 行全倒进面板。 */
    function tableBrief(limit) {
        var table = document.querySelector('.bc-content table');
        if (!table) { return ''; }

        var max = Math.max(2, Math.min((limit || 5) + 1, 21));
        var rows = table.querySelectorAll('tr');
        var lines = [];
        for (var i = 0; i < rows.length && lines.length < max; i++) {
            var cells = rows[i].querySelectorAll('th, td');
            var texts = [];
            for (var c = 0; c < cells.length; c++) {
                var text = normText(cells[c].innerText || '');
                if (text) { texts.push(text); }
            }
            if (texts.length) { lines.push(texts.join(' | ')); }
        }

        return lines.length > 1 ? lines.join('\n') : '';
    }

    // ================= 文件上传（只能「帮用户选」，不能替用户选） =================

    /**
     * 宠物的 📎 与页面上传框之间的桥：
     * 浏览器不允许脚本替用户挑文件，但允许脚本把**用户已经挑好的** File 写进 input.files
     * （DataTransfer → input.files → 派发 change）。所以流程是
     * 「AI 建议 upload → 记下页面上的目标 input[type=file] → 用户在宠物面板里点 📎 选文件 → 我们把文件塞给目标并触发 change」，
     * 真正的上传仍然由页面自己的控件发起，AI 不读文件内容、也不直接调上传接口。
     */
    var uploadState = { target: null };

    function findFileInput(label) {
        var inputs = Array.prototype.slice.call(document.querySelectorAll('input[type=file]'))
            .filter(function (el) { return el.id !== 'bc-pet-file' && !el.disabled; });
        if (!inputs.length) { return null; }
        if (!label) { return inputs[0]; }

        var wanted = String(label).trim().replace(/[：:]\s*$/, '');
        if (!wanted) { return inputs[0]; }

        for (var i = 0; i < inputs.length; i++) {
            var container = inputs[i].closest('.bc-form-row, .bc-modal, .bc-card, tr, .form-group') || inputs[i].parentElement;
            var text = container ? String(container.textContent || '') : '';
            if (text.indexOf(wanted) >= 0) { return inputs[i]; }
        }

        return inputs[0];
    }

    function notifyDotNet(method, payload) {
        if (!state.dotNetRef) { return; }
        try {
            state.dotNetRef.invokeMethodAsync(method, payload || '').catch(function () { });
        } catch (error) {
            /* 电路已经断开：没什么可提示的 */
        }
    }

    function onPetFileChange(event) {
        var picker = event.target;
        if (!picker || picker.id !== 'bc-pet-file') { return; }

        var target = uploadState.target;
        var files = picker.files ? Array.prototype.slice.call(picker.files) : [];
        picker.value = '';
        if (!target || !files.length) { return; }

        try {
            var transfer = new DataTransfer();
            for (var i = 0; i < files.length; i++) { transfer.items.add(files[i]); }
            target.files = transfer.files;
            target.dispatchEvent(new Event('input', { bubbles: true }));
            target.dispatchEvent(new Event('change', { bubbles: true }));
        } catch (error) {
            notifyDotNet('OnFileRejected', '这个上传框接不住脚本塞进去的文件，请直接在页面上手动选。');
            return;
        }

        notifyDotNet('OnFileAttached', files.map(function (file) { return file.name; }).join('、'));
    }

    /// 宠物输入框：回车发送交给 Blazor，这里只拦掉「插入换行」这个默认动作——
    /// 不然发送后框里会残留一个空行，看着像没清干净（2026-11-25）。
    function bindEnterKey(root) {
        var box = root ? root.querySelector('.bc-pet-input textarea') : null;
        if (!box || box.dataset.bcEnterBound === '1') { return; }
        box.dataset.bcEnterBound = '1';
        box.addEventListener('keydown', function (e) {
            if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); }
        });
    }

    function bindFilePicker() {
        document.addEventListener('change', onPetFileChange, true);
    }

    function unbindFilePicker() {
        document.removeEventListener('change', onPetFileChange, true);
        uploadState.target = null;
    }

    // 页面导览：不用 AI，直接把「这一页有什么」读成一段人能看懂的话。
    // 只读 DOM，不发请求，所以没配密钥时宠物也有事可做。
    function pageDigest() {
        var scope = document.querySelector('.bc-content') || document.body;
        var lines = [];
        var title = (document.title || '').trim();
        lines.push('页面：' + (title || '(没有标题)'));

        var modalTitles = [];
        var masks = document.querySelectorAll('.bc-modal-mask.show');
        for (var m = 0; m < masks.length; m++) {
            var head = masks[m].querySelector('.bc-modal-title, h3, h4');
            if (head) {
                var mt = (head.textContent || '').trim();
                if (mt) { modalTitles.push(mt); }
            }
        }
        if (modalTitles.length) { lines.push('当前打开的弹窗：' + modalTitles.join('、')); }

        var table = scope.querySelector('table');
        if (table) {
            var columns = [];
            var ths = table.querySelectorAll('thead th');
            for (var j = 0; j < ths.length; j++) {
                // 表头里混着排序箭头（⇅）、表头筛选下拉的全部选项和换行，
                // 直接读 textContent 会把「全部待审核启用试用中…」整串吞进列名，所以先克隆再摘掉 select。
                var copy = ths[j].cloneNode(true);
                var selects = copy.querySelectorAll('select');
                for (var s = 0; s < selects.length; s++) {
                    if (selects[s].parentNode) { selects[s].parentNode.removeChild(selects[s]); }
                }
                var ct = (copy.textContent || '')
                    .replace(/[⇅▲▼↑↓]/g, ' ')
                    .replace(/\s+/g, ' ')
                    .trim();
                if (ct && ct !== '操作' && /[\u4e00-\u9fa5A-Za-z]/.test(ct)) { columns.push(ct); }
            }
            var rows = table.querySelectorAll('tbody tr').length;
            if (columns.length) {
                lines.push('列表列：' + columns.join(' | '));
            }
            if (rows) {
                lines.push('列表当前有 ' + rows + ' 行（可以说「把表格整理成清单」）。');
            }
        }

        var labels = [];
        var fields = scope.querySelectorAll('input:not([type=hidden]):not([type=file]), textarea, select');
        for (var i = 0; i < fields.length && labels.length < 24; i++) {
            var el = fields[i];
            var box = el.closest('.bc-form-row, .bc-field, .form-group, .bc-card, .bc-modal');
            var text = '';
            if (box) {
                var label = box.querySelector('label');
                if (label) { text = (label.textContent || '').trim(); }
            }
            if (!text) { text = (el.getAttribute('aria-label') || el.getAttribute('placeholder') || '').trim(); }
            text = text.replace(/[:：\s]+$/, '');
            if (text && labels.indexOf(text) < 0) { labels.push(text); }
        }
        if (labels.length) { lines.push('可填写字段：' + labels.join('、')); }

        var buttons = [];
        var nodes = scope.querySelectorAll('button, a.bc-btn');
        for (var k = 0; k < nodes.length && buttons.length < 24; k++) {
            var node = nodes[k];
            if (node.offsetParent === null) { continue; }
            // 表头的排序按钮、筛选按钮不算「页面上的操作」，列进导览只会把真正的按钮挤掉
            if (node.closest('thead')) { continue; }
            var bt = (node.textContent || '')
                .replace(/[⇅▲▼↑↓]/g, '')
                .replace(/\s+/g, '')
                .trim();
            if (bt.length >= 2 && bt.length <= 10 && buttons.indexOf(bt) < 0) { buttons.push(bt); }
        }
        if (buttons.length) { lines.push('页面上的按钮：' + buttons.join('、')); }

        lines.push('');
        lines.push('可以让我做：解释这一页、整理表格、填查询条件、点按钮（查询/重置/列设置）、带你去别的页面。');
        return lines.join('\n');
    }

    // ================= 离线语音：录音 + 朗读 =================
    // 识别在后端（本地 Vosk 模型）做，这里只负责「录一段 16kHz 单声道 WAV 的 base64」和「用系统语音朗读」。
    // 不引入云服务：getUserMedia 只拿本机麦克风，speechSynthesis 用的是操作系统里已装的语音（Windows 本地、离线）。

    // 交互口径（2026-11-22 按用户反馈重做）：
    //   点一下 🎤 开始听 → 检测到人声后静音 1.3 秒自动结束并识别（不用再点一次）；
    //   想立刻结束或反悔，点 ⏹ / 「取消」/ Esc。
    //   录音直接用 16kHz 的 AudioContext，不再走 OfflineAudioContext 重采样——后者在部分机器上
    //   startRendering() 不返回，表现就是「点停止没反应」。
    var recorder = null;
    var SILENCE_MS = 1300;     // 说完后静音多久算说完
    var MAX_RECORD_MS = 20000; // 一直说个不停的上限
    var EMPTY_TIMEOUT_MS = 8000; // 一直没人说话，别让麦克风白开着

    function petRoot() { return document.getElementById('bc-ai-pet'); }

    function setLevel(value) {
        var root = petRoot();
        if (root) { root.style.setProperty('--pet-level', String(value)); }
    }

    // 录音状态由 JS 自己先画出来（只在根节点加/去 class），不等 Blazor 重渲染。
    // 为什么：电路在重连/刚断开时渲染会失败，用户点了麦克风却什么也看不见，就是「点了没反应」。
    // 为什么只动 class、不动按钮里的文字：按钮里的图标/计时都是 Blazor 渲染出来的节点，
    // 外部改掉它的文字，Blazor 下一次补丁就会按旧渲染树算错位置，抛
    // `Failed to execute 'appendChild' on 'Node': Invalid or unexpected token` 并把电路带断。
    function setRecordingUi(on) {
        var root = petRoot();
        if (!root) { return; }

        if (on) { root.classList.add('is-recording'); } else { root.classList.remove('is-recording'); }
    }

    // 说明：这里原来有个 updateTimer，每 100ms 往 #bc-pet-timer 写 "0.8s"。
    // 那个 span 是 Blazor 渲染出来的节点，外部改它的文字会让 Blazor 下一次 DOM 补丁算错位置
    // （表现为 insertMarkup 抛 "Failed to execute 'appendChild' on 'Node'"，电路跟着断），
    // 所以计时器已经删掉，录音进度只靠波形的 --pet-level 动画表达。**不要再往 Blazor 的节点里写文字。**

    function releaseRecorder() {
        if (!recorder) { return null; }
        var rec = recorder;
        recorder = null;

        if (rec.tick) { clearInterval(rec.tick); }
        try { rec.processor.onaudioprocess = null; } catch (error) { /* 已移除 */ }
        try { rec.processor.disconnect(); } catch (error) { /* 已断开 */ }
        try { rec.source.disconnect(); } catch (error) { /* 已断开 */ }
        try { rec.mute.disconnect(); } catch (error) { /* 已断开 */ }
        try { rec.stream.getTracks().forEach(function (track) { track.stop(); }); } catch (error) { /* 流已关 */ }
        try { rec.ctx.close(); } catch (error) { /* 已关闭 */ }
        setLevel(0);
        setRecordingUi(false);
        return rec;
    }

    /// 开始录音：返回 {ok:true} 或 {ok:false,message:"…"}（JSON 字符串，C# 侧解析后直接给用户看）
    async function startRecording() {
        releaseRecorder();

        if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
            return JSON.stringify({ ok: false, message: '这个浏览器不支持录音（缺少 getUserMedia）。' });
        }

        var AudioCtor = window.AudioContext || window.webkitAudioContext;
        if (!AudioCtor) {
            return JSON.stringify({ ok: false, message: '这个浏览器不支持 Web Audio 录音。' });
        }

        var stream;
        try {
            stream = await navigator.mediaDevices.getUserMedia({
                audio: { channelCount: 1, echoCancellation: true, noiseSuppression: true, autoGainControl: true }
            });
        } catch (error) {
            var name = error && error.name ? error.name : '';
            var message = name === 'NotAllowedError' || name === 'SecurityError'
                ? '麦克风权限被拒绝了。点地址栏左侧的站点图标允许麦克风，或用 https / 127.0.0.1 访问后再试。'
                : name === 'NotFoundError' || name === 'DevicesNotFoundError'
                    ? '这台机器上没有可用的麦克风。'
                    : '打不开麦克风：' + (error && error.message ? error.message : '未知错误');
            return JSON.stringify({ ok: false, message: message });
        }

        var ctx;
        try { ctx = new AudioCtor({ sampleRate: 16000 }); } catch (error) { ctx = new AudioCtor(); }
        if (ctx.state === 'suspended' && ctx.resume) { try { await ctx.resume(); } catch (error) { /* 忽略 */ } }

        var source = ctx.createMediaStreamSource(stream);
        var processor = ctx.createScriptProcessor(4096, 1, 1);
        var mute = ctx.createGain();
        // 静音节点：音频图必须通到 destination，onaudioprocess 才会持续触发；gain=0 就不会外放自己的声音
        mute.gain.value = 0;
        var chunks = [];

        var rec = {
            ctx: ctx, stream: stream, source: source, processor: processor, mute: mute,
            chunks: chunks, rate: ctx.sampleRate, startedAt: Date.now(),
            hasVoice: false, lastVoiceAt: Date.now(), autoStopping: false
        };

        processor.onaudioprocess = function (event) {
            if (recorder !== rec) { return; }

            var data = event.inputBuffer.getChannelData(0);
            chunks.push(new Float32Array(data));

            var sum = 0;
            for (var i = 0; i < data.length; i += 4) {
                var sample = data[i];
                sum += sample * sample;
            }
            var rms = Math.sqrt(sum / Math.max(1, data.length / 4));
            setLevel(Math.min(1, rms * 14));

            var now = Date.now();
            if (rms > 0.012) {
                rec.hasVoice = true;
                rec.lastVoiceAt = now;
            }

            var idle = now - rec.lastVoiceAt;
            var elapsed = now - rec.startedAt;
            var done = (rec.hasVoice && idle > SILENCE_MS)
                || elapsed > MAX_RECORD_MS
                || (!rec.hasVoice && elapsed > EMPTY_TIMEOUT_MS);

            if (done && !rec.autoStopping) {
                rec.autoStopping = true;
                setLevel(0);
                notifyDotNet('OnRecorderAutoStop', rec.hasVoice && idle > SILENCE_MS ? 'silence' : 'timeout');
            }
        };

        source.connect(processor);
        processor.connect(mute);
        mute.connect(ctx.destination);

        recorder = rec;
        setRecordingUi(true);

        return JSON.stringify({ ok: true });
    }

    /// 停止录音：返回 {audio:base64, ms:毫秒, reason:"…", message:"失败原因"}（JSON 字符串）
    async function stopRecording(reason) {
        var rec = releaseRecorder();
        var spent = rec ? Date.now() - rec.startedAt : 0;
        var why = reason || 'manual';

        if (!rec) {
            return JSON.stringify({ audio: '', ms: spent, reason: why, message: '刚才没有在录音。' });
        }

        try {
            var total = rec.chunks.reduce(function (n, chunk) { return n + chunk.length; }, 0);
            if (!total) {
                return JSON.stringify({ audio: '', ms: spent, reason: why, message: '没有录到音频，麦克风可能被其它程序占用了。' });
            }

            var merged = new Float32Array(total);
            var offset = 0;
            rec.chunks.forEach(function (chunk) {
                merged.set(chunk, offset);
                offset += chunk.length;
            });

            var samples = rec.rate === 16000 ? merged : resampleLinear(merged, rec.rate);
            return JSON.stringify({ audio: encodeWavBase64(samples, 16000), ms: spent, reason: why });
        } catch (error) {
            return JSON.stringify({ audio: '', ms: spent, reason: why, message: '录音处理失败：' + (error && error.message ? error.message : '未知错误') });
        }
    }

    /// 同步线性重采样（只在浏览器不支持 16kHz AudioContext 时兜底，不依赖 OfflineAudioContext）
    function resampleLinear(input, fromRate) {
        if (!fromRate || fromRate === 16000) { return input; }

        var ratio = fromRate / 16000;
        var length = Math.max(1, Math.floor(input.length / ratio));
        var output = new Float32Array(length);
        for (var i = 0; i < length; i++) {
            var position = i * ratio;
            var low = Math.floor(position);
            var high = Math.min(input.length - 1, low + 1);
            var fraction = position - low;
            output[i] = input[low] * (1 - fraction) + input[high] * fraction;
        }
        return output;
    }

    function encodeWavBase64(samples, sampleRate) {
        var buffer = new ArrayBuffer(44 + samples.length * 2);
        var view = new DataView(buffer);

        writeAscii(view, 0, 'RIFF');
        view.setUint32(4, 36 + samples.length * 2, true);
        writeAscii(view, 8, 'WAVE');
        writeAscii(view, 12, 'fmt ');
        view.setUint32(16, 16, true);
        view.setUint16(20, 1, true);          // PCM
        view.setUint16(22, 1, true);          // 单声道
        view.setUint32(24, sampleRate, true);
        view.setUint32(28, sampleRate * 2, true);
        view.setUint16(32, 2, true);
        view.setUint16(34, 16, true);
        writeAscii(view, 36, 'data');
        view.setUint32(40, samples.length * 2, true);

        var at = 44;
        for (var i = 0; i < samples.length; i++) {
            var value = Math.max(-1, Math.min(1, samples[i]));
            view.setInt16(at, value < 0 ? value * 0x8000 : value * 0x7fff, true);
            at += 2;
        }

        var bytes = new Uint8Array(buffer);
        var binary = '';
        var step = 0x8000;
        for (var j = 0; j < bytes.length; j += step) {
            binary += String.fromCharCode.apply(null, bytes.subarray(j, j + step));
        }

        return btoa(binary);
    }

    function writeAscii(view, offset, text) {
        for (var i = 0; i < text.length; i++) {
            view.setUint8(offset + i, text.charCodeAt(i));
        }
    }

    /// 用系统本地语音朗读：优先中文语音；浏览器没装语音时静默跳过
    function speak(text) {
        var value = (text || '').trim();
        if (!value || !window.speechSynthesis) { return false; }

        try {
            window.speechSynthesis.cancel();
            var utterance = new SpeechSynthesisUtterance(value);
            utterance.lang = 'zh-CN';
            utterance.rate = 1.05;

            var voices = window.speechSynthesis.getVoices() || [];
            for (var i = 0; i < voices.length; i++) {
                if (voices[i] && voices[i].lang && voices[i].lang.toLowerCase().indexOf('zh') === 0) {
                    utterance.voice = voices[i];
                    break;
                }
            }

            window.speechSynthesis.speak(utterance);
            return true;
        } catch (error) {
            return false;
        }
    }

    window.bcPet = {
        init: function (dotNetRef) {
            if (state.initialized) {
                state.dotNetRef = dotNetRef;
                return true;
            }

            var root = document.getElementById('bc-ai-pet');
            if (!root) { return false; }

            state.root = root;
            state.dotNetRef = dotNetRef;
            state.initialized = true;

            var anchor = root.querySelector('.bc-pet-anchor');
            if (anchor) { bindDrag(anchor); }

            bindEnterKey(root);
            bindWindow();
            bindFilePicker();
            restore();
            setHidden(false);
            return true;
        },

        destroy: function () {
            state.initialized = false;
            state.root = null;
            state.dotNetRef = null;
            unbindFilePicker();
        },

        reveal: function () {
            if (!state.root) { return; }
            setHidden(false);
            var anchor = state.root.querySelector('.bc-pet-anchor');
            if (anchor) { anchor.classList.add('is-bounce'); window.setTimeout(function () { anchor.classList.remove('is-bounce'); }, 600); }
        },

        /// 按字段标题往表单里填值；返回是否找到并写入
        fill: function (label, value) {
            var field = findField(label);
            if (!field) { return false; }
            field.focus();
            setNativeValue(field, value == null ? '' : String(value));
            field.blur();
            return true;
        },

        /// 把当前页面第一个表格读成「单元格 | 单元格」的文本，交给宠物整理
        readTable: readTable,

        /// 只读表头 + 前 limit 行（自动执行完查询后回显结果用）
        tableBrief: tableBrief,

        /// 往查询条件/表单字段里填一个值：返回一句描述（空串 = 没找到目标）
        applyFilter: applyFilter,

        /// 点页面上的按钮：返回按钮文字（空串 = 没找到；「disabled:文字」= 按钮是灰的）
        click: clickTarget,

        /// 自动挑页面上的日期条件填区间（近7天/昨天/2026-11-01）：返回描述（空串 = 这一页没有日期条件）
        autoDateFilter: autoDateFilter,

        /// 当前页有没有日期类查询条件（技能条「查询近7天数据」据此决定在当前页查还是回退去操作日志）
        hasDateFilter: function () {
            return dateFieldTitles().length > 0;
        },

        /// 页面结构摘要（列名、行数、可点按钮、已有查询条件）的 JSON
        pageContext: pageContext,

        /// 页面导览文本（只读 DOM，不依赖 AI）
        pageDigest: pageDigest,

        /// 记下页面上要填的那个上传框（按字段标题找，找不到退回第一个）；返回是否找到
        beginUpload: function (label) {
            var target = findFileInput(label);
            if (!target) { return false; }
            uploadState.target = target;
            return true;
        },

        /// 对话面板滚到最新一条
        scrollToEnd: function (element) {
            if (!element) { return; }
            var apply = function () {
                try { element.scrollTop = element.scrollHeight; } catch (e) { /* 元素可能已换掉 */ }
            };
            apply();
            // 刚渲染出来的表格/长文本、换行后的长答复都还没完成布局，只滚一次会停在倒数几条上。
            // 两帧 + 两个延时兜底（2026-11-25：用户反馈「回复完没有滚到最新」）。
            if (window.requestAnimationFrame) {
                window.requestAnimationFrame(function () {
                    apply();
                    window.requestAnimationFrame(apply);
                });
            }
            window.setTimeout(apply, 120);
            window.setTimeout(apply, 420);
        },

        /// 把输入框抹空（Blazor 的 @bind 在「新值等于上次渲染值」时不会写 DOM，
        /// 手打的内容发送后可能还留在框里，用户反馈「回车后输入没清理」）
        clearInput: function () {
            if (!state.root) { return; }
            var box = state.root.querySelector('.bc-pet-input textarea');
            if (!box) { return; }
            box.value = '';
            // Enter 的默认动作（插入换行）可能在本次调用之后才落进 DOM，下一帧再抹一次
            if (window.requestAnimationFrame) {
                window.requestAnimationFrame(function () { if (box.value) { box.value = ''; } });
            }
        },

        /// 页面跳转前的收尾（目前只做贴边，保留给以后）
        onRouteChanged: function () {
            if (!state.root) { return; }
            setHidden(true);
        },

        /// 开始录音：返回 {ok:true} 或 {ok:false,message}（JSON 字符串）
        startRecording: startRecording,

        /// 停止录音：返回 {audio:base64,ms,reason,message}（JSON 字符串）
        stopRecording: stopRecording,

        /// 取消录音：直接丢掉，不返回数据
        cancelRecording: function () {
            releaseRecorder();
        },

        /// 现在是否正在录音
        isRecording: function () {
            return !!recorder;
        },

        /// 让某个元素拿到焦点（「改一下」撤回后把光标放回输入框末尾）
        focus: function (element) {
            if (!element || typeof element.focus !== 'function') {
                return;
            }

            try {
                element.focus();
                if (typeof element.setSelectionRange === 'function' && typeof element.value === 'string') {
                    var end = element.value.length;
                    element.setSelectionRange(end, end);
                }
            } catch (error) {
                /* 元素还没上屏就算了，不影响撤回本身 */
            }
        },

        /// 用系统本地语音朗读一段文字（离线，走 speechSynthesis）
        speak: speak,

        /// 停掉正在朗读的内容
        stopSpeak: function () {
            try {
                if (window.speechSynthesis) { window.speechSynthesis.cancel(); }
            } catch (error) { /* 忽略：浏览器不支持就当没这功能 */ }
        }
    };
})();
