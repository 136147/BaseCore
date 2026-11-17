/*!
 * cpcl.js — .rtpf 模板 → CPCL 指令（蓝牙标签机）
 * ---------------------------------------------------------------------------
 * 设计器里同一份 .rtpf 有两个出口：
 *   · 网页打印（TemplateType=0）：rtpf-render.js 渲成 HTML → window.print()；
 *   · 蓝牙打印（TemplateType=1）：本文件转成 CPCL 文本 → bluetooth-printer.js 经 BLE 发给标签机。
 *
 * 编码策略（重要）：CPCL 的 TEXT 指令要按打印机代码页（GBK 等）发字节，浏览器侧没有可靠的 GBK 编码器；
 * 而 EG（EXPANDED-GRAPHICS，ASCII 十六进制点阵）与 BARCODE/QRCODE 的入参都是纯 ASCII，任何代码页都不会乱码。
 * 所以除条码/二维码用原生指令外，文字、表格、图片一律栅格化成 EG 点阵图发送。
 *
 * CPCL 语法依据 docs/cpcl/ 下的两份手册（Zebra CPCL Link-OS Programming Guide、精臣 CPCL 指令集编程手册）：
 *   ! <offset> <hres> <vres> <heightDots> <copies>  作业头
 *   PAGE-WIDTH <dots>                              页宽
 *   TEXT <font> <rotation> <x> <y> <data>          文本（本文件仅在 nativeText 打开且纯 ASCII 时使用）
 *   BARCODE <type> <narrow> <ratio> <height> <x> <y> <data>
 *   BARCODE QR <x> <y> M <mag> U <unit> + MA,<data> + ENDQR
 *   LINE <x0> <y0> <x1> <y1> <thickness>
 *   BOX <x0> <y0> <x1> <y1> <thickness>
 *   EG <widthBytes> <heightDots> <x> <y> <hexData>
 *   FORM / PRINT
 */
