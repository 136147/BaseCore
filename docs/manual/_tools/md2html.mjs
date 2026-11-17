// 把 docs/manual/*.md 渲染成随 RCL 一起发布的静态 HTML。
//
// 为什么自己写：仓库不带 node_modules（不引 markdown-it 之类依赖），手册只需要一个很小的
// Markdown 子集（标题 / 段落 / 列表 / 表格 / 图片 / 代码 / 引用块），自己实现 200 行可控。
//
// 用法：node docs/manual/_tools/md2html.mjs
//   输入  docs/manual/平台操作手册.md、docs/manual/租户操作手册.md
//   输出  BaseCore.Admin/wwwroot/manual/platform.html、tenant.html
//   图片  md 里写 `../../BaseCore.Admin/wwwroot/manual/img/x.png`（GitHub 上能直接看），
//         渲染成 html 时改写成 `img/x.png`（与 html 同目录）。
//
// 发布注意（踩过）：生产/演示环境的静态资源走 MapStaticAssets，`*.staticwebassets.endpoints.json`
// 在 **publish 时**就把每个资源钉成了「预压缩的 .br/.gz 文件 + Content-Length + ETag + Last-Modified」。
// 所以重新生成 html 后**只覆盖 wwwroot 里的 html 是不生效的**：浏览器 Accept-Encoding 带 br/gzip，
// 服务端照旧返回 publish 时那份 .br/.gz，页面看上去「一个字都没变」。正确姿势是
// `dotnet publish BaseCore` 后整份同步到 Test/demo 并重启（重启才会重新加载 manifest）。
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(HERE, '../../..');
const SRC = path.join(ROOT, 'docs/manual');
const OUT = path.join(ROOT, 'BaseCore.Admin/wwwroot/manual');
const IMG_MD_PREFIX = '../../BaseCore.Admin/wwwroot/manual/img/';

const DOCS = [
  { file: '平台操作手册.md', out: 'platform.html', other: { file: '租户操作手册.md', name: '租户操作手册' } },
  { file: '租户操作手册.md', out: 'tenant.html', other: { file: '平台操作手册.md', name: '平台操作手册' } },
];

const esc = (s) =>
  s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

/**
 * 读图片像素尺寸，渲染时写成 width/height 属性。
 *
 * 为什么必须写：截图是 `loading="lazy"`，没有固有尺寸时浏览器按高度 0 排版，跳锚点 /
 * 首屏之后再加载截图会把下面整段内容顶下去（一张 1440×900 铺到 820px 宽就是 ~512px，
 * 手册里前后有七八张）——表现就是「点目录跳过去，标题被滚过去了」。有了 width/height，
 * CSS 的 `height:auto` 会按比例先占好位，懒加载也不会抖。
 */
const imgSizeCache = new Map();
function imageSize(file) {
  if (imgSizeCache.has(file)) return imgSizeCache.get(file);
  let size = null;
  try {
    const fd = fs.openSync(file, 'r');
    const buf = Buffer.alloc(Math.min(fs.fstatSync(fd).size, 256 * 1024));
    fs.readSync(fd, buf, 0, buf.length, 0);
    fs.closeSync(fd);
    if (buf.toString('latin1', 1, 4) === 'PNG') {
      size = { w: buf.readUInt32BE(16), h: buf.readUInt32BE(20) };
    } else if (buf[0] === 0xff && buf[1] === 0xd8) {
      // JPEG：跳到 SOFn 段读高宽
      let i = 2;
      while (i + 9 < buf.length) {
        if (buf[i] !== 0xff) { i++; continue; }
        const marker = buf[i + 1];
        const len = buf.readUInt16BE(i + 2);
        if (marker >= 0xc0 && marker <= 0xcf && ![0xc4, 0xc8, 0xcc].includes(marker)) {
          size = { w: buf.readUInt16BE(i + 7), h: buf.readUInt16BE(i + 5) };
          break;
        }
        i += 2 + len;
      }
    }
  } catch {
    size = null;
  }
  imgSizeCache.set(file, size);
  return size;
}

