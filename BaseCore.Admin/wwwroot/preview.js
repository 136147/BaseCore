/*
 * 文件预览页（/admin/file/preview/{id}）的浏览器端渲染。
 *
 * 干什么：Word(.docx) 用 docx-preview、Excel(.xlsx/.xls) 用 SheetJS、PPT(.pptx) 用 pptx-preview
 * 在页面里直接画出来，不依赖 Office 服务器端转码（本机没装 LibreOffice，也没法连外网 Office Online，
 * 因为文件是私有的，第三方在线查看器根本拿不到同源 Cookie 里的身份）。
 *
 * 两个刻意的设计，改之前先看这里：
 * 1) 三个库加起来约 2.4MB，页面加载时一个都不请求，只在真的打开 Word/Excel/PPT 时才按需注入 <script>
 *    （loadScript 去重），别的后台页面不为这个功能付流量。
 * 2) 取字节一律走同源代理 /admin/api/file/content（见 FilePreview.razor 头部注释）：
 *    私有文件直连 /api/** 只认 Bearer 令牌，浏览器里带的是 Cookie，必然 401。
 *
 * 对外只暴露 window.bcFilePreview.show(kind, element, url)，返回 { ok, error }，由 Blazor 决定怎么提示。
 */
(function () {
  'use strict';

  if (window.bcFilePreview) {
    return;
  }

  // 静态资源前缀：Razor 类库的 wwwroot 挂在 _content/BaseCore.Admin/ 下；
  // 预览页在 /admin/file/preview/{id}，必须按 <base href="/"> 解析成绝对路径，不能用相对路径。
  var LIB = new URL('_content/BaseCore.Admin/lib/', document.baseURI).href;

  var loaded = Object.create(null);
  var pending = Object.create(null);

  function lib(name) {
    return LIB + name;
  }

  // 按需注入脚本，同一个脚本只注入一次；失败不缓存，下次还会重试。
  function loadScript(src) {
    if (loaded[src]) {
      return Promise.resolve();
    }
    if (pending[src]) {
      return pending[src];
    }
    pending[src] = new Promise(function (resolve, reject) {
      var el = document.createElement('script');
      el.src = src;
      el.async = true;
      el.onload = function () {
        loaded[src] = true;
        delete pending[src];
        resolve();
      };
      el.onerror = function () {
        delete pending[src];
        reject(new Error('预览组件加载失败：' + src));
      };
      document.head.appendChild(el);
    });
    return pending[src];
  }

  function fetchBytes(url) {
    return fetch(url, { credentials: 'same-origin' }).then(function (res) {
      if (!res.ok) {
        throw new Error('读取文件内容失败（HTTP ' + res.status + '）');
      }
      return res.arrayBuffer();
    });
  }

  function clear(el) {
    while (el.firstChild) {
      el.removeChild(el.firstChild);
    }
  }

  // ---------------- Word（docx-preview） ----------------
  function renderWord(el, url) {
    // 必须「先 jszip、后 docx-preview」串行加载：docx-preview 的 UMD 包装器在加载那一刻就把
    // 全局 JSZip 作为参数取走（t((e=globalThis).docx={}, e.JSZip)），并行加载会拿到 undefined，
    // 表现为渲染时报「Cannot read properties of undefined (reading 'loadAsync')」。
    return loadScript(lib('jszip.min.js'))
      .then(function () {
        return loadScript(lib('docx-preview.min.js'));
      })
      .then(function () {
        var docx = window.docx;
        if (!docx || typeof docx.renderAsync !== 'function') {
          throw new Error('Word 渲染组件未就绪');
        }
        return fetchBytes(url).then(function (buf) {
          clear(el);
          var host = document.createElement('div');
          host.className = 'bc-office-host';
          el.appendChild(host);
          return docx
            .renderAsync(buf, host, null, {
              className: 'bc-docx-page',
              inWrapper: true,
              // 忽略文档自带的页宽（A4 = 21cm ≈ 794px），按舞台宽度铺满，窄屏下不会横向滚动。
              ignoreWidth: true,
              ignoreHeight: false,
              breakPages: true,
              renderHeaders: true,
              renderFooters: true,
              useBase64URL: true,
            })
            .then(function () {
              el.setAttribute('data-preview-ready', 'word');
              return host.textContent.trim().length;
            });
        });
      });
  }

  // ---------------- Excel（SheetJS） ----------------
  function renderExcel(el, url) {
    return loadScript(lib('xlsx.full.min.js')).then(function () {
      var XLSX = window.XLSX;
      if (!XLSX || !XLSX.utils || typeof XLSX.utils.sheet_to_html !== 'function') {
        throw new Error('表格渲染组件未就绪');
      }
      return fetchBytes(url).then(function (buf) {
        var wb = XLSX.read(new Uint8Array(buf), { type: 'array' });
        if (!wb || !wb.SheetNames || wb.SheetNames.length === 0) {
          throw new Error('这个表格里没有工作表');
        }

        clear(el);
        var wrap = document.createElement('div');
        wrap.className = 'bc-xlsx';
        var tabs = document.createElement('div');
        tabs.className = 'bc-xlsx-tabs';
        var body = document.createElement('div');
        body.className = 'bc-xlsx-body';
        wrap.appendChild(tabs);
        wrap.appendChild(body);
        el.appendChild(wrap);

        var showSheet = function (index) {
          var html = XLSX.utils.sheet_to_html(wb.Sheets[wb.SheetNames[index]], { editable: false });
          // sheet_to_html 会带一层 <html><body> 外壳，只要里面的 <table>
          var match = /<table[\s\S]*?<\/table>/i.exec(html);
          body.innerHTML = match ? match[0] : html;
          var table = body.querySelector('table');
          if (table) {
            table.className = 'bc-xlsx-table';
          }
          var buttons = tabs.children;
          for (var i = 0; i < buttons.length; i++) {
            buttons[i].classList.toggle('active', i === index);
          }
          body.scrollTop = 0;
          body.scrollLeft = 0;
        };

        wb.SheetNames.forEach(function (name, index) {
          var button = document.createElement('button');
          button.type = 'button';
          button.className = 'bc-xlsx-tab';
          button.textContent = name || 'Sheet' + (index + 1);
          button.addEventListener('click', function () {
            showSheet(index);
          });
          tabs.appendChild(button);
        });

        showSheet(0);
        el.setAttribute('data-preview-ready', 'excel');
        return wb.SheetNames.length;
      });
    });
  }

  // ---------------- PPT（pptx-preview） ----------------
  // 这个库会给容器写死 `width/height` 并加 `overflow-y:auto`。一旦给了 height，
  // 容器内部就自己出现纵向滚动条，可用宽度少掉 ~15px，而幻灯片仍按传入的 width 渲染，
  // 于是容器内部又多出一条横向滚动条（截图里那条灰条就是库自己的滚动条）。
  // 所以这里只传 width，不传 height：库跟着内容高度自然撑开，纵向滚动交给外层舞台
  // （.bc-office-stage 已经 overflow:auto 且用 scrollbar-gutter 预留了滚动条宽度）。
  function fitSlide(el) {
    var width = Math.max(320, el.clientWidth - 8);
    var scale = width / 960;
    if (!isFinite(scale) || scale <= 0) {
      scale = 1;
    }
    scale = Math.min(scale, 1.4);
    return { width: Math.round(960 * scale) };
  }

  function renderPpt(el, url, bytes) {
    return loadScript(lib('pptx-preview.umd.js')).then(function () {
      var pptx = window.pptxPreview;
      if (!pptx || typeof pptx.init !== 'function') {
        throw new Error('PPT 渲染组件未就绪');
      }
      var getBytes = bytes ? Promise.resolve(bytes) : fetchBytes(url);
      return getBytes.then(function (buf) {
        clear(el);
        var host = document.createElement('div');
        host.className = 'bc-office-host';
        el.appendChild(host);
        var size = fitSlide(el);
        host.style.width = size.width + 'px';
        host.style.margin = '0 auto';
        var viewer = pptx.init(host, { width: size.width });
        return Promise.resolve(viewer.preview(buf.slice(0))).then(function () {
          el.setAttribute('data-preview-ready', 'ppt');
          renderPpt.resizable = { el: el, url: url, buf: buf };
          return host.querySelectorAll('canvas, img, .slide').length;
        });
      });
    });
  }

  // 舞台变宽/变窄时重排幻灯片（窗口缩放、信息栏换行都会触发），防抖后用缓存字节重渲染。
  var resizeTimer = null;
  window.addEventListener('resize', function () {
    if (resizeTimer) {
      clearTimeout(resizeTimer);
    }
    resizeTimer = setTimeout(function () {
      var state = renderPpt.resizable;
      if (state && document.body.contains(state.el)) {
        renderPpt(state.el, state.url, state.buf).catch(function () {
          /* 重排失败就保持现状，不打断已有画面 */
        });
      }
    }, 250);
  });

  window.bcFilePreview = {
    /**
     * 把文件渲染到指定舞台元素里。
     * @param {string} kind  word / excel / ppt
     * @param {Element} el   舞台元素（Blazor 的 ElementReference）
     * @param {string} url   同源代理地址 /admin/api/file/content?id=...
     * @returns {Promise<{ok:boolean, error:(string|null), detail:(string|null)}>}
     */
    show: function (kind, el, url) {
      if (!el) {
        return Promise.resolve({ ok: false, error: '预览区域不存在', detail: null });
      }
      var run;
      if (kind === 'word') {
        run = renderWord(el, url);
      } else if (kind === 'excel') {
        run = renderExcel(el, url);
      } else if (kind === 'ppt') {
        run = renderPpt(el, url, null);
      } else {
        return Promise.resolve({ ok: false, error: '不支持的预览类型：' + kind, detail: null });
      }

      return run.then(
        function (detail) {
          return { ok: true, error: null, detail: String(detail) };
        },
        function (err) {
          clear(el);
          var message = (err && err.message) || String(err);
          var note = document.createElement('div');
          note.className = 'bc-preview-failed';
          note.textContent = message;
          el.appendChild(note);
          return { ok: false, error: message, detail: null };
        }
      );
    },
  };
})();