(function (global) {
    'use strict';

    var MM_PER_INCH = 25.4;
    var DEFAULT_DPI = 203;

    // CPCL 条码类型码（BARCODE 指令第二段）
    var BARCODE_TYPES = {
        code128: '128',
        code128a: '128A',
        code128b: '128B',
        code128c: '128C',
        code39: '39',
        code93: '93',
        ean13: 'EAN13',
        ean8: 'EAN8',
        upca: 'UPCA',
        upce: 'UPCE',
        itf: 'I2OF5',
        itf14: 'I2OF5',
        i2of5: 'I2OF5',
        codabar: 'CODABAR',
        msi: 'MSI',
        plessey: 'PLESSEY'
    };

    var DEFAULT_PAGE = {
        width: 100,
        height: 150,
        margin: { top: 4, right: 4, bottom: 4, left: 4 }
    };

    function engine() {
        return global.RtpfEngine || null;
    }

    function clampNumber(value, fallback, min, max) {
        var number = Number(value);
        if (isNaN(number) || !isFinite(number)) {
            number = fallback;
        }
        if (typeof min === 'number' && number < min) {
            number = min;
        }
        if (typeof max === 'number' && number > max) {
            number = max;
        }
        return number;
    }

    function dotsOf(mm, dpi) {
        return Math.max(0, Math.round((Number(mm) || 0) * dpi / MM_PER_INCH));
    }

    /** CPCL 的换行一律 CRLF；参数之间单空格。 */
    function joinCommand(parts) {
        return parts.filter(function (part) {
            return part !== null && part !== undefined && part !== '';
        }).join(' ');
    }

    function readPath(source, path) {
        if (!source || !path) {
            return undefined;
        }
        var segments = String(path).split('.');
        var current = source;
        for (var i = 0; i < segments.length; i++) {
            if (current === null || current === undefined) {
                return undefined;
            }
            current = current[segments[i]];
        }
        return current;
    }

    /** 与 rtpf-render.js 的默认值保持一致（元素属性缺省时的行为要一样）。 */
    function normalizeElement(item, index) {
        var source = item || {};
        var normalized = {
            id: source.id || ('el-' + index),
            type: source.type || 'text',
            x: clampNumber(source.x, 0, 0, 10000),
            y: clampNumber(source.y, 0, 0, 10000),
            w: clampNumber(source.w, 40, 1, 10000),
            h: clampNumber(source.h, 8, 1, 10000),
            fontSize: clampNumber(source.fontSize, 10.5, 4, 200),
            bold: !!source.bold,
            italic: !!source.italic,
            align: source.align || 'left',
            color: source.color || '#111827',
            borderColor: source.borderColor || '#111827',
            borderWidth: clampNumber(source.borderWidth, 0.2, 0, 5),
            text: source.text || '',
            binding: source.binding || '',
            src: source.src || '',
            kind: source.kind || 'qr',
            content: source.content || '',
            scale: clampNumber(source.scale, 4, 1, 32),
            height: clampNumber(source.height, 80, 1, 600),
            source: source.source || '',
            rowHeight: clampNumber(source.rowHeight, 7, 1, 100),
            headerHeight: clampNumber(source.headerHeight, 8, 0, 100),
            showHeader: source.showHeader !== false,
            // 列关系统一走内核的 normalizeColumns：蓝牙打印也要认老模板里「标题|字段|宽度」的竖线文本，
            // 自己写一份 Array.isArray 判断会把这些老模板打成「0 列」（表头和数据全空白）
            columns: engine() && typeof engine().normalizeColumns === 'function'
                ? engine().normalizeColumns(source.columns)
                : []
        };
        return normalized;
    }

    function normalizeDoc(input) {
        var doc = input || {};
        if (engine() && typeof engine().normalize === 'function') {
            try {
                return engine().normalize(doc);
            } catch (e) {
                // 引擎不可用时退回本文件的最小实现，预览仍然能出（只是默认值可能不同）
            }
        }

        var page = doc.page || {};
        var margin = page.margin || {};
        return {
            version: 1,
            name: doc.name || '未命名模板',
            params: Array.isArray(doc.params) ? doc.params : [],
            page: {
                width: clampNumber(page.width, DEFAULT_PAGE.width, 10, 2000),
                height: clampNumber(page.height, DEFAULT_PAGE.height, 10, 2000),
                orientation: page.orientation || (page.width > page.height ? 'landscape' : 'portrait'),
                margin: {
                    top: clampNumber(margin.top, DEFAULT_PAGE.margin.top, 0, 200),
                    right: clampNumber(margin.right, DEFAULT_PAGE.margin.right, 0, 200),
                    bottom: clampNumber(margin.bottom, DEFAULT_PAGE.margin.bottom, 0, 200),
                    left: clampNumber(margin.left, DEFAULT_PAGE.margin.left, 0, 200)
                }
            },
            elements: (doc.elements || []).map(normalizeElement)
        };
    }

    /* ------------------------------------------------------------------ 栅格化 */

    function createCanvas(width, height) {
        var canvas = global.document.createElement('canvas');
        canvas.width = Math.max(1, Math.round(width));
        canvas.height = Math.max(1, Math.round(height));
        return canvas;
    }

    function isLight(color) {
        var value = String(color || '').trim();
        if (!value) {
            return true;
        }
        // 只处理 #rgb / #rrggbb / rgb() 三种常见写法，其余按浅色处理（白底黑字是标签机的常态）
        var hex = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(value);
        if (hex) {
            var raw = hex[1];
            if (raw.length === 3) {
                raw = raw[0] + raw[0] + raw[1] + raw[1] + raw[2] + raw[2];
            }
            var r = parseInt(raw.slice(0, 2), 16);
            var g = parseInt(raw.slice(2, 4), 16);
            var b = parseInt(raw.slice(4, 6), 16);
            return (r * 299 + g * 587 + b * 114) / 1000 > 176;
        }
        var rgb = /^rgba?\(([^)]+)\)$/i.exec(value);
        if (rgb) {
            var parts = rgb[1].split(',').map(function (part) { return parseFloat(part); });
            if (parts.length >= 3) {
                return (parts[0] * 299 + parts[1] * 587 + parts[2] * 114) / 1000 > 176;
            }
        }
        return true;
    }

    /** canvas → 1bit 点阵（黑=1）。宽按字节对齐，返回 CPCL 的 EG 十六进制串。 */
    function bitmapOf(canvas) {
        var ctx = canvas.getContext('2d');
        var width = canvas.width;
        var height = canvas.height;
        var data = ctx.getImageData(0, 0, width, height).data;
        var widthBytes = Math.ceil(width / 8);
        var hex = '';

        for (var y = 0; y < height; y++) {
            var rowBits = new Uint8Array(widthBytes);
            for (var x = 0; x < width; x++) {
                var offset = (y * width + x) * 4;
                var alpha = data[offset + 3] / 255;
                // 透明背景按白处理；半透明按白底黑字混一次，别把浅灰当成点
                var r = data[offset] * alpha + 255 * (1 - alpha);
                var g = data[offset + 1] * alpha + 255 * (1 - alpha);
                var b = data[offset + 2] * alpha + 255 * (1 - alpha);
                var luminance = (r * 299 + g * 587 + b * 114) / 1000;
                if (luminance < 128) {
                    rowBits[x >> 3] |= (0x80 >> (x & 7));
                }
            }
            for (var i = 0; i < widthBytes; i++) {
                hex += (rowBits[i] < 16 ? '0' : '') + rowBits[i].toString(16).toUpperCase();
            }
        }

        return { widthBytes: widthBytes, height: height, hex: hex };
    }

    function fontOf(item, dpi, pixelSize) {
        var px = pixelSize || Math.max(6, Math.round(item.fontSize * dpi / 72));
        var family = '"Microsoft YaHei", "PingFang SC", "Hiragino Sans GB", "Source Han Sans SC", Arial, sans-serif';
        return (item.italic ? 'italic ' : '') + (item.bold ? 'bold ' : '') + px + 'px ' + family;
    }

    /** 按盒子宽度折行（中文按字断行，英文按空格断行）。 */
    function wrapLines(ctx, value, maxWidth) {
        var text = String(value === null || value === undefined ? '' : value);
        if (!text) {
            return [''];
        }

        var lines = [];
        var paragraphs = text.split(/\r?\n/);
        paragraphs.forEach(function (paragraph) {
            if (paragraph === '') {
                lines.push('');
                return;
            }
            var line = '';
            for (var i = 0; i < paragraph.length; i++) {
                var next = line + paragraph[i];
                if (ctx.measureText(next).width > maxWidth && line !== '') {
                    lines.push(line);
                    line = paragraph[i];
                } else {
                    line = next;
                }
            }
            if (line !== '') {
                lines.push(line);
            }
        });

        return lines.length ? lines : [''];
    }

    function drawTextBlock(ctx, item, value, width, height, dpi) {
        // 设计器里文本可以「盒子矮、字号大」（例如 3mm 高的参数行配 10.5pt），
        // 网页预览允许溢出显示，但 CPCL 是把这一盒打成点阵图：
        // 字号不压，点阵高度只有盒高，字形下半截会被裁掉，看起来就像「这个文本控件没转出来」。
        // 所以这里按盒子尺寸反算字号（先保证一行的高度放得下，再保证最宽的一行放得下宽度）。
        var px = Math.max(6, Math.round(item.fontSize * dpi / 72));
        var lineHeight = Math.max(1, Math.round(px * 1.25));
        if (lineHeight > height) {
            px = Math.max(5, Math.floor(height / 1.25));
            lineHeight = Math.max(1, Math.round(px * 1.25));
        }

        ctx.font = fontOf(item, dpi, px);
        var lines = wrapLines(ctx, value, width);
        var widest = lines.reduce(function (max, line) {
            return Math.max(max, ctx.measureText(line).width);
        }, 0);
        if (widest > width && widest > 0) {
            px = Math.max(5, Math.floor(px * width / widest));
            lineHeight = Math.max(1, Math.round(px * 1.25));
            ctx.font = fontOf(item, dpi, px);
            lines = wrapLines(ctx, value, width);
        }

        ctx.textBaseline = 'top';
        var maxLines = Math.max(1, Math.floor(height / lineHeight));
        if (lines.length > maxLines) {
            lines = lines.slice(0, maxLines);
        }
        ctx.fillStyle = '#000';

        lines.forEach(function (line, index) {
            var y = index * lineHeight;
            var x = 0;
            if (item.align === 'center') {
                x = Math.max(0, (width - ctx.measureText(line).width) / 2);
            } else if (item.align === 'right') {
                x = Math.max(0, width - ctx.measureText(line).width);
            }
            ctx.fillText(line, x, y);
        });
    }

    function fieldValue(item, data) {
        var path = item.binding || item.source || '';
        if (path) {
            var value = readPath(data, path);
            if (value !== undefined && value !== null) {
                return String(value);
            }
            return '';
        }
        var text = item.text || item.content || '';
        // 优先用渲染内核的 contentText：它把单花括号 {参数名} 与双花括号 {{参数名}} 都认，
        // 直接走 format 只认 {{…}}，条码/二维码里写 {TT} 会被原样发出去（用户看到的「参数没替换」）。
        if (engine() && typeof engine().contentText === 'function') {
            try {
                return engine().contentText(text, data || {});
            } catch (e) {
                // 回落下面的 format / 正则
            }
        }
        if (engine() && typeof engine().format === 'function') {
            try {
                return engine().format(text, data || {});
            } catch (e) {
                return text;
            }
        }
        return String(text).replace(/\{\{\s*([^}]+?)\s*\}\}/g, function (match, key) {
            var value = readPath(data, key);
            return value === undefined || value === null ? '' : String(value);
        });
    }

    function textBitmap(item, value, dpi) {
        var width = Math.max(1, dotsOf(item.w, dpi));
        var height = Math.max(1, dotsOf(item.h, dpi));
        var canvas = createCanvas(width, height);
        var ctx = canvas.getContext('2d');
        ctx.fillStyle = '#fff';
        ctx.fillRect(0, 0, width, height);
        drawTextBlock(ctx, item, value, width, height, dpi);
        return bitmapOf(canvas);
    }

    /** 表格：按列宽画表头与数据行，整块发一张点阵图（CPCL 没有表格指令）。 */
    function tableBitmap(item, data, dpi) {
        var width = Math.max(1, dotsOf(item.w, dpi));
        var height = Math.max(1, dotsOf(item.h, dpi));
        var canvas = createCanvas(width, height);
        var ctx = canvas.getContext('2d');
        ctx.fillStyle = '#fff';
        ctx.fillRect(0, 0, width, height);

        var columns = item.columns && item.columns.length ? item.columns : [{ title: '列1', field: 'col1', width: item.w || 30 }];
        var totalWidthMm = columns.reduce(function (sum, column) { return sum + (Number(column.width) || 30); }, 0) || item.w;
        var pxPerMm = width / Math.max(1, item.w);

        var rows = [];
        if (item.binding || item.source) {
            var source = readPath(data, item.binding || item.source);
            if (Array.isArray(source)) {
                rows = source;
            }
        }

        var headerHeight = item.showHeader ? Math.max(0, dotsOf(item.headerHeight, dpi)) : 0;
        var rowHeight = Math.max(1, dotsOf(item.rowHeight, dpi));
        var cellWidths = columns.map(function (column) {
            return Math.max(1, Math.round((Number(column.width) || 30) * pxPerMm));
        });
        var fontSizePx = Math.max(6, Math.round(item.fontSize * dpi / 72));

        ctx.strokeStyle = '#000';
        ctx.lineWidth = 1;
        ctx.textBaseline = 'middle';
        ctx.fillStyle = '#000';

        function drawRow(values, top, heightDots, bold) {
            ctx.font = (bold ? 'bold ' : '') + fontSizePx + 'px "Microsoft YaHei", "PingFang SC", Arial, sans-serif';
            var left = 0;
            for (var i = 0; i < columns.length; i++) {
                var cellWidth = cellWidths[i];
                if (heightDots > 0) {
                    ctx.strokeRect(left + 0.5, top + 0.5, cellWidth - 1, heightDots - 1);
                    var value = String(values[i] === undefined || values[i] === null ? '' : values[i]);
                    var align = columns[i].align || 'left';
                    if (align === 'center') {
                        ctx.textAlign = 'center';
                    } else if (align === 'right') {
                        ctx.textAlign = 'right';
                    } else {
                        ctx.textAlign = 'left';
                    }
                    var padding = 4;
                    var textX = align === 'center' ? left + cellWidth / 2 : (align === 'right' ? left + cellWidth - padding : left + padding);
                    ctx.fillText(value, textX, top + heightDots / 2, cellWidth - padding * 2);
                }
                left += cellWidth;
            }
        }

        if (headerHeight > 0) {
            drawRow(columns.map(function (column) { return column.title || ''; }), 0, headerHeight, true);
        }

        var maxRows = Math.max(0, Math.floor((height - headerHeight) / rowHeight));
        rows.slice(0, maxRows).forEach(function (row, index) {
            var values = columns.map(function (column) {
                var value = readPath(row, column.field || '');
                return value === undefined || value === null ? '' : value;
            });
            drawRow(values, headerHeight + index * rowHeight, rowHeight, false);
        });

        return bitmapOf(canvas);
    }

    function loadImage(src) {
        return new Promise(function (resolve) {
            if (!src) {
                resolve(null);
                return;
            }
            var image = new global.Image();
            // 同源/内联/允许跨域的资源才能进 canvas；不允许跨域时直接放弃（提示用户改成本地图片）
            image.crossOrigin = 'anonymous';
            image.onload = function () { resolve(image); };
            image.onerror = function () { resolve(null); };
            image.src = src;
        });
    }

    function imageBitmap(item, data, dpi) {
        var src = item.src || (item.binding ? readPath(data, item.binding) : '') || '';
        return loadImage(src).then(function (image) {
            if (!image) {
                return null;
            }
            var width = Math.max(1, dotsOf(item.w, dpi));
            var height = Math.max(1, dotsOf(item.h, dpi));
            var canvas = createCanvas(width, height);
            var ctx = canvas.getContext('2d');
            ctx.fillStyle = '#fff';
            ctx.fillRect(0, 0, width, height);
            ctx.drawImage(image, 0, 0, width, height);
            return bitmapOf(canvas);
        });
    }

    /* ------------------------------------------------------------------ 指令拼装 */

    function qrCommand(item, value, x, y, dpi, warnings) {
        var text = String(value || '');
        if (!text) {
            warnings.push('二维码内容为空，已跳过：' + item.id);
            return [];
        }
        var unit = clampNumber(item.scale, 4, 1, 32);
        var widthDots = dotsOf(item.w, dpi);
        var heightDots = dotsOf(item.h, dpi);
        // QR 的 unit 是放大倍数（1 单位 = 21 模块），按盒子较小边反推，取 1..16
        var size = Math.max(1, Math.min(widthDots, heightDots));
        var magnification = Math.max(1, Math.min(16, Math.round(size / (21 * 2)) || 1));
        return [
            joinCommand(['BARCODE', 'QR', x, y, 'M', magnification, 'U', unit]),
            'MA,' + text,
            'ENDQR'
        ];
    }

    function barcodeCommand(item, value, x, y, dpi, warnings) {
        var text = String(value || '');
        if (!text) {
            warnings.push('条码内容为空，已跳过：' + item.id);
            return [];
        }
        var kind = String(item.kind || 'code128').toLowerCase();
        var type = BARCODE_TYPES[kind];
        if (!type) {
            type = '128';
            warnings.push('条码类型 ' + kind + ' 暂不支持，已按 CODE128 发送：' + item.id);
        }
        var heightDots = Math.max(1, Math.round(item.height || dotsOf(item.h, dpi)));
        return [joinCommand(['BARCODE', type, 1, 1, heightDots, x, y, text])];
    }

    /**
     * 生成 CPCL。
     * @param {object} doc .rtpf 文档
     * @param {object} data 模板参数/数据
     * @param {object} [options] { dpi, copies, nativeText, margin }
     * @returns {Promise<{text:string, bytes:Uint8Array, dpi:number, widthDots:number, heightDots:number, warnings:string[], commands:number}>}
     */
    async function build(doc, data, options) {
        var opts = options || {};
        var dpi = clampNumber(opts.dpi, DEFAULT_DPI, 72, 600);
        var copies = clampNumber(opts.copies, 1, 1, 99);
        var normalized = normalizeDoc(doc);
        var page = normalized.page;
        var margin = page.margin;
        var widthDots = dotsOf(page.width, dpi);
        var heightDots = dotsOf(page.height, dpi);
        var offsetX = dotsOf(margin.left, dpi);
        var offsetY = dotsOf(margin.top, dpi);
        var warnings = [];
        var lines = [];

        lines.push(joinCommand(['!', 0, dpi, dpi, heightDots, copies]));
        lines.push(joinCommand(['PAGE-WIDTH', widthDots]));

        var elements = normalized.elements.slice().sort(function (a, b) { return (a.y - b.y) || (a.x - b.x); });

        for (var index = 0; index < elements.length; index++) {
            var item = elements[index];
            var x = dotsOf(item.x, dpi) + offsetX;
            var y = dotsOf(item.y, dpi) + offsetY;
            var type = String(item.type || 'text').toLowerCase();

            if (type === 'qrcode') {
                lines = lines.concat(qrCommand(item, fieldValue(item, data), x, y, dpi, warnings));
                continue;
            }

            if (type === 'barcode') {
                lines = lines.concat(barcodeCommand(item, fieldValue(item, data), x, y, dpi, warnings));
                continue;
            }

            if (type === 'line') {
                var thickness = Math.max(1, dotsOf(item.borderWidth || 0.2, dpi));
                var lineY = y + Math.round(dotsOf(item.h, dpi) / 2);
                lines.push(joinCommand(['LINE', x, lineY, x + dotsOf(item.w, dpi), lineY, thickness]));
                continue;
            }

            if (type === 'rect') {
                var boxWidth = Math.max(1, dotsOf(item.borderWidth || 0.2, dpi));
                lines.push(joinCommand(['BOX', x, y, x + dotsOf(item.w, dpi), y + dotsOf(item.h, dpi), boxWidth]));
                continue;
            }

            var bitmap = null;
            if (type === 'table') {
                bitmap = tableBitmap(item, data, dpi);
            } else if (type === 'image') {
                bitmap = await imageBitmap(item, data, dpi);
                if (!bitmap) {
                    warnings.push('图片取不到或跨域受限，已跳过：' + (item.src || item.id));
                }
            } else if (type === 'pageinfo') {
                var pageText = (item.text && item.text.indexOf('共') >= 0) ? '共 1 页' : '第 1 页';
                bitmap = textBitmap(item, pageText, dpi);
            } else {
                bitmap = textBitmap(item, fieldValue(item, data), dpi);
            }

            if (!bitmap) {
                continue;
            }

            var maxBytes = 36000;
            if (bitmap.widthBytes > maxBytes) {
                warnings.push('元素过宽，已跳过（' + bitmap.widthBytes + ' 字节/行）：' + item.id);
                continue;
            }

            lines.push(joinCommand(['EG', bitmap.widthBytes, bitmap.height, x, y, bitmap.hex]));
        }

        lines.push('FORM');
        lines.push('PRINT');

        var text = lines.join('\r\n') + '\r\n';
        var bytes = new Uint8Array(text.length);
        for (var i = 0; i < text.length; i++) {
            bytes[i] = text.charCodeAt(i) & 0xff;
        }

        return {
            text: text,
            bytes: bytes,
            dpi: dpi,
            widthDots: widthDots,
            heightDots: heightDots,
            copies: copies,
            warnings: warnings,
            commands: lines.length
        };
    }

    /** 只生成一份指令预览文本（不转字节），供界面「查看 CPCL」用。 */
    function preview(doc, data, options) {
        return build(doc, data, options).then(function (result) {
            return result;
        });
    }

    global.RtpfCpcl = {
        build: build,
        preview: preview,
        normalizeDoc: normalizeDoc,
        DEFAULT_DPI: DEFAULT_DPI,
        BARCODE_TYPES: BARCODE_TYPES
    };
})(window);