/** 行内格式：`code` → **粗体** → [文字](链接) → ![替代文字](图片)。 */
function inline(text) {
  const codes = [];
  let s = text.replace(/`([^`]+)`/g, (_, code) => {
    codes.push(code);
    return `\u0000${codes.length - 1}\u0000`;
  });
  s = esc(s);
  s = s.replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>');
  s = s.replace(/!\[([^\]]*)\]\(([^)\s]+)\)/g, (_, alt, src) => {
    const href = src.startsWith(IMG_MD_PREFIX) ? 'img/' + src.slice(IMG_MD_PREFIX.length) : src;
    // 生成物在 OUT 下，md 里的相对路径按 SRC 解析，两处都试一遍
    const size = imageSize(path.join(OUT, href)) || imageSize(path.join(SRC, src));
    const dims = size ? ` width="${size.w}" height="${size.h}"` : '';
    return `<img src="${href}" alt="${alt}"${dims} loading="lazy" decoding="async" /><span class="shot-cap">${alt}</span>`;
  });
  s = s.replace(/\[([^\]]+)\]\(([^)\s]+)\)/g, '<a href="$2">$1</a>');
  s = s.replace(/\u0000(\d+)\u0000/g, (_, i) => `<code>${esc(codes[Number(i)])}</code>`);
  return s;
}

function slugify(text, used) {
  const base = text
    .replace(/`/g, '')
    .replace(/[^\p{Script=Han}\p{L}\p{N}]+/gu, '-')
    .replace(/^-+|-+$/g, '')
    .toLowerCase() || 'sec';
  let id = 's-' + base;
  let n = 2;
  while (used.has(id)) id = 's-' + base + '-' + n++;
  used.add(id);
  return id;
}

