/*!
 * rtpf-render.js — BaseCore 打印服务模板渲染内核
 * ---------------------------------------------------------------------------
 * .rtpf 是「JSON 描述的页面模板」文件（后缀 .rtpf，MIME application/vnd.basecore.rtpf+json），
 * 结构与 BaseCore 侧 SysPrintTemplate.Content 一一对应：
 *
 *   {
 *     "version": 1,
 *     "name": "销售单",
 *     "page": { "width": 210, "height": 297, "orientation": "portrait",
 *               "margin": { "top": 12, "right": 10, "bottom": 12, "left": 10 } },
 *     "params": [ { "name": "customer", "label": "客户名称", "type": "text",
 *                   "default": "", "required": true } ],
 *     "elements": [
 *       { "id": "e1", "type": "text",  "x": 10, "y": 10, "w": 80, "h": 8,
 *         "text": "销售单", "fontSize": 16, "bold": true, "align": "center" },
 *       { "id": "e2", "type": "field", "x": 10, "y": 20, "w": 60, "h": 8,
 *         "binding": "customer", "fontSize": 10 },
 *       { "id": "e3", "type": "table", "x": 10, "y": 30, "w": 190, "h": 100,
 *         "source": "items", "rowHeight": 7, "headerHeight": 8, "fontSize": 9,
 *         "columns": [ { "title": "商品", "field": "name", "width": 80 },
 *                      { "title": "数量", "field": "qty", "width": 30, "align": "right" } ] }
 *     ]
 *   }
 *
 * 单位一律毫米（mm），元素用绝对定位；表格按页面可用高度自动分页，其余元素在每页重复绘制。
 * 渲染结果是「浏览器可直接显示、也可直接 window.print()」的 DOM 片段。
 */
