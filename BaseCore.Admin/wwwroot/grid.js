// 表格列宽拖拽：给每个表头挂一个手柄，拖动时改 <col> 的宽度，
// 松手后把 { 列名: 宽度 } 回调给 Blazor 组件（EntityCrud.OnColumnsResized）保存到用户偏好。
window.bcGrid = window.bcGrid || {};

// 每个文档（= 每一次真实的页面加载）一个随机标记。网格的行缓存拿它区分两种情况：
//   · 页签内切走再切回（同一个 document）：直接显示上次的结果，不再请求列表接口；
//   · 刷新 / 重新打开 / 换地址进入（新的 document）：一定要重新查，避免看到上一份页面的旧数据。
window.bcGrid.docToken = function () {
    if (!window.__bcDocToken) {
        window.__bcDocToken = Date.now().toString(36) + Math.random().toString(36).slice(2, 10);
    }
    return window.__bcDocToken;
};

(function () {
    "use strict";

    var MIN_WIDTH = 60;

    function widthOf(element, fallback) {
        if (!element) {
            return fallback;
        }

        if (element.getBoundingClientRect) {
            var rect = element.getBoundingClientRect();
            if (rect && rect.width > 0) {
                return Math.round(rect.width);
            }
        }

        var width = parseInt(element.style.width, 10);
        return width > 0 ? width : fallback;
    }

    function colOf(table, index) {
        var cols = table.querySelectorAll("colgroup > col");
        return cols.length > index ? cols[index] : null;
    }

    function renderedWidths(table) {
        var cols = table.querySelectorAll("colgroup > col");
        var widths = [];
        var total = 0;
        for (var i = 0; i < cols.length; i++) {
            var width = cols[i].getBoundingClientRect ? cols[i].getBoundingClientRect().width : 0;
            if (!(width > 0)) {
                return null;
            }

            widths.push(width);
            total += width;
        }

        return widths.length && total > 0 ? { widths: widths, total: total } : null;
    }

    // 列宽统一用百分比表达：表格是 table-layout: fixed + width:100%，
    // 各列写 px 时浏览器会把「指定宽度之和与表格宽度之差」再平摊回每一列，
    // 于是 <col> 写 100px 实际渲染 135px；一旦拖动把某列改成 136px，这一列的
    // min-width 又参与一次分配，实际渲染直接跳到 177px —— 这就是用户说的「瞬移」。
    // 所以初始化时按当前渲染宽度把整组列换算成百分比（总和 100%），
    // 之后浏览器不再有「剩余空间」可平摊，拖多少就是多少。
    //
    // actionsPx > 0 时操作列不参与「按比例分掉全部宽度」：它先拿走自己的目标宽度
    // （= 这一页按钮实际需要的 px），剩下的宽度才按比例分给数据列。
    // 否则操作列会被当成普通列按比例摊平——按钮只有 2 个的页面照样占一大条空白，
    // 这正是「操作列宽度跟按钮数量无关」的原因。
    function normalizeWidths(table, actionsPx) {
        var snapshot = renderedWidths(table);
        if (!snapshot) {
            return false;
        }

        var cols = table.querySelectorAll("colgroup > col");
        var total = snapshot.total;
        var actionIndex = -1;
        for (var a = 0; a < cols.length; a++) {
            if (cols[a].classList.contains("bc-col-actions")) {
                actionIndex = a;
                break;
            }
        }

        // 批量删除勾选列（.bc-col-batch）是固定窄列，跟操作列一样不参与数据列的按比例平摊：
        // 不排除的话每次规范化都会分走一点宽度，拖几下列就被挤窄了。
        var batchIndex = -1;
        for (var b = 0; b < cols.length; b++) {
            if (cols[b].classList.contains("bc-col-batch")) {
                batchIndex = b;
                break;
            }
        }
        var batchWidth = batchIndex >= 0 ? snapshot.widths[batchIndex] : 0;

        // 目标宽度不能把表格撑爆：至少给数据列留 MIN_WIDTH
        var actionsPx = actionsPx > 0 ? Math.min(Math.round(actionsPx), Math.floor(total - MIN_WIDTH)) : 0;
        var dataTotal = total - (actionIndex >= 0 ? snapshot.widths[actionIndex] : 0) - batchWidth;
        var dataFree = total - actionsPx - batchWidth;

        for (var i = 0; i < cols.length; i++) {
            var width = snapshot.widths[i];
            if (i === actionIndex && actionsPx > 0) {
                cols[i].style.width = (actionsPx / total * 100).toFixed(4) + "%";
            } else if (i === batchIndex) {
                cols[i].style.width = (batchWidth / total * 100).toFixed(4) + "%";
            } else if (dataTotal > 0) {
                // 数据列：在「表格宽 - 操作列目标宽」里按当前宽度比例分
                var share = width / dataTotal;
                cols[i].style.width = (dataFree * share / total * 100).toFixed(4) + "%";
            } else {
                cols[i].style.width = (width / total * 100).toFixed(4) + "%";
            }

            // <col> 上的 min-width 会和百分比宽度打架（拖动收缩时被它顶住），这里清掉；
            // 表头 th 上由页面渲染的默认最小宽度仍然保留，作为拖到极窄时的下限。
            cols[i].style.minWidth = "";
        }

        return true;
    }

    function collectWidths(table) {
        var widths = {};
        var cols = table.querySelectorAll("colgroup > col");
        for (var i = 0; i < cols.length; i++) {
            var name = cols[i].getAttribute("data-field");
            if (!name) {
                continue;
            }

            // 列宽现在存的是百分比，回传给 Blazor 的偏好仍然是像素（渲染宽度）。
            var width = Math.round(cols[i].getBoundingClientRect().width || 0);
            if (width > 0) {
                widths[name] = width;
            }
        }

        return widths;
    }

    function startDrag(table, th, index, event) {
        event.preventDefault();
        event.stopPropagation();

        var state = table.__bcGrid;
        if (!state) {
            return;
        }

        // 先把整组列宽换成百分比，拖动期间就不会再被「剩余空间平摊」影响；
        // 手感必须是 1:1：鼠标移 1px，这一列就宽 1px，其余列按比例让出（总宽不变）。
        // 操作列的目标宽度要一起带进去，否则拖动会把它的宽度也按比例摊平，
        // 松手后又要重算一次，视觉上是「操作列跟着抖一下」。
        normalizeWidths(table, measureActionsWidth(table));

        var snapshot = renderedWidths(table);
        if (!snapshot || !snapshot.widths[index]) {
            return;
        }

        state.drag = {
            table: table,
            index: index,
            th: th,
            cells: table.tHead && table.tHead.rows.length ? table.tHead.rows[0].cells : null,
            startX: event.clientX,
            startWidth: snapshot.widths[index],
            widths: snapshot.widths,
            total: snapshot.total
        };

        document.body.classList.add("bc-col-resizing");
        document.addEventListener("mousemove", onMove);
        document.addEventListener("mouseup", onUp);
    }

    function onMove(event) {
        var state = active();
        if (!state || !state.drag) {
            return;
        }

        var drag = state.drag;
        var cols = drag.table.querySelectorAll("colgroup > col");

        // 批量删除勾选列是固定宽窄的功能列，拖动数据列时保持自己的宽度不参与按比例缩放
        var batchIndex = -1;
        for (var b = 0; b < cols.length; b++) {
            if (cols[b].classList.contains("bc-col-batch")) {
                batchIndex = b;
                break;
            }
        }
        var batchWidth = batchIndex >= 0 ? drag.widths[batchIndex] : 0;

        var count = drag.widths.length;
        var movableCount = count - (batchIndex >= 0 ? 1 : 0);
        var movableTotal = drag.total - batchWidth;
        var restMin = MIN_WIDTH * Math.max(movableCount - 1, 0);
        var target = Math.round(drag.startWidth + (event.clientX - drag.startX));
        target = Math.max(MIN_WIDTH, Math.min(target, Math.round(movableTotal) - restMin));

        var restStart = movableTotal - drag.startWidth;
        var restTarget = movableTotal - target;
        var ratio = restStart > 0 ? restTarget / restStart : 1;

        var cells = drag.cells;
        for (var i = 0; i < count; i++) {
            if (!cols[i]) {
                continue;
            }

            if (i === batchIndex) {
                cols[i].style.width = (batchWidth / drag.total * 100).toFixed(4) + "%";
                continue;
            }

            var width = i === drag.index ? target : drag.widths[i] * ratio;
            cols[i].style.width = (width / drag.total * 100).toFixed(4) + "%";
            cols[i].style.minWidth = "";

            // 被拖这列的表头 min-width 跟着目标宽度走，否则把列拖窄会先被默认的
            // 100px/160px 下限顶住，手感变成「拖不动，然后突然一跳」。
            if (cells && cells[i] && i === drag.index) {
                cells[i].style.minWidth = target + "px";
            }
        }
    }

    function onUp() {
        document.removeEventListener("mousemove", onMove);
        document.removeEventListener("mouseup", onUp);
        document.body.classList.remove("bc-col-resizing");

        var state = active();
        if (!state || !state.drag) {
            return;
        }

        var table = state.drag.table;
        state.drag = null;

        var widths = collectWidths(table);
        try {
            if (state.ref) {
                state.ref.invokeMethodAsync("OnColumnsResized", JSON.stringify(widths));
            }
        } catch (error) {
            // 组件已经销毁（切页）时忽略
        }

        // 弹窗里的轻量表格（没有 Blazor 回调）自己存 localStorage，下次打开还是这份宽度。
        // 存百分比而不是像素：弹窗在不同屏幕/缩放下的可用宽度不一样，百分比才是同一个观感。
        if (table.__bcResize && table.__bcResize.key) {
            saveSimpleWidths(table.__bcResize.key, readPercentWidths(table));
        }

        // 拖拽过程中是按比例缩放（操作列跟着缩水），松手后立刻按按钮实际需要恢复，
        // 否则要等下一次渲染（切页/再查询）才纠正回来。
        syncActionsWidth(table);
    }

    var lastState = null;

    function active() {
        return lastState;
    }

    // 表头是 sticky 的，下面那行查询框要贴在表头下沿，所以把表头真实高度写给 CSS 变量。
    // 表头会换行/字号变化，所以用 ResizeObserver + window.resize 两个入口都刷一次。
    //
    // 为什么还要用 JS 显式写一次 style（CSS 里已经写了 position: sticky）：
    // 实测 Chrome 下“表格从 border-collapse: collapse 改成 separate”的这次样式变更不会重新注册
    // th 的 sticky——CSS 计算值已经是 separate、position 也是 sticky，但滚动时表头照样被卷走；
    // 只要在加载后对 th 再写一次内联 position/top 触发重算，就正常固定在顶部了。
    function syncHeadHeight(table) {
        if (!table || !table.tHead || !table.tHead.rows.length) {
            return;
        }

        var row = table.tHead.rows[0];
        var height = row.getBoundingClientRect().height;
        if (height <= 0) {
            return;
        }

        var headPx = Math.round(height);
        table.style.setProperty("--bc-head-h", headPx + "px");

        // 空数据 / 等待的覆盖层要盖在「表头以下」，所以把整张 thead 的高度也写给外层容器：
        // 表头可能是两行（标题行 + 查询行），写死一个常量在显示查询行时会错位。
        var host = table.closest(".bc-table-wrap") || table.parentElement;
        if (host) {
            var theadPx = Math.round(table.tHead.getBoundingClientRect().height);
            if (theadPx > 0) {
                host.style.setProperty("--bc-grid-head-h", theadPx + "px");
            }

            // 表头高度一变，覆盖层的可视区起点跟着变（覆盖层本身不会自动重排）
            watchGridOverlay(host);
            pinOverlays(host);
        }

        for (var i = 0; i < row.cells.length; i++) {
            row.cells[i].style.position = "sticky";
            row.cells[i].style.top = "0px";
        }

        // 查询行整行贴在表头下沿：位置按表头实际高度算，不然表头换行后会被遮住一截。
        var filterRows = table.tHead.querySelectorAll("tr.bc-filter-row");
        for (var r = 0; r < filterRows.length; r++) {
            var cells = filterRows[r].cells;
            for (var c = 0; c < cells.length; c++) {
                cells[c].style.position = "sticky";
                cells[c].style.top = headPx + "px";
            }
        }
    }

    // ===== 「正在查询 / 暂无数据」覆盖层：钉在当前可视区里 =====
    // 根因：.bc-table-wrap 同时是 position:relative 的包含块和 overflow:auto 的滚动容器。
    // 绝对定位子元素属于「滚动内容」，会跟着内容一起往上卷走 —— 数据一多、滚到底部再点刷新，
    // 覆盖层（top = 表头高、内容垂直居中）已经跑到视口上方，用户看到的就是
    // 「点了刷新，加载框不见，表格也不动」。空数据覆盖层同理（查完没数据也一样看不到）。
    // 所以每次渲染 / 滚动 / 尺寸变化都把它的 top / height 改写成「此刻可视区」的坐标：
    //   top    = scrollTop + 表头高（表头是 sticky 的，不能盖住它）
    //   height = clientHeight - 表头高
    // 横向也要跟着 scrollLeft，否则横向滚动后覆盖层左边缘被卷走。
    var GRID_OVERLAY_CLASS = "bc-grid-overlay";

    function gridOverlayHost(table) {
        if (!table) {
            return null;
        }

        var host = table.closest ? table.closest(".bc-table-wrap") : null;
        return host || table.parentElement;
    }

    // 表头高度：优先用 syncHeadHeight 写下的 CSS 变量（thead 可能是两行：标题行 + 查询行），
    // 拿不到（页面还没 init 过）就现量一次 thead。
    function gridHeadHeight(host) {
        if (!host) {
            return 0;
        }

        var px = parseFloat(host.style.getPropertyValue("--bc-grid-head-h") || "");
        if (px > 0) {
            return px;
        }

        var table = host.querySelector("table.bc-table") || host.querySelector("table");
        if (table && table.tHead && table.tHead.rows.length) {
            px = table.tHead.getBoundingClientRect().height;
            if (px > 0) {
                return Math.round(px);
            }
        }

        return 0;
    }

    function pinOverlays(host) {
        if (!host || !host.children) {
            return;
        }

        var head = gridHeadHeight(host);
        var top = Math.max(0, (host.scrollTop || 0)) + head;
        var height = (host.clientHeight || 0) - head;
        if (height < 0) {
            height = 0;
        }

        var left = Math.max(0, (host.scrollLeft || 0));
        var width = (host.clientWidth || 0);

        for (var i = 0; i < host.children.length; i++) {
            var child = host.children[i];
            if (!child.classList || !child.classList.contains(GRID_OVERLAY_CLASS)) {
                continue;
            }

            child.style.top = Math.round(top) + "px";
            child.style.height = Math.round(height) + "px";
            child.style.bottom = "auto";
            child.style.left = Math.round(left) + "px";
            child.style.width = width > 0 ? Math.round(width) + "px" : "";
            child.style.right = "auto";
        }
    }

    // 每个滚动容器只绑一次：滚动、尺寸变化、子节点增删（覆盖层是 Blazor 挂载/卸载的）都要重算。
    // 覆盖层是绝对定位、不参与布局，改它的 top/height 不会反过来触发容器的 resize，不会自激。
    function watchGridOverlay(host) {
        if (!host || host.__bcOverlayWatch) {
            return;
        }

        host.__bcOverlayWatch = true;
        // scroll 事件不冒泡，但真正的滚动容器就是 .bc-table-wrap 自己，绑它身上即可
        host.addEventListener("scroll", function () {
            pinOverlays(host);
        }, { passive: true });

        if (window.ResizeObserver) {
            var resizeObserver = new ResizeObserver(function () {
                pinOverlays(host);
            });
            resizeObserver.observe(host);
        }

        if (window.MutationObserver) {
            var mutationObserver = new MutationObserver(function () {
                pinOverlays(host);
            });
            // 只盯 host 的直接子节点（覆盖层的挂载/卸载），不看 tbody 的行变化
            mutationObserver.observe(host, { childList: true });
        }
    }

    // 对外入口：组件每次渲染后调一次（首次渲染时 --bc-grid-head-h 才刚写好，必须重算）。
    window.bcGrid.pinOverlay = function (table) {
        var host = gridOverlayHost(table);
        if (!host) {
            return;
        }

        watchGridOverlay(host);
        pinOverlays(host);
    };

    // 对外入口：列表重新查询之前调一次，把网格滚回顶部。
    // 为什么需要：.bc-table-wrap 是滚动容器，里面的 scrollTop 不归 Blazor 管，换了一批数据它也不会自己归零 ——
    // 用户滚到中间或底部再点「查询」/ 换每页条数 / 翻页，新数据的第一行落在视口上方，
    // 看到的只是「行内容换了、位置没动」，观感像没刷新（翻页也接不上第一页）。新结果从第一条看起才符合预期。
    // 只重置纵向：用户横向滚到「操作」列是有意的，换页后保持横向位置更顺手。
    window.bcGrid.resetScroll = function (table) {
        var host = gridOverlayHost(table);
        if (!host) {
            return;
        }

        watchGridOverlay(host);
        if (host.scrollTop > 0) {
            host.scrollTop = 0;
        }
        // 归零后覆盖层要按新的 scrollTop 重新钉一次（scroll 事件在部分内核里是异步派发的）
        pinOverlays(host);
    };

    // 操作列宽度按「这一页真正渲染出来的按钮」量出来：
    // 只有 2 个按钮（详情 + 编辑）就窄，5 个按钮（重新生成 / 禁用 / 删除 …）就宽。
    // 以前这里是「把最后一列数据列设成 auto 吸收剩余空间」，但随后的 normalizeWidths
    // 会把所有列（含操作列）改写成百分比、总和 100%，操作列又被摊成「按比例的一格」，
    // 于是 2 个按钮的页面和 5 个按钮的页面宽度几乎一样（实测 144px vs 283px，甚至 415px）。
    // 现在改成：先把目标宽度量出来，再交给 normalizeWidths 在百分比里预先扣掉，
    // 这样操作列在任何容器宽度下都正好等于按钮所需宽度，剩余空间只分给数据列。
    var ACTIONS_MIN_WIDTH = 96;
    var ACTIONS_MAX_WIDTH = 520;
    // 一页里每行的按钮可能不一样（例如租户行按状态多一个「禁用」）：取前若干行样本求最大值，
    // 不逐行量——59 行的字典页逐行 getBoundingClientRect 会让每次渲染都变慢。
    var ACTIONS_SAMPLE_ROWS = 8;

    function measureActionsWidth(table) {
        var cells = [];
        if (table.tHead) {
            var headCell = table.tHead.querySelector('th.bc-col-actions');
            if (headCell) {
                cells.push(headCell);
            }
        }
        for (var t = 0; t < table.tBodies.length; t++) {
            var tds = table.tBodies[t].querySelectorAll('td.bc-col-actions');
            for (var i = 0; i < tds.length && i < ACTIONS_SAMPLE_ROWS; i++) {
                cells.push(tds[i]);
            }
        }

        var needed = 0;
        for (var c = 0; c < cells.length; c++) {
            var cell = cells[c];
            var style = window.getComputedStyle(cell);
            var pad = (parseFloat(style.paddingLeft) || 0) + (parseFloat(style.paddingRight) || 0);

            // 按子节点「自身宽度 + 外边距」求和，而不是取首尾子节点的外框跨度。
            // 跨度法会把 position:fixed 的行内弹窗遮罩（宽度是整个视口）算进去，
            // 也会把块级包裹层（宽度等于整格内容宽）当成按钮宽度 —— 于是每次量完都往上爬一点，
            // 表现就是「点过编辑/详情、弹窗关掉后，操作列自己变宽了一点」。
            var sum = 0;
            var counted = 0;
            for (var k = 0; k < cell.children.length; k++) {
                var child = cell.children[k];
                var childStyle = window.getComputedStyle(child);
                if (childStyle.display === 'none' ||
                    childStyle.position === 'fixed' ||
                    childStyle.position === 'absolute') {
                    continue;
                }
                var rect = child.getBoundingClientRect();
                if (rect.width <= 0) {
                    continue;
                }
                sum += rect.width +
                    (parseFloat(childStyle.marginLeft) || 0) +
                    (parseFloat(childStyle.marginRight) || 0);
                counted++;
            }

            if (!counted) {
                continue;
            }

            // 余量给百分比换算的取整误差留着（列宽最后按 % 写回，1412px 的表会差 1~3px），
            // 少留一点就会出现「最后一颗按钮被省略号吃掉」——只看得见「…」。
            var width = Math.ceil(sum + pad) + 12;

            // 单元格已经在裁内容时（滚动宽 > 可视宽），说明子节点求和漏算了间距/包裹层的宽度，
            // 直接采纳浏览器给出的真实内容宽度，比我们自己加更稳妥。
            if (cell.scrollWidth > cell.clientWidth) {
                width = Math.max(width, Math.ceil(cell.scrollWidth) + 12);
            }

            if (width > needed) {
                needed = width;
            }
        }

        if (needed <= 0) {
            return 0;
        }

        return Math.max(ACTIONS_MIN_WIDTH, Math.min(needed, ACTIONS_MAX_WIDTH));
    }

    // 页面对这一列的「声明宽度」（px）：EntityCrud 渲染时写的是 px 定宽，
    // 但这里把列换算成百分比后会覆盖它，所以 px 值缓存到 <col> 上供 min-width 计算用。
    function declaredPx(col) {
        var raw = col.style.width || '';
        if (raw.indexOf('px') > 0) {
            var px = parseFloat(raw);
            if (px > 0) {
                col.__bcDeclared = px;
                return px;
            }
        }

        if (col.__bcDeclared > 0) {
            return col.__bcDeclared;
        }

        var rectPx = col.getBoundingClientRect().width;
        if (rectPx > 0) {
            col.__bcDeclared = rectPx;
            return rectPx;
        }

        return 0;
    }

    function syncActionsWidth(table) {
        var col = table.querySelector('colgroup > col.bc-col-actions');
        if (!col) {
            return;
        }

        var target = measureActionsWidth(table);

        // 各数据列的声明宽度之和：表格最小宽度要用它，否则窄容器里操作列会被压回去裁字
        var cols = table.querySelectorAll('colgroup > col');
        var declared = 0;
        for (var k = 0; k < cols.length; k++) {
            if (cols[k] !== col) {
                declared += declaredPx(cols[k]);
            }
        }

        // 关键一步：把操作列的目标宽度交给 normalizeWidths，由它在百分比里先扣掉这一份
        normalizeWidths(table, target);

        if (target <= 0) {
            return;
        }

        // 表格最小宽度：EntityCrud 按「各列定宽之和 + 190」写在 table 的 style 上。
        // 按钮多到超过 190 时必须把它一起抬上去，超出的部分由 .bc-table-wrap 横向滚动
        // （操作列 sticky 在右侧，滚动时始终可见）。只抬高、不下调：下调会和 EntityCrud
        // 每次渲染写的 min-width 打架。
        var wanted = Math.ceil(declared + target);
        if (wanted > (parseFloat(table.style.minWidth) || 0) + 1) {
            table.style.minWidth = wanted + 'px';
        }
    }

    // 行内弹窗（租户的禁用/驳回/有效期从操作列按钮打开）挂在 td.bc-col-actions 里，
    // 而操作列是 sticky + z-index:2 的层叠上下文：弹窗遮罩会被困在单元格这一层，
    // sticky 表头（z-index:5）会画到遮罩上面。CSS 用 :has() 解决，这里给老内核兜底：
    // 弹窗出现/消失时给所在单元格加/去 .bc-cell-modal（静默失败也不影响功能）。
    function watchInlineModals(table) {
        if (table.__bcModalWatch || !window.MutationObserver) {
            return;
        }

        var sync = function () {
            var cells = table.querySelectorAll('td.bc-col-actions');
            for (var i = 0; i < cells.length; i++) {
                cells[i].classList.toggle('bc-cell-modal', !!cells[i].querySelector('.bc-modal-mask'));
            }
        };

        // 操作列里的按钮常常不是「这一帧」就有的：行操作组件（TenantRenameActions 这类）要先
        // 异步问一次权限才决定画不画按钮，画完只重渲染它自己，**父组件 EntityCrud 不会重渲染**，
        // 于是 bcGrid.init 里的那次测宽量到的是「按钮还没出来」的窄宽度，等按钮出现后就被
        // overflow:hidden 裁成省略号（2026-11-22 租户管理「最后一个是详情，后面带 ...」）。
        // 这里盯住单元格的子节点变化，在按钮出现后补一次测宽；用 rAF 合帧，避免每加一颗按钮量一次。
        var remeasure = function () {
            if (table.__bcWidthFrame) {
                return;
            }

            var run = function () {
                table.__bcWidthFrame = 0;
                syncActionsWidth(table);
            };

            if (window.requestAnimationFrame) {
                table.__bcWidthFrame = window.requestAnimationFrame(run);
            } else {
                table.__bcWidthFrame = window.setTimeout(run, 16);
            }
        };

        var onChange = function () {
            sync();
            remeasure();
        };

        var observer = new MutationObserver(onChange);
        // 只盯子节点增删：弹窗开合就是挂载/卸载 .bc-modal-mask，改类名不会触发回环
        observer.observe(table, { childList: true, subtree: true });
        table.__bcModalWatch = observer;
        sync();
    }

    window.bcGrid.init = function (table, dotNetRef) {
        if (!table || !dotNetRef) {
            return;
        }

        var state = table.__bcGrid;
        if (!state) {
            state = { ref: dotNetRef, drag: null };
            table.__bcGrid = state;
        } else {
            state.ref = dotNetRef;
        }

        lastState = state;

        syncHeadHeight(table);
        syncActionsWidth(table);
        watchInlineModals(table);
        if (window.ResizeObserver) {
            var observer = new ResizeObserver(function () {
                syncHeadHeight(table);
                syncActionsWidth(table);
            });
            observer.observe(table.tHead.rows[0]);
        }

        if (!window.__bcGridHeadHeightBound) {
            window.__bcGridHeadHeightBound = true;
            window.addEventListener("resize", function () {
                var current = lastState && lastState.tableElement;
                if (current) {
                    syncHeadHeight(current);
                }
            });

            // 日期控件：点控件任意位置（不是只点右边的小日历图标）就弹出日历。
            // Chrome/Edge 支持 showPicker()；不支持的浏览器保持原生行为，不要报错。
            document.addEventListener("click", function (event) {
                var target = event.target;
                if (!target || target.tagName !== "INPUT" || (target.type || "").toLowerCase() !== "date") {
                    return;
                }

                if (typeof target.showPicker !== "function") {
                    return;
                }

                // 已经聚焦的输入框再点一次会重复弹，只在还没聚焦时主动弹一次
                try {
                    target.showPicker();
                } catch (e) {
                    // 用户手势不被浏览器认可时会抛 NotAllowedError，忽略即可
                }
            }, true);
        }

        state.tableElement = table;

        var ths = table.querySelectorAll("thead th");
        for (var i = 0; i < ths.length; i++) {
            var th = ths[i];
            // 表头下面那行查询框（tr.bc-filter-row）用的也是 <th>，但它不是列：
            // 手柄挂在它上面只会出现在「×」清空按钮旁边，而且它的下标已经超出 colgroup 的列数，
            // 拖动时找不到对应的 <col>（还会把列宽算错）。只有第一行（标题行）的 th 才挂手柄。
            if (th.closest("tr.bc-filter-row") || th.classList.contains("bc-col-actions") || th.classList.contains("bc-col-batch") || th.querySelector(".bc-col-resizer")) {
                continue;
            }

            (function (thElement, index) {
                var handle = document.createElement("span");
                handle.className = "bc-col-resizer";
                handle.title = "拖动调整列宽";
                handle.addEventListener("mousedown", function (event) {
                    startDrag(table, thElement, index, event);
                });
                thElement.appendChild(handle);
            })(th, i);

            // 列宽不再同步成表头 min-width：页面每次渲染会把列宽写成 px
            // （<col style="width:Npx;min-width:Npx">），px 之和与表格 100% 宽度不等时浏览器
            // 会把差额平摊回每一列，拖动时就会「瞬移」。这里统一换算成百分比（见 normalizeWidths）。
        }

        // 不再在这里补一次 normalizeWidths：上面 syncActionsWidth 已经调用过，
        // 而且它带上了操作列的目标宽度。再调一次（不带目标）会把操作列又摊回按比例的一格，
        // 「操作列宽度跟按钮数量无关」的毛病就是这么回来的。
    };

    // 只读单表页面（例如「在线用户」）不接 init：不需要列宽拖拽，也不需要把列宽回写服务端。
    // 但「正在查询 / 暂无数据」覆盖层要贴在表头下沿，而表头高度会随字体缩放、换行变化，
    // 所以单独暴露一个同步入口，由组件在每次渲染后调用（它只写 --bc-head-h / --bc-grid-head-h）。
    // ── 轻量可拖拽（弹窗里的表格：垃圾站）─────────────────────────────────────────
    // 弹窗表格（EntityCrud 的垃圾站 / TreeDetailPanel 的 RecycleBinPanel）没有 Blazor 的
    // DotNetObjectReference，也不想把列宽写进「列设置」偏好，但用户希望「像列表页一样能拖」。
    // 这里复用同一套手柄 + 拖拽逻辑，只把「松手后做什么」换成写 localStorage：
    //   · normalizeWidths 只认 <colgroup>，页面里没写就按当前渲染宽度补一份；
    //   · 宽度存百分比（弹窗宽度随屏幕变化，存 px 换个屏幕就错位）；
    //   · 列是固定的 6 列，所以按列下标存，不用列名。
    function ensureColgroup(table) {
        var group = table.querySelector("colgroup");
        if (group && group.children.length) {
            return group;
        }

        var heads = table.tHead && table.tHead.rows.length ? table.tHead.rows[0].cells : null;
        if (!heads || !heads.length) {
            return null;
        }

        group = document.createElement("colgroup");
        for (var i = 0; i < heads.length; i++) {
            var col = document.createElement("col");
            // 先按现在的渲染宽度定一下，normalizeWidths 随后整体换算成百分比
            var width = Math.round(heads[i].getBoundingClientRect().width || 0);
            if (width > 0) {
                col.style.width = width + "px";
            }

            group.appendChild(col);
        }

        table.insertBefore(group, table.firstChild);
        return group;
    }

    function readPercentWidths(table) {
        var cols = table.querySelectorAll("colgroup > col");
        var widths = [];
        for (var i = 0; i < cols.length; i++) {
            widths.push(cols[i].style.width || "");
        }

        return widths;
    }

    function applyPercentWidths(table, widths) {
        if (!widths || !widths.length) {
            return false;
        }

        var cols = table.querySelectorAll("colgroup > col");
        if (cols.length !== widths.length) {
            return false;
        }

        for (var i = 0; i < cols.length; i++) {
            var raw = widths[i];
            if (typeof raw !== "string" || raw.indexOf("%") < 0) {
                return false;
            }
        }

        for (var j = 0; j < cols.length; j++) {
            cols[j].style.width = widths[j];
            cols[j].style.minWidth = "";
        }

        return true;
    }

    function loadSimpleWidths(key) {
        try {
            var raw = window.localStorage.getItem(key);
            return raw ? JSON.parse(raw) : null;
        } catch (error) {
            // 隐私模式 / 存了脏数据：当作没有记过，用默认列宽
            return null;
        }
    }

    function saveSimpleWidths(key, widths) {
        try {
            window.localStorage.setItem(key, JSON.stringify(widths));
        } catch (error) {
            // 配额满 / 隐私模式：记不住列宽而已，不应中断拖动
        }
    }

    // 给弹窗表格挂列宽手柄。幂等：重复调用只补缺失的手柄，不会把列宽再摊平一次。
    window.bcGrid.initResizable = function (table, storageKey) {
        if (!table || !table.tHead || !table.tHead.rows.length) {
            return;
        }

        if (!ensureColgroup(table)) {
            return;
        }

        var state = table.__bcGrid;
        if (!state) {
            // 没有 Blazor 回调：ref 留空，onUp 只负责落盘
            state = { ref: null, drag: null };
            table.__bcGrid = state;
        }

        lastState = state;

        // 打标：CSS 据此让「按 :nth-child 写死的列宽」让位给 <colgroup>（否则拖动没反应）
        table.classList.add("bc-col-resizable");

        var resize = table.__bcResize;
        if (!resize) {
            var key = storageKey || "bc:col-widths:table";
            resize = { key: key };
            table.__bcResize = resize;

            // 记过宽度就直接套（存的就是百分比）；没记过才按当前渲染宽度换算一次
            if (!applyPercentWidths(table, loadSimpleWidths(key))) {
                normalizeWidths(table, 0);
            }
        } else if (storageKey) {
            resize.key = storageKey;
        }

        var ths = table.tHead.rows[0].cells;
        for (var i = 0; i < ths.length; i++) {
            var th = ths[i];
            // 勾选列（垃圾站的 .bc-recycle-check、批量删除的 .bc-col-batch）不给手柄：
            // 宽窄没有意义，拖它还会被 MIN_WIDTH 顶一下
            if (th.classList.contains("bc-col-actions") ||
                th.classList.contains("bc-recycle-check") ||
                th.classList.contains("bc-col-batch") ||
                th.querySelector(".bc-col-resizer")) {
                continue;
            }

            (function (thElement, index) {
                var handle = document.createElement("span");
                handle.className = "bc-col-resizer";
                handle.title = "拖动调整列宽";
                handle.addEventListener("mousedown", function (event) {
                    startDrag(table, thElement, index, event);
                });
                thElement.appendChild(handle);
            })(th, i);
        }
    };

    var lastSyncTable = null;
    window.bcGrid.syncHeadHeight = function (table) {
        if (!table) {
            return;
        }

        lastSyncTable = table;
        syncHeadHeight(table);

        if (!window.__bcGridHeadHeightSyncBound) {
            window.__bcGridHeadHeightSyncBound = true;
            window.addEventListener("resize", function () {
                if (lastSyncTable) {
                    syncHeadHeight(lastSyncTable);
                }
            });
        }
    };
})();
