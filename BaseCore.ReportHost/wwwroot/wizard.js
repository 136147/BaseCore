/* 报表向导（表格报表）：数据源 → 列设置 → 预览设计 → 发布菜单。
   报表（表格/明细）用这个向导：不让人手写 JSON，列来自 SQL 试运行结果；
   看板（画布）仍然进 designer.js 拖拽。 */
(function () {
    'use strict';

    var STEP_TITLES = ['数据源', '列设置', '预览设计', '发布菜单'];
    var PARAM_TYPES = [[0, '文本'], [1, '整数'], [2, '小数'], [3, '日期'], [4, '日期时间'], [5, '单选'], [6, '多选'], [7, '布尔']];
    var RANGE_OPTIONS = [[
        '', '无'], ['today', '查询当天'], ['last7', '近 7 天'], ['halfmonth', '半个月'],
    ['lastmonth', '近一个月'], ['halfyear', '近半年'], ['year', '近一年'], ['month', '某月'],
    ['thisyear', '今年'], ['lastyear', '去年'], ['firsthalf', '上半年'], ['secondhalf', '下半年']];
    // 列查询控件类型：决定运行页表头行 / 上方快捷查询条里给什么控件（与 ReportColumnDef.QueryMode 对齐）
    var QUERY_MODES = [
        ['text', '文本'], ['number', '数字区间'], ['select', '下拉'], ['date', '日期'], ['dateRange', '日期区间']];

    /* 组件库：wizard 只画结果表，不需要设计器那套 */

    var state = null;
    var deps = null;
    var rootEl = null;

    function esc(value) { return deps.esc(value); }
    function toast(message, isError) { deps.toast(message, isError); }

    // 回列表：嵌入形态（后台点「设计」打开的新标签页）要带上 embed=1，
    // 否则跳一次页头（页签）就冒出来了；独立形态原样回根路径。
    function backToList() {
        return deps.pageUrl ? deps.pageUrl('/') : '/';
    }
    function api(path, body, method) { return deps.api(path, body, method); }

    function pad2(value) { return value < 10 ? '0' + value : String(value); }
    function today() {
        var d = new Date();
        return d.getFullYear() + '-' + pad2(d.getMonth() + 1) + '-' + pad2(d.getDate());
    }

    function parseJson(textValue, fallback) {
        if (!textValue) { return fallback; }
        try {
            var parsed = JSON.parse(textValue);
            return parsed === null || parsed === undefined ? fallback : parsed;
        } catch (error) {
            return fallback;
        }
    }

    function isDateField(field, rowsData) {
        if (/(date|time|day)/i.test(field)) { return true; }
        var sampleRows = rowsData || [];
        for (var i = 0; i < Math.min(sampleRows.length, 5); i++) {
            var index = (state.preview.columns || []).findIndex(function (c) { return c.field === field; });
            if (index < 0) { return false; }
            var cell = sampleRows[i][index];
            if (cell === null || cell === undefined || cell === '') { continue; }
            return /^\d{4}-\d{2}-\d{2}/.test(String(cell));
        }
        return false;
    }

    /* ───────── 入口 ───────── */

    async function mount(root, options) {
        rootEl = root;
        deps = options;
        state = {
            code: options.code || '',
            isNew: !options.code || options.isNew,
            step: 1,
            report: null,
            datasets: [],
            dataset: null,
            datasetDirty: false,
            columns: [],
            params: [],
            preview: null,
            menuTargets: [],
            publish: { parentMenuId: '', menuName: '', icon: 'fa-solid fa-chart-line', published: false }
        };

        root.innerHTML = '<div class="rh-empty">正在加载向导…</div>';
        try {
            state.datasets = await loadDatasets();
            if (state.code) {
                await loadReport(state.code);
            } else {
                state.report = {
                    code: '', name: '', layoutMode: 0, pageSize: 50, paperSize: 'A4', orientation: 'Portrait',
                    paramDef: '', columnDef: '', datasetId: 0, category: '默认'
                };
                // 新报表：默认选中第一个数据集，用户可以直接改 SQL 或换数据集
                state.dataset = state.datasets.length ? await loadDataset(state.datasets[0].id) : null;
            }
            await loadMenuTargets();
        } catch (error) {
            root.innerHTML = '<div class="rh-error">加载失败：' + esc(error.message) + '</div>';
            return;
        }

        render();
    }

    async function loadDatasets() {
        var data = await api('/api/SysReportDataset/List', { pageIndex: 1, pageSize: 200, all: false });
        return (data && data.datas) || [];
    }

    async function loadDataset(id) {
        if (!id) { return null; }
        var data = await api('/api/SysReportDataset/Get', { id: Number(id) });
        return data || null;
    }

    async function loadReport(code) {
        var report = await api('/api/SysReport/GetByCode', { code: code });
        if (!report) { throw new Error('没有找到编码为 ' + code + ' 的报表。'); }
        state.report = report;
        state.dataset = report.datasetId ? await loadDataset(report.datasetId) : null;
        state.columns = (parseJson(report.columnDef, []) || []).map(normalizeColumn);
        state.params = parseJson(report.paramDef, []) || [];
        state.publish.menuName = report.name || '';
        state.publish.published = Number(report.menuId || 0) > 0;
        if (state.publish.published) { state.publish.parentMenuId = report.menuId; }
    }

    async function loadMenuTargets() {
        try {
            state.menuTargets = (await api('/api/SysReport/MenuTargets', {})) || [];
        } catch (error) {
            state.menuTargets = [];
        }
    }

    /* ───────── 步骤框架 ───────── */

    function render() {
        var steps = STEP_TITLES.map(function (title, index) {            var no = index + 1;
            var cls = 'rh-step' + (state.step === no ? ' is-on' : '') + (state.step > no ? ' is-done' : '');
            return '<div class="' + cls + '" data-step="' + no + '"><span class="rh-step-no">' + (state.step > no ? '✓' : no) + '</span>'
                + '<span class="rh-step-title">' + title + '</span></div>';
        }).join('');

        var body = '';
        if (state.step === 1) { body = stepSource(); }
        else if (state.step === 2) { body = stepColumns(); }
        else if (state.step === 3) { body = stepPreview(); }
        else { body = stepPublish(); }

        rootEl.innerHTML = '<div class="rh-card rh-wizard">'
            + '<div class="rh-card-head"><div><div class="rh-card-title">' + (state.isNew ? '新建报表' : '报表设计向导')
            + ' · ' + esc(state.report.name || state.report.code || '未命名') + '</div>'
            + '<div class="rh-card-desc">表格报表四步做完：先确认 SQL 能跑 → 调列（标题/宽度/显示/时间范围）→ 预览 → 选个菜单位置发布。'
            + '看板请回列表点「设计」进画布编辑器。</div></div>'
            + '<div class="rh-toolbar"><button type="button" class="rh-btn rh-btn-ghost" id="rh-wz-back">返回列表</button></div></div>'
            + '<div class="rh-steps">' + steps + '</div>'
            + '<div class="rh-step-body">' + body + '</div>'
            + '<div class="rh-wizard-foot">' + footButtons() + '</div>'
            + '</div>';

        document.getElementById('rh-wz-back').addEventListener('click', function () { location.href = backToList(); });
        Array.prototype.forEach.call(rootEl.querySelectorAll('[data-step]'), function (el) {
            el.addEventListener('click', function () {
                var target = Number(el.getAttribute('data-step'));
                // 只允许回看已经走过的步骤，避免跳过 SQL 验证
                if (target < state.step || (target === state.step + 1 && canLeaveStep())) { state.step = target; render(); }
            });
        });
        bindFoot();
        if (state.step === 1) { bindSource(); }
        if (state.step === 2) { bindColumns(); }
        if (state.step === 3) { bindPreview(); }
        if (state.step === 4) { bindPublish(); }
        // 页头状态必须在向导里也更新：以前只有列表/设计器会写 #rh-status，
        // 进向导后它一直停在「加载中…」，看起来像接口没通。
        if (deps && deps.setStatus) {
            deps.setStatus('向导：' + (state.report && (state.report.name || state.report.code) || '未命名')
                + ' · 第 ' + state.step + '/4 步 · ' + STEP_TITLES[state.step - 1]);
        }
    }

    function footButtons() {
        var prev = state.step > 1
            ? '<button type="button" class="rh-btn rh-btn-ghost" data-nav="prev">上一步</button>'
            : '';
        var label = state.step === 4 ? '完成' : '下一步';
        return prev + '<button type="button" class="rh-btn rh-btn-primary" data-nav="next">' + label + '</button>';
    }

    function bindFoot() {
        var prev = rootEl.querySelector('[data-nav="prev"]');
        if (prev) {
            prev.addEventListener('click', function () { state.step = Math.max(1, state.step - 1); render(); });
        }
        rootEl.querySelector('[data-nav="next"]').addEventListener('click', nextStep);
    }

    function canLeaveStep() {
        if (state.step === 1) { return !!state.dataset; }
        return true;
    }

    async function nextStep() {
        try {
            if (state.step === 1) {
                if (!state.dataset) { toast('请先选择或新建一个数据集。', true); return; }
                await ensureDatasetSaved();
                state.step = 2;
                render();
                return;
            }
            if (state.step === 2) {
                await saveReport(false);
                state.step = 3;
                render();
                await runPreview();
                return;
            }
            if (state.step === 3) {
                await saveReport(false);
                state.step = 4;
                render();
                return;
            }
            await finish();
        } catch (error) {
            toast(error.message, true);
        }
    }

    /* ───────── 第一步：数据源 ───────── */

    function stepSource() {
        var datasetOptions = state.datasets.map(function (item) {
            return [item.id, item.code + ' · ' + item.name + '（' + datasetTypeName(item.datasetType) + '）'];
        });
        if (!datasetOptions.length) { datasetOptions = [['', '（还没有数据集，直接填下面信息新建）']]; }
        var currentId = state.dataset ? state.dataset.id : (datasetOptions[0][0] || '');

        var params = state.dataset ? parseJson(state.dataset.paramDef, []) || [] : [];
        state.params = params;

        return '<div class="rh-form rh-form-wide">'
            + '<div class="rh-form-row"><div class="rh-form-label">数据集</div><div class="rh-form-control">'
            + '<select class="rh-form-input" id="rh-ds-select">'
            + datasetOptions.map(function (item) {
                return '<option value="' + esc(item[0]) + '"' + (String(item[0]) === String(currentId) ? ' selected' : '') + '>' + esc(item[1]) + '</option>';
            }).join('')
            + '</select><div class="rh-form-hint">换数据集会重新加载它的 SQL 与参数；改完 SQL 点「运行验证」看能不能查出数据。</div>'
            + '</div></div>'
            + '<div class="rh-form-row"><div class="rh-form-label">数据集编码</div><div class="rh-form-control">'
            + inputHtml('rh-ds-code', 'dsCode', state.dataset ? state.dataset.code : '', '英文/数字，最长 20 位')
            + '</div></div>'
            + '<div class="rh-form-row"><div class="rh-form-label">数据集名称</div><div class="rh-form-control">'
            + inputHtml('rh-ds-name', 'dsName', state.dataset ? state.dataset.name : '', '例如：本月订单明细')
            + '</div></div>'
            + '<div class="rh-form-row"><div class="rh-form-label">SQL</div><div class="rh-form-control">'
            + '<textarea class="rh-form-input rh-form-code" id="rh-ds-sql" rows="10" spellcheck="false">'
            + esc(state.dataset ? state.dataset.sqlText : '') + '</textarea>'
            + '<div class="rh-form-hint">只允许单条 SELECT / WITH；参数写 @名称（日期用 @beginDate），系统参数 @tenantId/@userId/@now 由服务端注入。'
            + '复合数据集（外部库/HTTP）请到「数据集」页维护，这里只编辑 SQL。</div>'
            + '</div></div>'
            + '<div class="rh-form-row"><div class="rh-form-label">查询参数</div><div class="rh-form-control">'
            + '<div id="rh-params">' + paramRowsHtml(params) + '</div>'
            + '<button type="button" class="rh-btn rh-btn-sm" id="rh-param-add">添加参数</button>'
            + '<div class="rh-form-hint">「区间」勾上后，运行页会出现「时间范围预设 + 起止日期」一体的控件（默认近 7 天）。</div>'
            + '</div></div>'
            + '<div class="rh-form-row"><div class="rh-form-label">验证</div><div class="rh-form-control">'
            + '<button type="button" class="rh-btn" id="rh-ds-test">运行验证（限 50 行）</button>'
            + '<div id="rh-ds-result" class="rh-test-result"></div>'
            + '</div></div>'
            + '</div>';
    }

    function datasetTypeName(type) {
        return { 0: '本地库 SQL', 1: '外部库 SQL', 2: 'HTTP 接口' }[type] || '本地库 SQL';
    }

    function inputHtml(id, name, value, placeholder) {
        return '<input class="rh-form-input" id="' + id + '" data-field="' + name + '" value="' + esc(value || '') + '" placeholder="' + esc(placeholder || '') + '" />';
    }

    function paramRowsHtml(params) {
        if (!params.length) {
            return '<div class="rh-hint" id="rh-param-empty">还没有参数（不需要参数查询可以跳过）。</div>';
        }
        return params.map(function (param, index) {
            return '<div class="rh-param-row" data-param-row="' + index + '">'
                + '<input class="rh-form-input" data-param="name" value="' + esc(param.name || '') + '" placeholder="参数名，如 beginDate" />'
                + '<input class="rh-form-input" data-param="label" value="' + esc(param.label || '') + '" placeholder="标签，如 注册日期" />'
                + '<select class="rh-form-input" data-param="type">'
                + PARAM_TYPES.map(function (item) {
                    return '<option value="' + item[0] + '"' + (Number(param.type) === item[0] ? ' selected' : '') + '>' + item[1] + '</option>';
                }).join('')
                + '</select>'
                + '<label class="rh-check"><input type="checkbox" data-param="range"' + (param.endName ? ' checked' : '') + ' /> 区间</label>'
                + '<select class="rh-form-input" data-param="quickRange">'
                + RANGE_OPTIONS.map(function (item) {
                    return '<option value="' + item[0] + '"' + ((param.quickRange || '') === item[0] ? ' selected' : '') + '>' + item[1] + '</option>';
                }).join('')
                + '</select>'
                + '<button type="button" class="rh-btn rh-btn-sm rh-btn-danger" data-param-del="' + index + '">删</button>'
                + '</div>';
        }).join('');
    }

    function collectParams() {
        var rows = rootEl.querySelectorAll('[data-param-row]');
        var list = [];
        Array.prototype.forEach.call(rows, function (row) {
            var name = row.querySelector('[data-param="name"]').value.trim();
            if (!name) { return; }
            var label = row.querySelector('[data-param="label"]').value.trim() || name;
            var type = Number(row.querySelector('[data-param="type"]').value);
            var range = row.querySelector('[data-param="range"]').checked;
            var quickRange = row.querySelector('[data-param="quickRange"]').value;
            var item = { name: name, label: label, type: type, required: false, quickRange: quickRange || null };
            if (range) { item.endName = name === 'beginDate' ? 'endDate' : (name + 'End'); }
            list.push(item);
        });
        return list;
    }

    function bindSource() {
        var select = document.getElementById('rh-ds-select');
        select.addEventListener('change', async function () {
            try {
                state.dataset = await loadDataset(Number(select.value) || 0);
                state.params = state.dataset ? parseJson(state.dataset.paramDef, []) || [] : [];
                render();
            } catch (error) {
                toast(error.message, true);
            }
        });

        document.getElementById('rh-param-add').addEventListener('click', function () {
            var params = collectParams();
            params.push({ name: '', label: '', type: 3, required: false, quickRange: 'last7', endName: 'endDate' });
            var box = document.getElementById('rh-params');
            box.innerHTML = paramRowsHtml(params);
            bindParamRows();
        });
        bindParamRows();

        document.getElementById('rh-ds-test').addEventListener('click', testDataset);
    }

    function bindParamRows() {
        Array.prototype.forEach.call(rootEl.querySelectorAll('[data-param-del]'), function (button) {
            button.addEventListener('click', function () {
                var params = collectParams();
                params.splice(Number(button.getAttribute('data-param-del')), 1);
                document.getElementById('rh-params').innerHTML = paramRowsHtml(params);
                bindParamRows();
            });
        });
    }

    function readDatasetForm() {
        var code = document.getElementById('rh-ds-code').value.trim();
        var name = document.getElementById('rh-ds-name').value.trim();
        var sql = document.getElementById('rh-ds-sql').value.trim();
        return { code: code, name: name, sqlText: sql, params: collectParams() };
    }

    // 新数据集先落库（试运行与列信息都要求已保存的数据集），已有的直接保存改动
    async function ensureDatasetSaved() {
        var form = readDatasetForm();
        if (!form.code) { throw new Error('请填写数据集编码。'); }
        if (!form.name) { throw new Error('请填写数据集名称。'); }
        if (!form.sqlText) { throw new Error('请填写 SQL。'); }

        var payload = {
            code: form.code,
            name: form.name,
            datasetType: state.dataset ? Number(state.dataset.datasetType) : 0,
            sqlText: form.sqlText,
            paramDef: form.params.length ? JSON.stringify(form.params) : null,
            dataSourceId: state.dataset ? state.dataset.dataSourceId : null,
            rowLimit: state.dataset && state.dataset.rowLimit ? state.dataset.rowLimit : 1000,
            timeoutSeconds: state.dataset && state.dataset.timeoutSeconds ? state.dataset.timeoutSeconds : 30,
            isEnabled: true
        };

        // 编码是唯一口径：填的编码等于当前数据集 → 改它；等于库里另一条 → 切过去改那条；
        // 都不等于 → 当成「新建数据集」新增。绝不能拿别的编码去 Upd 当前行（那等于悄悄改名）。
        var sameAsCurrent = state.dataset && state.dataset.id && state.dataset.code === form.code;
        var existing = (state.datasets || []).filter(function (item) { return item.code === form.code; })[0];

        if (sameAsCurrent) {
            payload.id = state.dataset.id;
            await api('/api/SysReportDataset/Upd', payload);
            state.dataset = await loadDataset(state.dataset.id);
        } else if (existing) {
            payload.id = existing.id;
            payload.datasetType = Number(existing.datasetType) || 0;
            payload.dataSourceId = existing.dataSourceId || null;
            await api('/api/SysReportDataset/Upd', payload);
            state.dataset = await loadDataset(existing.id);
        } else {
            payload.datasetType = 0;
            payload.dataSourceId = null;
            await api('/api/SysReportDataset/Add', payload);
            state.datasets = await loadDatasets();
            var created = state.datasets.filter(function (item) { return item.code === form.code; })[0];
            if (!created) { throw new Error('数据集已提交，但没有查回记录，请刷新后重试。'); }
            state.dataset = await loadDataset(created.id);
        }
        state.params = parseJson(state.dataset.paramDef, []) || [];
    }

    async function testDataset() {
        var container = document.getElementById('rh-ds-result');
        try {
            container.innerHTML = '<div class="rh-hint">正在运行…</div>';
            await ensureDatasetSaved();
            state.datasets = await loadDatasets();
            var result = await api('/api/SysReportDataset/Test', {
                datasetId: state.dataset.id, all: false, pageIndex: 1, pageSize: 50, params: {}
            });
            if (!result || result.ok === false) {
                container.innerHTML = '<div class="rh-error">SQL 执行失败：' + esc((result && result.message) || '未知错误') + '</div>';
                return;
            }
            state.preview = result;
            container.innerHTML = '<div class="rh-hint">SQL 验证通过：' + esc(result.total) + ' 行 · 耗时 ' + esc(result.elapsedMs) + ' ms</div>'
                + previewTableHtml(result, 8);
            // 列来自 SQL 结果，直接作为列设置的初始值（保留已有列设置里的标题/宽度等）
            state.columns = mergeColumns(state.columns, result.columns || []);
        } catch (error) {
            container.innerHTML = '<div class="rh-error">' + esc(error.message) + '</div>';
        }
    }

    function mergeColumns(existing, columns) {
        return columns.map(function (column, index) {
            var old = existing.filter(function (item) { return item.field === column.field; })[0] || {};
            return normalizeColumn({
                field: column.field,
                label: old.label || column.label || column.field,
                width: old.width || null,
                align: old.align || '',
                format: old.format || '',
                visible: old.visible !== false,
                quick: old.quick !== false,
                quickQuery: !!old.quickQuery,
                queryMode: old.queryMode || (isDateField(column.field, state.preview ? state.preview.rows : []) ? 'dateRange' : 'text'),
                queryOptions: old.queryOptions || '',
                dictCode: old.dictCode || '',
                quickRange: old.quickRange || '',
                sort: index
            });
        });
    }

    // 列定义补齐「列查询」相关字段：老报表没有这些字段时按「文本 + 列查询开」处理，
    // 「dict:USER_STATUS」这种写法同时落到 dictCode 上（运行页优先按字典取候选）
    function normalizeColumn(column) {
        var text = column.queryOptions || '';
        return {
            field: column.field,
            label: column.label || column.field,
            width: column.width || null,
            align: column.align || '',
            format: column.format || '',
            visible: column.visible !== false,
            quick: column.quick !== false,
            quickQuery: !!column.quickQuery,
            queryMode: column.queryMode || 'text',
            queryOptions: text,
            dictCode: column.dictCode || (text.indexOf('dict:') === 0 ? text.slice(5).trim() : ''),
            quickRange: column.quickRange || '',
            sort: column.sort || 0
        };
    }

    /* ───────── 第二步：列设置 ───────── */

    function stepColumns() {
        if (!state.columns.length) {
            return '<div class="rh-empty">没有列信息：请先在第一步点「运行验证」，列会从 SQL 结果里读出来。</div>';
        }

        // 报表名称/编码放在这一步：第二步就要落库（否则第三步预览没有编码可用），
        // 第三步只做展示与保存，不再重复输入。新建时给个能直接用的默认值，用户不想改也能一路点下去。
        var defaultName = state.report.name || '新建报表';
        var defaultCode = state.report.code || ('rpt' + Date.now().toString(36).slice(-6));
        state.report.name = defaultName;
        state.report.code = defaultCode;

        var head = '<div class="rh-form rh-form-wide" style="margin-bottom:.8rem">'
            + '<div class="rh-row2">'
            + '<div class="rh-form-row"><div class="rh-form-label">报表名称</div><div class="rh-form-control">'
            + inputHtml('rh-rp-name', 'rpName', defaultName, '显示在列表与菜单里')
            + '</div></div>'
            + '<div class="rh-form-row"><div class="rh-form-label">报表编码</div><div class="rh-form-control">'
            + inputHtml('rh-rp-code', 'rpCode', defaultCode, '英文/数字，最长 20 位')
            + '</div></div>'
            + '</div></div>';

        var rows = state.columns.map(function (column, index) {
            var dateColumn = isDateField(column.field, state.preview ? state.preview.rows : []);
            return '<tr data-col-row="' + index + '">'
                + '<td><code>' + esc(column.field) + '</code></td>'
                + '<td><input class="rh-input" data-col="label" value="' + esc(column.label || '') + '" /></td>'
                + '<td><input class="rh-input rh-input-num" data-col="width" type="number" min="40" max="800" value="' + esc(column.width || '') + '" /></td>'
                + '<td><select class="rh-input" data-col="align">'
                + [['', '默认'], ['left', '左'], ['center', '中'], ['right', '右']].map(function (item) {
                    return '<option value="' + item[0] + '"' + ((column.align || '') === item[0] ? ' selected' : '') + '>' + item[1] + '</option>';
                }).join('')
                + '</select></td>'
                + '<td><input class="rh-input" data-col="format" value="' + esc(column.format || '') + '" placeholder="如 0.00 / yyyy-MM-dd" /></td>'
                + '<td><label class="rh-check"><input type="checkbox" data-col="visible"' + (column.visible !== false ? ' checked' : '') + ' /> 显示</label></td>'
                + '<td><label class="rh-check"><input type="checkbox" data-col="quick"' + (column.quick !== false ? ' checked' : '') + ' /> 列查询</label></td>'
                + '<td><select class="rh-input" data-col="queryMode">'
                + QUERY_MODES.map(function (item) {
                    return '<option value="' + item[0] + '"' + ((column.queryMode || 'text') === item[0] ? ' selected' : '') + '>' + item[1] + '</option>';
                }).join('')
                + '</select></td>'
                + '<td><input class="rh-input" data-col="queryOptions" value="' + esc(column.queryOptions || '') + '" placeholder="1=启用,0=停用 或 dict:USER_STATUS" /></td>'
                + '<td><label class="rh-check"><input type="checkbox" data-col="quickQuery"' + (column.quickQuery ? ' checked' : '') + ' /> 快捷</label></td>'
                + '<td>' + (dateColumn
                    ? '<select class="rh-input" data-col="quickRange">' + RANGE_OPTIONS.map(function (item) {
                        return '<option value="' + item[0] + '"' + ((column.quickRange || '') === item[0] ? ' selected' : '') + '>' + item[1] + '</option>';
                    }).join('') + '</select>'
                    : '<span class="rh-hint">—</span>') + '</td>'
                + '<td><div class="rh-actions">'
                + '<button type="button" class="rh-btn rh-btn-sm" data-col-up="' + index + '"' + (index === 0 ? ' disabled' : '') + '>↑</button>'
                + '<button type="button" class="rh-btn rh-btn-sm" data-col-down="' + index + '"' + (index === state.columns.length - 1 ? ' disabled' : '') + '>↓</button>'
                + '</div></td>'
                + '</tr>';
        }).join('');

        return head
            + '<div class="rh-hint">列来自 SQL 结果（字段名不可改）。标题是运行页表头；宽度留空按内容自适应；'
            + '「列查询」勾上后运行页表头下面会给这一列一个查询控件，「快捷」勾上后网格上方那条里也会给一个；'
            + '控件类型选「下拉」时在「候选」里填「值=显示名」（逗号分隔），或直接写 dict:字典编码 挂数据字典；'
            + '时间列可以设默认范围（运行页会把这个范围作为查询条件的默认值）。</div>'
            + '<div class="rh-table-wrap"><table class="rh-table rh-table-compact"><thead><tr>'
            + '<th>字段</th><th>标题</th><th>宽度</th><th>对齐</th><th>格式</th><th>显示</th><th>列查询</th><th>控件</th><th>候选 / 字典</th><th>快捷</th><th>时间范围</th><th>顺序</th>'
            + '</tr></thead><tbody>' + rows + '</tbody></table></div>';
    }

    function bindColumns() {
        Array.prototype.forEach.call(rootEl.querySelectorAll('[data-col-row]'), function (row) {
            Array.prototype.forEach.call(row.querySelectorAll('[data-col]'), function (control) {
                control.addEventListener('change', function () { collectColumns(); });
                control.addEventListener('input', function () { collectColumns(); });
            });
        });
        Array.prototype.forEach.call(rootEl.querySelectorAll('[data-col-up]'), function (button) {
            button.addEventListener('click', function () {
                var index = Number(button.getAttribute('data-col-up'));
                collectColumns();
                if (index > 0) {
                    var tmp = state.columns[index - 1];
                    state.columns[index - 1] = state.columns[index];
                    state.columns[index] = tmp;
                }
                state.columns.forEach(function (item, i) { item.sort = i; });
                render();
            });
        });
        Array.prototype.forEach.call(rootEl.querySelectorAll('[data-col-down]'), function (button) {
            button.addEventListener('click', function () {
                var index = Number(button.getAttribute('data-col-down'));
                collectColumns();
                if (index < state.columns.length - 1) {
                    var tmp = state.columns[index + 1];
                    state.columns[index + 1] = state.columns[index];
                    state.columns[index] = tmp;
                }
                state.columns.forEach(function (item, i) { item.sort = i; });
                render();
            });
        });
    }

    function collectColumns() {
        var rows = rootEl.querySelectorAll('[data-col-row]');
        Array.prototype.forEach.call(rows, function (row, index) {
            var column = state.columns[index];
            if (!column) { return; }
            column.label = row.querySelector('[data-col="label"]').value.trim();
            var width = Number(row.querySelector('[data-col="width"]').value);
            column.width = width > 0 ? width : null;
            column.align = row.querySelector('[data-col="align"]').value;
            column.format = row.querySelector('[data-col="format"]').value.trim();
            column.visible = row.querySelector('[data-col="visible"]').checked;
            column.quick = row.querySelector('[data-col="quick"]').checked;
            var mode = row.querySelector('[data-col="queryMode"]');
            column.queryMode = mode ? mode.value : 'text';
            var options = row.querySelector('[data-col="queryOptions"]');
            column.queryOptions = options ? options.value.trim() : '';
            column.dictCode = column.queryOptions.indexOf('dict:') === 0 ? column.queryOptions.slice(5).trim() : '';
            var quickQuery = row.querySelector('[data-col="quickQuery"]');
            column.quickQuery = quickQuery ? quickQuery.checked : false;
            var range = row.querySelector('[data-col="quickRange"]');
            column.quickRange = range ? range.value : '';
            column.sort = index;
        });
    }

    /* ───────── 第三步：预览与保存 ───────── */

    function stepPreview() {
        var preview = state.preview;
        var report = state.report;
        return '<div class="rh-form rh-form-wide">'
            + '<div class="rh-row2">'
            + '<div class="rh-form-row"><div class="rh-form-label">报表名称</div><div class="rh-form-control">'
            + inputHtml('rh-rp-name', 'rpName', report.name, '显示在列表与菜单里')
            + '</div></div>'
            + '<div class="rh-form-row"><div class="rh-form-label">报表编码</div><div class="rh-form-control">'
            + inputHtml('rh-rp-code', 'rpCode', report.code, '英文/数字，最长 20 位')
            + '</div></div>'
            + '</div>'
            + '<div class="rh-row2">'
            + '<div class="rh-form-row"><div class="rh-form-label">每页行数</div><div class="rh-form-control">'
            + '<input class="rh-form-input" id="rh-rp-pagesize" type="number" min="1" max="5000" value="' + esc(report.pageSize || 50) + '" />'
            + '</div></div>'
            + '<div class="rh-form-row"><div class="rh-form-label">纸张</div><div class="rh-form-control">'
            + '<div class="rh-row2">'
            + '<input class="rh-form-input" id="rh-rp-paper" value="' + esc(report.paperSize || 'A4') + '" />'
            + '<select class="rh-form-input" id="rh-rp-orientation">'
            + [['Portrait', '纵向'], ['Landscape', '横向']].map(function (item) {
                return '<option value="' + item[0] + '"' + ((report.orientation || 'Portrait') === item[0] ? ' selected' : '') + '>' + item[1] + '</option>';
            }).join('')
            + '</select></div>'
            + '</div></div>'
            + '</div>'
            + '<div class="rh-form-row"><div class="rh-form-label">数据预览</div><div class="rh-form-control">'
            + '<div class="rh-actions" style="margin-bottom:.4rem">'
            + '<button type="button" class="rh-btn" id="rh-rp-run">刷新预览</button>'
            + '<button type="button" class="rh-btn" id="rh-rp-runsave">保存并预览</button>'
            + '</div>'
            + '<div id="rh-rp-result">' + (preview ? previewTableHtml(preview, 10, state.columns) : '<div class="rh-hint">点「刷新预览」按列设置渲染结果（需要在运行时先保存一次）。</div>') + '</div>'
            + '</div></div>'
            + '</div>';
    }

    function bindPreview() {
        document.getElementById('rh-rp-run').addEventListener('click', async function () {
            try {
                await saveReport(false);
                await runPreview();
            } catch (error) {
                toast(error.message, true);
            }
        });
        document.getElementById('rh-rp-runsave').addEventListener('click', async function () {
            try {
                await saveReport(false);
                await runPreview();
                toast('已保存，预览已刷新。');
            } catch (error) {
                toast(error.message, true);
            }
        });
    }

    async function runPreview() {
        var box = document.getElementById('rh-rp-result');
        if (!box) { return; }
        box.innerHTML = '<div class="rh-hint">正在按列设置渲染…</div>';
        try {
            var result = await api('/api/SysReport/RunByCode', {
                code: state.report.code, all: false, pageIndex: 1, pageSize: 50, params: {}
            });
            if (!result || result.ok === false) {
                box.innerHTML = '<div class="rh-error">运行失败：' + esc((result && result.message) || '未知错误') + '</div>';
                return;
            }
            state.preview = result;
            box.innerHTML = '<div class="rh-hint">共 ' + esc(result.total) + ' 行 · 耗时 ' + esc(result.elapsedMs) + ' ms'
                + (result.truncated ? ' · 已截断' : '') + '</div>' + previewTableHtml(result, 10, state.columns);
        } catch (error) {
            box.innerHTML = '<div class="rh-error">' + esc(error.message) + '</div>';
        }
    }

    // 保存报表（表格布局 LayoutMode=0）。列/参数/名称都写进报表定义。
    async function saveReport(publish) {
        collectColumns();
        var nameEl = document.getElementById('rh-rp-name');
        var codeEl = document.getElementById('rh-rp-code');
        var pageSizeEl = document.getElementById('rh-rp-pagesize');
        var paperEl = document.getElementById('rh-rp-paper');
        var orientationEl = document.getElementById('rh-rp-orientation');

        var name = nameEl ? nameEl.value.trim() : state.report.name;
        var code = codeEl ? codeEl.value.trim() : state.report.code;
        if (!name) { throw new Error('请填写报表名称。'); }
        if (!code) { throw new Error('请填写报表编码。'); }
        if (!state.dataset || !state.dataset.id) { throw new Error('请先在第一步选定数据集。'); }

        // 第二步填的名称/编码要立刻记到 state 上：第三步的输入框不再重复出现，保存时按这里的值走。
        state.report.name = name;
        state.report.code = code;

        var payload = {
            code: code,
            name: name,
            category: state.report.category || '默认',
            datasetId: state.dataset.id,
            layoutMode: 0,
            pageSize: pageSizeEl ? Number(pageSizeEl.value) || 50 : (state.report.pageSize || 50),
            paperSize: paperEl ? paperEl.value.trim() || 'A4' : 'A4',
            orientation: orientationEl ? orientationEl.value : 'Portrait',
            columnDef: state.columns.length ? JSON.stringify(state.columns) : null,
            paramDef: state.params.length ? JSON.stringify(state.params) : null,
            isEnabled: true
        };

        if (state.report && state.report.id) {
            payload.id = state.report.id;
            await api('/api/SysReport/Upd', payload);
        } else {
            await api('/api/SysReport/Add', payload);
            var report = await api('/api/SysReport/GetByCode', { code: code });
            if (!report) { throw new Error('报表已保存，但没有查回记录，请刷新后重试。'); }
            state.report = report;
            state.isNew = false;
        }
        state.report.name = name;
        state.report.code = code;
        state.report.datasetId = state.dataset.id;
        state.report.columnDef = payload.columnDef;
        state.report.paramDef = payload.paramDef;
        state.report.pageSize = payload.pageSize;
        state.report.paperSize = payload.paperSize;
        state.report.orientation = payload.orientation;
        if (!state.publish.menuName) { state.publish.menuName = name; }
        return state.report;
    }

    /* ───────── 第四步：发布菜单 ───────── */

    function stepPublish() {
        var options = [['', '（自动：报表管理目录）']].concat((state.menuTargets || []).map(function (item) {
            var indent = Number(item.depth) > 0 ? '　└ ' : '';
            var kind = Number(item.type) === 1 ? '页签' : '目录';
            return [item.id, indent + (item.name || item.code) + '（' + kind + ' · ' + (item.code || '') + '）'];
        }));
        var published = state.publish.published;

        return (published
            ? '<div class="rh-hint" style="margin-bottom:.6rem">这条报表已经发布到菜单（menuId=' + esc(state.report.menuId) + '）：再发布会更新同一行菜单名称/位置。</div>'
            : '')
            + '<div class="rh-form rh-form-wide">'
            + '<div class="rh-form-row"><div class="rh-form-label">挂到哪个菜单</div><div class="rh-form-control">'
            + '<select class="rh-form-input" id="rh-pb-parent">'
            + options.map(function (item) {
                return '<option value="' + esc(item[0]) + '"' + (String(item[0]) === String(state.publish.parentMenuId) ? ' selected' : '') + '>' + esc(item[1]) + '</option>';
            }).join('')
            + '</select><div class="rh-form-hint">选一级目录（如「系统管理」）会作为它下面的页签；选页签则是同级页签。不选默认挂「报表管理」目录。</div>'
            + '</div></div>'
            + '<div class="rh-form-row"><div class="rh-form-label">菜单名称</div><div class="rh-form-control">'
            + inputHtml('rh-pb-name', 'pbName', state.publish.menuName || state.report.name, '左侧菜单显示的名字，最长 20 字')
            + '</div></div>'
            + '<div class="rh-form-row"><div class="rh-form-label">图标</div><div class="rh-form-control">'
            + inputHtml('rh-pb-icon', 'pbIcon', state.publish.icon, 'FontAwesome 图标类名，如 fa-solid fa-chart-line')
            + '</div></div>'
            + '<div class="rh-form-row"><div class="rh-form-label">预览地址</div><div class="rh-form-control">'
            + '<div class="rh-form-static"><code>'
            + esc((state.platform ? '/admin/plat/report/view/' : '/admin/report/view/') + state.report.code)
            + '</code></div><div class="rh-form-hint">发布后左侧菜单点进去就是运行页：可带参数查询、导出 Excel/PDF、打印。</div>'
            + '</div></div>'
            + '</div>';
    }

    function bindPublish() {
        var parent = document.getElementById('rh-pb-parent');
        if (parent) {
            parent.addEventListener('change', function () { state.publish.parentMenuId = parent.value; });
        }
    }

    async function finish() {
        var parentEl = document.getElementById('rh-pb-parent');
        var nameEl = document.getElementById('rh-pb-name');
        var iconEl = document.getElementById('rh-pb-icon');
        var parent = parentEl ? parentEl.value : '';
        var menuName = nameEl ? nameEl.value.trim() : state.report.name;
        var icon = iconEl ? iconEl.value.trim() : '';

        try {
            await saveReport(false);
            var result = await api('/api/SysReport/Publish', {
                id: Number(state.report.id),
                parentMenuId: parent ? Number(parent) : null,
                menuName: menuName || null,
                icon: icon || null
            });
            if (result && result.ok === true) {
                state.publish.published = true;
                toast((result && result.message) || '已发布到菜单。');
            } else {
                toast((result && result.message) || '发布失败：可在列表里再点「发布菜单」重试。', true);
            }
        } catch (error) {
            toast('发布失败：' + error.message, true);
        }
        if (deps.onDone) { deps.onDone(); } else { location.href = backToList(); }
    }

    /* ───────── 通用渲染 ───────── */

    // 预览表格：优先按列设置（标题/显示/宽度/格式），没有列设置就按 SQL 列
    function cellText(value) {
        if (value === null || value === undefined) { return ''; }
        var text = String(value);
        // ISO 时间在表格里只显示日期，和运行页（ReportCanvas / ReportChart）口径一致
        if (text.length > 10 && text.charAt(4) === '-' && text.indexOf('T') > 0) { return text.slice(0, 10); }
        return text;
    }

    function previewTableHtml(result, maxRows, columns) {
        var cols = (columns && columns.length ? columns.filter(function (c) { return c.visible !== false; }) : (result.columns || [])).map(function (c) {
            return { field: c.field, label: c.label || c.field, width: c.width || null, align: c.align || '' };
        });
        if (!cols.length) { return '<div class="rh-empty">没有列信息</div>'; }
        var indexOfField = {};
        (result.columns || []).forEach(function (c, i) { indexOfField[c.field] = i; });
        var rows = (result.rows || []).slice(0, maxRows);
        var head = '<tr>' + cols.map(function (c) { return '<th>' + esc(c.label) + '</th>'; }).join('') + '</tr>';
        var body = rows.map(function (row) {
            return '<tr>' + cols.map(function (c) {
                var index = indexOfField[c.field];
                var value = index === undefined ? '' : row[index];
                return '<td' + (c.align ? ' style="text-align:' + c.align + '"' : '') + '>' + esc(cellText(value)) + '</td>';
            }).join('') + '</tr>';
        }).join('');
        return '<div class="rh-table-wrap rh-table-compact"><table class="rh-table"><thead>' + head + '</thead><tbody>'
            + (body || '<tr><td colspan="' + cols.length + '" class="rh-empty">查询没有返回数据</td></tr>') + '</tbody></table></div>';
    }

    window.ReportWizard = { mount: mount };
})();