(function (global) {
    'use strict';

    var MM = 'mm';

    // 纸张预设：设计器「页面设置」按尺寸反查预设名（openPageSetup），所以这里与 Design.razor
    // 的下拉选项必须一一对应。b5 = B5 纵向（176×250）、b5l = B5 横向（250×176，默认纸张）；
    // label* 是条码/标签纸常用规格（宽×高 mm，卷筒热敏标签与快递面单）。
    var PAGE_PRESETS = {
        b5: { width: 176, height: 250 },
        b5l: { width: 250, height: 176 },
        a4: { width: 210, height: 297 },
        a4l: { width: 297, height: 210 },
        a5: { width: 148, height: 210 },
        a6: { width: 105, height: 148 },
        ticket: { width: 241, height: 140 },
        label100x150: { width: 100, height: 150 },
        label100x180: { width: 100, height: 180 },
        label100x100: { width: 100, height: 100 },
        label100x80: { width: 100, height: 80 },
        label80x60: { width: 80, height: 60 },
        label70x50: { width: 70, height: 50 },
        label60x40: { width: 60, height: 40 },
        label50x30: { width: 50, height: 30 },
        label50x20: { width: 50, height: 20 },
        label40x30: { width: 40, height: 30 },
        label40x20: { width: 40, height: 20 },
        label30x20: { width: 30, height: 20 },
        label30x15: { width: 30, height: 15 }
    };

    function num(v, fallback) {
        var n = typeof v === 'number' ? v : parseFloat(v);
        return isFinite(n) ? n : fallback;
    }

    function str(v) {
        return v === null || v === undefined ? '' : String(v);
    }

    /** 取整并夹到 [min, max]：手改 .rtpf 时 scale/height 可能写成 0 或 999，直接用会让出图失败 */
    function clampInt(v, min, max, fallback) {
        var n = Math.round(num(v, fallback));
        return isFinite(n) ? Math.min(max, Math.max(min, n)) : fallback;
    }

    /** 新建一份空白模板：默认 B5 横向（250×176 mm）—— 单据/报表最常见的规格 */
    function create(name) {
        return {
            version: 1,
            name: name || '未命名模板',
            page: {
                width: 250,
                height: 176,
                orientation: 'landscape',
                margin: { top: 12, right: 10, bottom: 12, left: 10 }
            },
            params: [],
            elements: []
        };
    }

    /** 把任意来源（后端 / 本地）的 JSON 归一成可用结构，缺字段补默认值 */
    function normalize(input) {
        var doc = input && typeof input === 'object' ? JSON.parse(JSON.stringify(input)) : create();
        doc.version = num(doc.version, 1);
        doc.name = str(doc.name) || '未命名模板';

        var page = doc.page && typeof doc.page === 'object' ? doc.page : {};
        var margin = page.margin && typeof page.margin === 'object' ? page.margin : {};
        var pageWidth = num(page.width, 250);
        var pageHeight = num(page.height, 176);
        var orientation = str(page.orientation);
        if (orientation !== 'landscape' && orientation !== 'portrait') {
            // 缺 orientation 时按宽高推断：横版文档不该被硬写成纵向，否则打印方向会翻
            orientation = pageWidth > pageHeight ? 'landscape' : 'portrait';
        }
        doc.page = {
            width: pageWidth,
            height: pageHeight,
            orientation: orientation,
            margin: {
                top: num(margin.top, 12),
                right: num(margin.right, 10),
                bottom: num(margin.bottom, 12),
                left: num(margin.left, 10)
            }
        };

        doc.params = Array.isArray(doc.params) ? doc.params.map(function (p, i) {
            return {
                name: str(p && p.name) || ('p' + (i + 1)),
                label: str(p && p.label) || str(p && p.name) || ('参数' + (i + 1)),
                type: str(p && p.type) || 'text',
                defaultValue: p && p.defaultValue !== undefined ? p.defaultValue : (p && p.default !== undefined ? p.default : ''),
                required: !!(p && p.required)
            };
        }) : [];

        doc.elements = Array.isArray(doc.elements) ? doc.elements.map(function (el, i) {
            return normalizeElement(el, i);
        }) : [];

        return doc;
    }

    /** 元素边框：rect/line 是「用边框画出来的图形」，默认有粗细；其余控件默认无边框，勾选/填粗细后才画 */
    function defaultBorderWidth(type) {
        return (type === 'rect' || type === 'line' || type === 'table') ? 0.2 : 0;
    }

    /** 边框线型只认三种；旧模板没有 borderStyle 时按实线渲染 */
    function borderStyle(value) {
        var style = str(value);
        return style === 'dashed' || style === 'dotted' ? style : 'solid';
    }

    /** 边框 CSS（粗细为 0 时返回空串 = 不画边框） */
    function borderCss(el) {
        var width = num(el && el.borderWidth, 0);
        return width > 0
            ? 'border:' + width + MM + ' ' + borderStyle(el && el.borderStyle) + ' ' + (str(el && el.borderColor) || '#9aa3af') + ';box-sizing:border-box;'
            : '';
    }

    /** 一列能取到的对齐方式；其余值（含老模板的空串）一律按左对齐 */
    function columnAlign(value) {
        var align = str(value).trim();
        return align === 'center' || align === 'right' ? align : 'left';
    }

    /** 早期写法：「标题|字段|宽度|对齐」一行一列的竖线文本 */
    function parseColumnText(text) {
        var parts = str(text).split('|');
        return {
            title: (parts[0] || '').trim(),
            field: (parts[1] || '').trim(),
            width: parts[2],
            align: (parts[3] || '').trim()
        };
    }

    /**
     * 表格列关系的归一化（全仓唯一口径）。
     * 为什么单独成函数：列是「一个表格 → 多列 → 每列四个属性」的嵌套结构，
     * 设计器弹窗、画布预览、打印/预览出表、老模板载入四处都要同一份规则，
     * 各写一份的结果就是「设计器里能存，打印时认不出来」。
     *
     * 能读三种历史写法（读进来后统一成对象数组）：
     *   1. 对象数组：  [{ "title": "商品", "field": "name", "width": 60, "align": "left" }]
     *   2. 整串文本：  "商品|name|60\n数量|qty|30"      （老版本把整个文本域原样存进模板）
     *   3. 行数组：    ["商品|name|60", "数量|qty|30"]
     * 写出去只认第 1 种：设计器保存时一律序列化成对象数组，不再生成竖线文本。
     */
    function normalizeColumns(value) {
        var raw = [];
        if (Array.isArray(value)) {
            raw = value;
        } else if (typeof value === 'string') {
            raw = value.split('\n');
        }

        return raw.map(function (column) {
            var source = column && typeof column === 'object' && !Array.isArray(column)
                ? column
                : parseColumnText(column);
            var title = str(source && source.title).trim();
            var field = str(source && source.field).trim();
            var width = num(source && source.width, 0);
            return {
                // 只填了字段没填列名时用字段当表头：比空表头好认，也不会在界面上留一个空格子
                title: title || field,
                field: field,
                // 宽度单位是毫米；0/负数/NaN 说明这一列没填，给默认 30mm，再夹到能打印的范围
                width: Math.min(600, Math.max(5, width > 0 ? width : 30)),
                align: columnAlign(source && source.align)
            };
        }).filter(function (column) {
            // 列名和字段都空的行是「加了一行还没填」，不写进模板
            return !!(column.field || column.title);
        });
    }

    function normalizeElement(el, index) {
        var type = str(el && el.type) || 'text';
        var out = {
            id: str(el && el.id) || ('e' + (index + 1)),
            type: type,
            x: num(el && el.x, 10),
            y: num(el && el.y, 10),
            w: num(el && el.w, 60),
            h: num(el && el.h, 8),
            fontSize: num(el && el.fontSize, 10),
            bold: !!(el && el.bold),
            italic: !!(el && el.italic),
            align: str(el && el.align) || 'left',
            color: str(el && el.color) || '#111827',
            borderColor: str(el && el.borderColor) || '#9aa3af',
            borderWidth: num(el && el.borderWidth, defaultBorderWidth(type)),
            borderStyle: str(el && el.borderStyle) || 'solid',
            text: str(el && el.text),
            binding: str(el && el.binding),
            src: str(el && el.src),
            // 条码 / 二维码（type = qrcode / barcode）：
            //   kind   码制键名，与后端 /api/print/barcode 的 kind 一一对应
            //   content 码内容，允许写 {{参数名}}，渲染时用当前参数值替换后再请求图片
            //   scale  每个码元像素数（1-32），height 一维码高度像素（1-600）
            //   foreground / background 只随模板保存：同源代理目前只转发 kind/content/scale/height，
            //   颜色留给后端出图时用，前端不自己上色（自己上色会让打印结果与预览不一致）
            kind: str(el && el.kind) || 'qr',
            content: str(el && el.content),
            scale: clampInt(el && el.scale, 1, 32, 4),
            height: clampInt(el && el.height, 1, 600, 80),
            foreground: str(el && el.foreground) || '#000000',
            background: el && el.background !== undefined ? str(el.background) : '#ffffff',
            source: str(el && el.source),
            rowHeight: num(el && el.rowHeight, 7),
            headerHeight: num(el && el.headerHeight, 8),
            showHeader: el && el.showHeader !== undefined ? !!el.showHeader : true,
            columns: normalizeColumns(el && el.columns)
        };
        return out;
    }

    /** 取样式：文本类元素共用的字体设置 */
    function fontStyle(el) {
        return 'font-size:' + el.fontSize + 'pt;color:' + el.color +
            ';font-weight:' + (el.bold ? 700 : 400) +
            ';font-style:' + (el.italic ? 'italic' : 'normal') +
            ';text-align:' + el.align + ';line-height:1.25;';
    }

    function css(el) {
        return 'position:absolute;left:' + el.x + MM + ';top:' + el.y + MM +
            ';width:' + el.w + MM + ';height:' + el.h + MM + ';box-sizing:border-box;';
    }

    function escapeHtml(value) {
        return str(value)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    /**
     * {{key}} 占位符替换（嵌套 key 用点号，如 {{order.no}}）
     * 参数名不能限定成 \w：中文参数名（{{标题}}、{{客户名称}}）是主要用法，
     * \w 只认 [A-Za-z0-9_]，写成 [\w.$-]+ 会让中文占位符原样留在纸面上（预览/打印都不替换）。
     * 现在按「花括号里除了花括号都能当 key」匹配，与 cpcl.js 的口径一致。
     */
    function format(text, data) {
        return str(text).replace(/\{\{\s*([^{}]+?)\s*\}\}/g, function (_, key) {
            var value = readPath(data, key);
            return value === null || value === undefined ? '' : str(value);
        });
    }

    /**
     * 条码内容的占位符替换。
     * 为什么先补一层花括号：内核既有约定是 {{参数名}}，而条码控件的说明里写的是
     * {参数名}；两种写法都要认，但真正做替换的仍然只有上面的 format()——
     * 另写一套替换逻辑，两处规则（嵌套 key、空值处理）迟早会走偏。
     */
    function contentText(text, data) {
        var lifted = str(text).replace(/(^|[^{])\{([^{}]+)\}(?!\})/g, '$1{{$2}}');
        return format(lifted, data);
    }

    /** 二维码制：其余（code128/code39/ean13/ean8/itf）都按一维码处理 */
    var KIND_2D = { qr: true, microqr: true, datamatrix: true, aztec: true, pdf417: true };

    function oneDimension(kind) {
        return !KIND_2D[str(kind)];
    }

    /**
     * 二维码 / 条形码最终编码的文本。
     * 取值顺序：绑定的「数据来源」→「内容」里的 {{占位符}} → 空串。
     * 为什么这里数据源优先（和文本控件相反）：条码/二维码控件的「内容」天生带一个 123456 的占位值，
     * 正文优先的话，用户绑了「数据来源 = 标题」之后编码的仍然是 123456（扫出来永远是 123456），
     * 绑定等于按了没反应。绑了参数就以参数为准，不会再被占位值挡住。
     */
    function barcodeContent(el, data) {
        if (el && el.source) {
            var bound = readPath(data, el.source);
            return bound === null || bound === undefined ? '' : str(bound);
        }
        return contentText(el && el.content, data);
    }

    /**
     * 条码 / 二维码的图片地址（同源代理）。
     * 为什么走 /api/print/barcode 而不是直接引 BaseCore：
     * <img> 发不出 Authorization 头，跨站还会被 CORS 挡；宿主用自己的会话令牌代转一次。
     * 为什么必须 encodeURIComponent：条码内容常含 & # % 之类字符，不转义会把查询串截断，
     * 后端拿到的 content 只剩半截，生成出来的码扫不出来。
     */
    function barcodeUrl(el, data) {
        var content = barcodeContent(el, data);
        var url = '/api/print/barcode?kind=' + encodeURIComponent(str(el && el.kind) || 'qr') +
            '&content=' + encodeURIComponent(content) +
            '&scale=' + encodeURIComponent(String((el && el.scale) || 4)) +
            '&height=' + encodeURIComponent(String((el && el.height) || 80));

        // 颜色是可选项：不传就用后端默认的黑白，避免把 #ffffff 之类的长串塞进查询串
        var dark = str(el && el.foreground);
        var light = str(el && el.background);
        if (dark) {
            url += '&foreground=' + encodeURIComponent(dark);
        }
        if (light) {
            url += '&background=' + encodeURIComponent(light);
        }
        return url;
    }

    function readPath(source, path) {
        if (!source || !path) {
            return undefined;
        }
        var parts = path.split('.');
        var cur = source;
        for (var i = 0; i < parts.length; i++) {
            if (cur === null || cur === undefined) {
                return undefined;
            }
            cur = cur[parts[i]];
        }
        return cur;
    }

    /** 展示用的默认值：参数默认值优先，其次空串 */
    function defaultValueOf(param) {
        return param && param.defaultValue !== undefined && param.defaultValue !== null ? param.defaultValue : '';
    }

    /** 由参数定义构造一份「空数据」（预览、设计器用） */
    function sampleData(doc) {
        var data = {};
        (doc.params || []).forEach(function (p) {
            if (p.type === 'number') {
                data[p.name] = defaultValueOf(p) === '' ? 0 : num(defaultValueOf(p), 0);
            } else if (p.type === 'boolean') {
                data[p.name] = !!defaultValueOf(p);
            } else if (p.type === 'array') {
                // 参数默认值可能已经是数组，也可能是 JSON 字符串（设计器里手写）。
                // 预览与设计器都靠这份「示例数据」，所以默认行必须带出来，否则明细表永远是空表。
                var dv = defaultValueOf(p);
                if (Array.isArray(dv)) {
                    data[p.name] = dv;
                } else if (typeof dv === 'string' && dv.trim().charAt(0) === '[') {
                    try {
                        var parsed = JSON.parse(dv);
                        data[p.name] = Array.isArray(parsed) ? parsed : [];
                    } catch (e) {
                        data[p.name] = [];
                    }
                } else {
                    data[p.name] = [];
                }
            } else {
                data[p.name] = defaultValueOf(p);
            }
        });
        return data;
    }

    /**
     * 计算分页：静态元素每页重复；表格按可用高度切行。
     * @returns {Array<{rows: Array}>} 每个页面对应表格行（无表格时只有一个空页）
     */
    function paginate(doc, data) {
        var table = (doc.elements || []).filter(function (el) { return el.type === 'table'; })[0];
        if (!table) {
            return [{ rows: [] }];
        }

        var rows = readRows(data, table.source);
        var contentBottom = doc.page.height - doc.page.margin.bottom;
        var firstPageRowTop = table.y + (table.showHeader ? table.headerHeight : 0);
        var perFirst = Math.max(1, Math.floor((contentBottom - firstPageRowTop) / table.rowHeight));
        var perNext = Math.max(1, Math.floor((contentBottom - firstPageRowTop) / table.rowHeight));

        if (rows.length === 0) {
            return [{ rows: [] }];
        }

        var pages = [];
        var cursor = 0;
        while (cursor < rows.length) {
            var size = pages.length === 0 ? perFirst : perNext;
            pages.push({ rows: rows.slice(cursor, cursor + size) });
            cursor += size;
        }
        return pages;
    }

    function readRows(data, source) {
        if (!source) {
            return [];
        }
        var value = readPath(data, source);
        if (Array.isArray(value)) {
            return value;
        }
        if (typeof value === 'string') {
            try {
                var parsed = JSON.parse(value);
                return Array.isArray(parsed) ? parsed : [];
            } catch (e) {
                return [];
            }
        }
        return [];
    }

    /** 渲染一个静态元素 */
    function renderElement(el, doc, data, pageNo, pageTotal, rows) {
        var node = document.createElement('div');
        node.setAttribute('data-el', el.id);
        node.style.cssText = css(el) + 'overflow:hidden;';

        if (el.type === 'line') {
            node.style.height = '0';
            node.style.top = (el.y + el.h / 2) + MM;
            node.style.borderTop = el.borderWidth + MM + ' ' + borderStyle(el.borderStyle) + ' ' + el.borderColor;
            return node;
        }

        if (el.type === 'rect') {
            node.style.border = el.borderWidth + MM + ' ' + borderStyle(el.borderStyle) + ' ' + el.borderColor;
            node.style.borderRadius = '1mm';
            return node;
        }

        if (el.type === 'image') {
            node.style.cssText += borderCss(el);
            var imageSrc = el.src || readPath(data, el.binding) || (el.source ? readPath(data, el.source) : '');
            if (imageSrc) {
                var img = document.createElement('img');
                img.src = imageSrc;
                img.style.cssText = 'width:100%;height:100%;object-fit:contain;display:block;';
                node.appendChild(img);
            }
            return node;
        }

        // 条码 / 二维码：只出一张 <img>，编码算法在后端（见 barcodeUrl 的注释里为什么走同源代理）。
        // 一维码用 object-fit:fill：后端 SVG 带 preserveAspectRatio="none"，横向拉伸由它负责，
        // 用 contain 会按 SVG 原生像素比留白，条码缩成中间一小段；二维码用 contain 保持方正，两者都不裁切。
        if (el.type === 'qrcode' || el.type === 'barcode') {
            node.style.cssText += borderCss(el);
            if (!contentText(el.content, data) && !el.source) {
                // 参数没填时不发请求：后端会回 400，页面上只剩一个破图标，打印时更难看
                return node;
            }
            var barcode = document.createElement('img');
            barcode.className = 'rtpf-barcode';
            barcode.src = barcodeUrl(el, data);
            barcode.alt = '';
            barcode.style.cssText = 'display:block;width:100%;height:100%;object-fit:' +
                (oneDimension(el.kind) ? 'fill' : 'contain') + ';';
            node.appendChild(barcode);
            return node;
        }

        if (el.type === 'table') {
            // 外框画在包裹节点上：宽度固定为设计宽度，高度取「设计高度」为下限（min-height）。
            // 为什么不能只让高度跟着行数走：设计器画布上表格框是按 el.h 画的一整块矩形，
            // 预览/打印若只包住数据行，用户给表格加的边框就只剩行线、看不到整块的四周。
            // 用 min-height 而不是 height：数据行多到超过设计高度时，表格要继续往下长，不能被裁掉。
            node.style.cssText = 'position:absolute;left:' + el.x + MM + ';top:' + el.y + MM +
                ';width:' + el.w + MM + ';min-height:' + el.h + MM + ';box-sizing:border-box;overflow:hidden;' + borderCss(el);
            var rowsHtml = '<table style="width:100%;border-collapse:collapse;table-layout:fixed;' +
                'font-size:' + el.fontSize + 'pt;color:' + el.color + ';">';
            if (el.showHeader) {
                rowsHtml += '<thead><tr>';
                el.columns.forEach(function (c) {
                    rowsHtml += '<th style="height:' + el.headerHeight + MM + ';width:' + c.width + MM +
                        ';border:' + el.borderWidth + MM + ' solid ' + el.borderColor +
                        ';text-align:' + c.align + ';font-weight:600;padding:0 1mm;">' + escapeHtml(c.title) + '</th>';
                });
                rowsHtml += '</tr></thead>';
            }
            rowsHtml += '<tbody>';
            (rows || []).forEach(function (row) {
                rowsHtml += '<tr>';
                el.columns.forEach(function (c) {
                    var cell = typeof row === 'object' && row ? readPath(row, c.field) : row;
                    rowsHtml += '<td style="height:' + el.rowHeight + MM + ';border:' + el.borderWidth + MM +
                        ' solid ' + el.borderColor + ';text-align:' + c.align +
                        ';padding:0 1mm;overflow:hidden;">' + escapeHtml(cell) + '</td>';
                });
                rowsHtml += '</tr>';
            });
            rowsHtml += '</tbody></table>';
            node.innerHTML = rowsHtml;
            return node;
        }

        // text / field / pageinfo
        var content = '';
        if (el.type === 'field') {
            var raw = readPath(data, el.binding);
            content = raw === null || raw === undefined ? '' : str(raw);
        } else if (el.type === 'pageinfo') {
            content = (el.text === 'total' ? pageTotal : pageNo) + '';
        } else {
            content = format(el.text, data);
            // 文本控件没写正文时可以直接绑数据源：只写 {{参数}} 与「选数据源」两种用法都保留
            if (!content && el.source) {
                var boundValue = readPath(data, el.source);
                content = boundValue === null || boundValue === undefined ? '' : str(boundValue);
            }
        }

        node.style.cssText = css(el) + fontStyle(el) + borderCss(el) + 'overflow:hidden;white-space:pre-wrap;word-break:break-all;';
        node.textContent = content;
        return node;
    }

    /**
     * 渲染整份模板
     * @param {object} doc 已 normalize 的模板
     * @param {object} data 参数数据
     * @returns {{pages: HTMLElement[], width: number, height: number}}
     */
    function render(doc, data) {
        var model = normalize(doc);
        var payload = data && typeof data === 'object' ? data : sampleData(model);
        var pages = paginate(model, payload);

        var nodes = pages.map(function (pageModel, index) {
            var page = document.createElement('div');
            page.className = 'rtpf-page';
            page.style.cssText = 'position:relative;width:' + model.page.width + MM +
                ';height:' + model.page.height + MM + ';background:#fff;overflow:hidden;';

            model.elements.forEach(function (el) {
                page.appendChild(renderElement(el, model, payload, index + 1, pages.length, pageModel.rows));
            });

            return page;
        });

        return { pages: nodes, width: model.page.width, height: model.page.height, model: model, data: payload };
    }

    /** 把渲染结果挂到容器里（容器会被清空） */
    function renderInto(container, doc, data) {
        if (!container) {
            return null;
        }
        var result = render(doc, data);
        container.innerHTML = '';
        result.pages.forEach(function (page) { container.appendChild(page); });
        return result;
    }

    /** 取模板里的参数定义（缺失时给空数组） */
    function paramsOf(doc) {
        var model = normalize(doc);
        return model.params;
    }

    global.RtpfEngine = {
        presets: PAGE_PRESETS,
        create: create,
        normalize: normalize,
        // 设计器新增元素时复用内核的元素归一逻辑（补默认值 + 夹范围），
        // 否则设计器和打印预览对同一元素的默认字段会各写一套、逐渐漂移
        normalizeElement: normalizeElement,
        // 表格列关系的唯一口径：设计器弹窗与打印/预览都走它（见函数注释里的三种历史写法）
        normalizeColumns: normalizeColumns,
        paramsOf: paramsOf,
        sampleData: sampleData,
        paginate: paginate,
        render: render,
        renderInto: renderInto,
        escapeHtml: escapeHtml,
        format: format,
        // 设计器要复用同一套条码地址/占位规则，避免画布和打印预览拼出两种 URL
        contentText: contentText,
        barcodeContent: barcodeContent,
        barcodeUrl: barcodeUrl,
        oneDimension: oneDimension
    };
})(window);