function renderMarkdown(md) {
  const lines = md.replace(/\r\n/g, '\n').split('\n');
  const toc = [];
  const used = new Set();
  const body = [];
  let i = 0;

  const flushParagraph = (buf) => {
    if (buf.length) body.push(`<p>${inline(buf.join(' '))}</p>`);
    buf.length = 0;
  };
  const para = [];

  while (i < lines.length) {
    const raw = lines[i];
    const line = raw.replace(/\s+$/, '');

    // 代码块
    if (/^```/.test(line)) {
      flushParagraph(para);
      const lang = line.slice(3).trim();
      const code = [];
      i++;
      while (i < lines.length && !/^```/.test(lines[i])) code.push(lines[i++]);
      i++;
      body.push(
        `<pre><code${lang ? ` data-lang="${esc(lang)}"` : ''}>${esc(code.join('\n'))}</code></pre>`
      );
      continue;
    }

    // 标题
    const h = /^(#{1,4})\s+(.*)$/.exec(line);
    if (h) {
      flushParagraph(para);
      const level = h[1].length;
      const text = h[2].trim();
      const id = level === 1 ? 'top' : slugify(text, used);
      body.push(`<h${level} id="${id}">${inline(text)}</h${level}>`);
      if (level === 2 || level === 3) toc.push({ level, id, text: text.replace(/`/g, '') });
      i++;
      continue;
    }

    // 分隔线
    if (/^---+$/.test(line)) {
      flushParagraph(para);
      body.push('<hr />');
      i++;
      continue;
    }

    // 表格：表头 + |---| 分隔
    if (/^\|/.test(line) && /^\|[\s:|-]+$/.test((lines[i + 1] ?? '').trim())) {
      flushParagraph(para);
      const cells = (row) =>
        row.replace(/^\||\|$/g, '').split('|').map((c) => c.trim());
      const head = cells(line);
      i += 2;
      const rows = [];
      while (i < lines.length && /^\|/.test(lines[i])) rows.push(cells(lines[i++]));
      body.push(
        '<div class="table-wrap"><table><thead><tr>' +
          head.map((c) => `<th>${inline(c)}</th>`).join('') +
          '</tr></thead><tbody>' +
          rows.map((r) => '<tr>' + r.map((c) => `<td>${inline(c)}</td>`).join('') + '</tr>').join('') +
          '</tbody></table></div>'
      );
      continue;
    }

    // 引用块（提示 / 注意）
    if (/^>\s?/.test(line)) {
      flushParagraph(para);
      const buf = [];
      while (i < lines.length && /^>\s?/.test(lines[i])) buf.push(lines[i++].replace(/^>\s?/, ''));
      body.push(`<div class="note">${inline(buf.join(' '))}</div>`);
      continue;
    }

    // 列表（- / 1.，允许一层缩进）
    if (/^\s*(?:[-*]|\d+\.)\s+/.test(line)) {
      flushParagraph(para);
      const ordered = /^\s*\d+\./.test(line);
      const items = [];
      while (i < lines.length && (/^\s*(?:[-*]|\d+\.)\s+/.test(lines[i]) || /^\s{2,}\S/.test(lines[i]))) {
        const row = lines[i];
        const m = /^(\s*)(?:[-*]|\d+\.)\s+(.*)$/.exec(row);
        if (m) {
          const indent = m[1].length >= 2 ? ' class="sub"' : '';
          items.push(`<li${indent}>${inline(m[2])}</li>`);
        } else if (items.length) {
          // 续行：接在上一项后面
          items[items.length - 1] = items[items.length - 1].replace(/<\/li>$/, ' ' + inline(row.trim()) + '</li>');
        }
        i++;
      }
      body.push(`<${ordered ? 'ol' : 'ul'}>${items.join('')}</${ordered ? 'ol' : 'ul'}>`);
      continue;
    }

    // 空行：段落结束
    if (!line) {
      flushParagraph(para);
      i++;
      continue;
    }

    para.push(line);
    i++;
  }
  flushParagraph(para);
  return { body: body.join('\n'), toc };
}

const PAGE = (doc, { body, toc }) => `<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>${esc(doc.title)} · BaseCore</title>
<style>
:root {
  --ink: #1f2937; --ink-2: #4b5563; --muted: #6b7280;
  --line: #e5e7eb; --soft: #f8fafc; --brand: #2563eb; --warn: #b45309;
  /* 吸顶页头的高度：目录跳转要给锚点留出这段，否则标题正好被页头盖住 */
  --head-h: 3.4rem;
}
* { box-sizing: border-box; }
html, body { margin: 0; padding: 0; }
/* 目录 / 外链跳锚点时把标题停在页头下方，而不是贴到视口顶端被 sticky 页头遮住 */
html { scroll-padding-top: calc(var(--head-h) + .8rem); }
body {
  font: 15px/1.75 -apple-system, "Segoe UI", "Microsoft YaHei", sans-serif;
  color: var(--ink); background: #fff;
}
a { color: var(--brand); text-decoration: none; }
a:hover { text-decoration: underline; }
code { background: var(--soft); border: 1px solid var(--line); border-radius: 4px; padding: 0 .25em; font-size: .92em; }
pre { background: var(--soft); border: 1px solid var(--line); border-radius: 8px; padding: .75rem 1rem; overflow: auto; }
pre code { border: 0; background: none; padding: 0; }
header.bc-doc-head {
  position: sticky; top: 0; z-index: 10; background: rgba(255,255,255,.96);
  border-bottom: 1px solid var(--line); backdrop-filter: blur(6px);
}
.bc-doc-head-inner {
  max-width: 1180px; margin: 0 auto; padding: .6rem 1.25rem;
  display: flex; align-items: center; gap: .75rem;
}
.bc-doc-brand { font-weight: 700; font-size: 1rem; color: var(--ink); }
.bc-doc-brand small { font-weight: 400; color: var(--muted); margin-left: .5rem; font-size: .8rem; }
.bc-doc-nav { margin-left: auto; display: flex; gap: .5rem; flex-wrap: wrap; }
.bc-doc-nav a, .bc-doc-nav span {
  padding: .25rem .7rem; border: 1px solid var(--line); border-radius: 999px;
  font-size: .82rem; color: var(--ink-2); background: #fff;
}
.bc-doc-nav span { background: var(--brand); border-color: var(--brand); color: #fff; }
.bc-doc-wrap { max-width: 1180px; margin: 0 auto; padding: 1.5rem 1.25rem 4rem; display: flex; gap: 2rem; }
nav.bc-toc {
  position: sticky; top: calc(var(--head-h) + .8rem); align-self: flex-start; width: 250px; flex: 0 0 250px;
  max-height: calc(100vh - 6rem); overflow: auto; font-size: .86rem;
  border-left: 2px solid var(--line); padding-left: .9rem;
}
nav.bc-toc b { display: block; color: var(--muted); font-weight: 600; margin-bottom: .5rem; }
nav.bc-toc a { display: block; color: var(--ink-2); padding: .12rem 0; }
nav.bc-toc a.lv3 { padding-left: .9rem; color: var(--muted); font-size: .82rem; }
article { flex: 1 1 auto; min-width: 0; max-width: 820px; }
article h1 { font-size: 1.7rem; margin: 0 0 .25rem; }
article h2 { font-size: 1.22rem; margin: 2.2rem 0 .7rem; padding-bottom: .35rem; border-bottom: 1px solid var(--line); }
article h3 { font-size: 1.02rem; margin: 1.5rem 0 .5rem; }
article h4 { font-size: .95rem; margin: 1.1rem 0 .4rem; color: var(--ink-2); }
article ul, article ol { padding-left: 1.4rem; }
article li { margin: .2rem 0; }
article li.sub { list-style: circle; margin-left: .6rem; color: var(--ink-2); }
.img, article img {
  display: block; max-width: 100%; height: auto; margin: .6rem 0 .2rem;
  border: 1px solid var(--line); border-radius: 8px;
}
.shot-cap { display: block; color: var(--muted); font-size: .8rem; margin-bottom: 1rem; }
.note {
  margin: .9rem 0; padding: .7rem .9rem; background: #fffbeb;
  border: 1px solid #fde68a; border-left: 4px solid #f59e0b; border-radius: 6px;
  color: #7c2d12; font-size: .92rem;
}
.table-wrap { overflow: auto; margin: .8rem 0; }
table { border-collapse: collapse; width: 100%; font-size: .9rem; }
th, td { border: 1px solid var(--line); padding: .4rem .6rem; text-align: left; vertical-align: top; }
th { background: var(--soft); font-weight: 600; }
hr { border: 0; border-top: 1px solid var(--line); margin: 1.6rem 0; }
.bc-doc-foot { max-width: 1180px; margin: 0 auto; padding: 0 1.25rem 2rem; color: var(--muted); font-size: .8rem; }
@media (max-width: 960px) {
  :root { --head-h: 6rem; } /* 页头按钮换行成两排，吸顶高度变高 */
  nav.bc-toc { display: none; }
  .bc-doc-wrap { display: block; padding: .9rem .9rem 3rem; }
  article { max-width: none; }
}
@media (max-width: 560px) {
  :root { --head-h: 8.6rem; } /* 手机宽度下按钮三排 */
}
@media print {
  header.bc-doc-head, nav.bc-toc { display: none; }
  .bc-doc-wrap { display: block; padding: 0; max-width: none; }
  article { max-width: none; }
  article img { page-break-inside: avoid; }
}
</style>
</head>
<body>
<header class="bc-doc-head">
  <div class="bc-doc-head-inner">
    <span class="bc-doc-brand">BaseCore<small>操作手册</small></span>
    <div class="bc-doc-nav">
      <span>${esc(doc.navName)}</span>
      <a href="${doc.other.out}">${esc(doc.other.navName)}</a>
      <a href="javascript:window.print()">打印 / 另存 PDF</a>
    </div>
  </div>
</header>
<div class="bc-doc-wrap">
  <nav class="bc-toc">
    <b>目录</b>
    ${toc
      .map((t) => `<a class="lv${t.level}" href="#${t.id}">${esc(t.text)}</a>`)
      .join('\n    ')}
  </nav>
  <article>
    <p style="color:var(--muted);font-size:.86rem;margin:0 0 1rem;">
      对应版本：BaseCore 1.0.0.11（.NET 10）· 演示环境 http://127.0.0.1:5199 · 顶栏铃铛左侧的问号随时可以回到本手册。
    </p>
${body}
  </article>
</div>
<div class="bc-doc-foot">BaseCore 操作手册 · 本文档由 <code>docs/manual/_tools/md2html.mjs</code> 从同名 Markdown 生成，请改 md 后重新生成。</div>
</body>
</html>
`;

fs.mkdirSync(OUT, { recursive: true });
for (const doc of DOCS) {
  const srcFile = path.join(SRC, doc.file);
  const md = fs.readFileSync(srcFile, 'utf8');
  const meta = {
    title: doc.file.replace(/\.md$/, ''),
    navName: doc.file.replace(/\.md$/, ''),
    other: { out: DOCS.find((d) => d.file === doc.other.file).out, navName: doc.other.name },
  };
  const html = PAGE(meta, renderMarkdown(md));
  const outFile = path.join(OUT, doc.out);
  fs.writeFileSync(outFile, html, 'utf8');
  console.log('generated', path.relative(ROOT, outFile), html.length, 'chars');
}
