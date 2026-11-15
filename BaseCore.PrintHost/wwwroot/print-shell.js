/*!
 * print-shell.js — PrintHost 外壳（页头）的公共交互
 * ---------------------------------------------------------------------------
 * 页头由 PrintLayout.razor 渲染，/print 与 /design 两个页面共用；页面自己的控制器脚本
 * （print-page.js / designer.js）只该管自己页面上的东西。
 *
 * 历史 bug：以前「退出登录」的点击只绑在 print-page.js 里，于是从后台进到 /design 之后，
 * 那一颗按钮完全没有监听器，点了没反应。凡是「外壳上有、两个页面都要能用」的交互都放这里，
 * 页面脚本不要重复绑。
 */
(function () {
    'use strict';

    /**
     * 页头身份文案（/print 与 /design 共用，口径只能有一份）：
     *   租户身份 → 租户管理员 · DEFAULT
     *   平台身份 → 平台管理员 · 数据租户 DEFAULT（没有工作租户时是「平台管理员 · 全部租户」）     */
    function formatIdentity(info) {
        info = info || {};
        // 平台身份的 userName 往往就是「平台管理员」，tenantId 是 PLATFORM：别再拼一遍角色名，
        // 否则会显示成「平台管理员 · PLATFORM · 平台管理员 · 全部租户」。
        if (info.crossTenant) {
            var platformText = info.userName || '平台管理员';
            if (info.tenantId && info.tenantId !== 'PLATFORM') {
                platformText += ' · ' + info.tenantId;
            }
            platformText += info.workTenant && info.workTenant !== 'PLATFORM'
                ? ' · 数据租户 ' + info.workTenant
                : ' · 全部租户';
            return platformText;
        }

        return (info.userName || '当前用户') + (info.tenantId ? ' · ' + info.tenantId : '');
    }

    function renderIdentity(info) {
        var node = document.getElementById('printUserText');
        if (node) {
            node.textContent = formatIdentity(info);
        }
        bindTenantPicker(info);
    }

    /**
     * 平台身份专用的「数据租户」下拉。
     * 为什么要有它：平台令牌的租户是 PLATFORM，模板按租户隔离，不指定数据租户时新增的模板会记到
     * PLATFORM 名下 —— 任何租户的列表里都看不到，等于写丢。租户身份的租户就是自己，下拉隐藏。
     * 选中的值由服务端写到 bc_printhost_tenant Cookie，之后每个代理接口都带 X-Print-Tenant。
     */
    function bindTenantPicker(info) {
        var select = document.getElementById('printTenantSelect');
        if (!select) {
            return;
        }

        info = info || {};
        if (!info.crossTenant) {
            select.hidden = true;
            return;
        }

        select.hidden = false;
        var workTenant = info.workTenant && info.workTenant !== 'PLATFORM' ? info.workTenant : '';
        if (select.getAttribute('data-bc-loaded') !== '1') {
            select.setAttribute('data-bc-loaded', '1');
            fetch('/api/print/tenants', { credentials: 'same-origin', headers: { Accept: 'application/json' } })
                .then(function (response) {
                    if (!response.ok) {
                        throw new Error(response.status === 401 ? '未登录' : '数据租户列表读取失败');
                    }
                    return response.json();
                })
                .then(function (data) {
                    var items = (data && data.items) || [];
                    var html = '<option value="">全部租户（只读浏览）</option>';
                    items.forEach(function (item) {
                        var code = escapeHtml(item.code);
                        var name = item.name ? escapeHtml(item.name) + ' · ' : '';
                        html += '<option value="' + code + '">' + name + code + '</option>';
                    });
                    select.innerHTML = html;
                    select.value = workTenant;
                })
                .catch(function () {
                    // 拿不到候选就保持「全部租户」，新增时服务端会给出明确提示
                    select.setAttribute('data-bc-loaded', '0');
                });
        }

        if (select.getAttribute('data-bc-bound') !== '1') {
            select.setAttribute('data-bc-bound', '1');
            select.addEventListener('change', function () { switchWorkTenant(select.value); });
        }
    }

    function escapeHtml(text) {
        return String(text == null ? '' : text).replace(/[&<>"']/g, function (ch) {
            return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[ch];
        });
    }

    function switchWorkTenant(tenantId) {
        var select = document.getElementById('printTenantSelect');
        if (select) {
            select.disabled = true;
        }

        fetch('/api/print/work-tenant', {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' },
            body: JSON.stringify({ tenantId: tenantId || '' })
        }).then(function (response) {
            return response.json().catch(function () { return {}; });
        }).then(function (data) {
            if (!data || data.ok === false) {
                throw new Error((data && data.message) || '切换数据租户失败');
            }
            window.location.reload();
        }).catch(function (error) {
            if (select) {
                select.disabled = false;
            }
            window.alert(error && error.message ? error.message : '切换数据租户失败');
        });
    }

    function failIdentity(message) {
        var node = document.getElementById('printUserText');
        if (node) {
            node.textContent = message || '—';
        }
    }

    var identityPromise = null;
    /** 设计器页没有自己的身份读取逻辑：外壳负责拉一次 /api/print/info，/print 页会复用它。 */
    function loadIdentity() {
        if (identityPromise) {
            return identityPromise;
        }

        identityPromise = fetch('/api/print/info', {
            credentials: 'same-origin',
            headers: { 'Accept': 'application/json' }
        }).then(function (response) {
            if (!response.ok) {
                throw new Error(response.status === 401 ? '未登录' : '身份读取失败');
            }
            return response.json();
        }).then(function (info) {
            renderIdentity(info);
            return info;
        }).catch(function (error) {
            failIdentity(error && error.message ? error.message : '—');
            throw error;
        });

        return identityPromise;
    }

    /**
     * 退出登录（页头右上角那颗，/print 与 /design 共用）。
     * 必须放在外壳里：以前只绑在 print-page.js，进到 /design 后按钮完全没有监听器，点了没反应。
     * 退出不是「停在本服务的登录页」：登录入口是统一的 BaseCore 后台，退出也只能退在那边——
     * 服务端 /api/logout 清完本服务会话后会回一个 redirect（后台的 GET /admin/logout?app=printhost），
     * 浏览器跟过去才能把后台 Cookie 与界面会话一起退掉，再停在统一登录页；
     * 只清本服务 Cookie 的话，后台会话还在，登录页的「应用编码直进」会立刻把人签回来。
     */
    /**
     * 页面内确认弹窗（替代 window.confirm）。
     * 嵌入后台 iframe 时 sandbox 只给了 allow-scripts/allow-same-origin/allow-forms/…，没有 allow-modals，
     * 浏览器会静默忽略 window.confirm/prompt 并直接返回 false——表现就是「点按钮一点反应都没有」。
     * 遮罩与按钮在 PrintLayout.razor（#printConfirmMask / #printConfirmOk / #printConfirmCancel）。
     */
    var confirmResolve = null;

    function closeConfirm(result) {
        var mask = document.getElementById('printConfirmMask');
        if (mask) {
            mask.className = 'bc-modal-mask';
        }
        var resolve = confirmResolve;
        confirmResolve = null;
        if (resolve) {
            resolve(!!result);
        }
    }

    function confirmDialog(text, okText, title) {
        var mask = document.getElementById('printConfirmMask');
        if (!mask) {
            // 页面里没有弹窗（例如早期的 login.html）：退回原生 confirm，至少不会静默失败
            return Promise.resolve(window.confirm(text || '确定继续吗？'));
        }
        var titleNode = document.getElementById('printConfirmTitle');
        var textNode = document.getElementById('printConfirmText');
        var okButton = document.getElementById('printConfirmOk');
        if (titleNode && title) {
            titleNode.textContent = title;
        }
        if (textNode) {
            textNode.textContent = text || '';
        }
        if (okButton) {
            okButton.textContent = okText || '确定';
        }
        // 连点两次时先把上一轮以「取消」收尾，避免 Promise 挂着
        if (confirmResolve) {
            var previous = confirmResolve;
            confirmResolve = null;
            previous(false);
        }
        mask.className = 'bc-modal-mask show';
        if (okButton) {
            okButton.focus();
        }
        return new Promise(function (resolve) {
            confirmResolve = resolve;
        });
    }

    function bindConfirm() {
        var okButton = document.getElementById('printConfirmOk');
        var cancelButton = document.getElementById('printConfirmCancel');
        var mask = document.getElementById('printConfirmMask');
        if (!mask || mask.getAttribute('data-bc-bound') === '1') {
            return;
        }

        mask.setAttribute('data-bc-bound', '1');
        if (okButton) {
            okButton.addEventListener('click', function () { closeConfirm(true); });
        }
        if (cancelButton) {
            cancelButton.addEventListener('click', function () { closeConfirm(false); });
        }
        // 点遮罩空白 = 取消；Esc 也按取消（这里只有一颗「要不要退出」，误触代价是留在原页）
        mask.addEventListener('click', function (event) {
            if (event.target === mask) {
                closeConfirm(false);
            }
        });
        document.addEventListener('keydown', function (event) {
            if (event.key === 'Escape' && mask.className.indexOf('show') >= 0) {
                event.preventDefault();
                closeConfirm(false);
            }
        });
    }

    function bindLogout() {
        var button = document.getElementById('printLogoutBtn');
        if (!button || button.getAttribute('data-bc-bound') === '1') {
            return;
        }

        button.setAttribute('data-bc-bound', '1');
        button.addEventListener('click', async function () {
            // 退出会连带退掉 BaseCore 统一会话（跟到 /admin/logout），所以先问一句
            var agreed = await confirmDialog('退出后需要重新登录（会停在统一登录页），确定退出吗？', '确定退出', '退出登录');
            if (!agreed) {
                return;
            }
            button.disabled = true;
            var target = '/login?local=1';
            try {
                var response = await fetch('/api/logout', { method: 'POST', credentials: 'same-origin' });
                var data = await response.json().catch(function () { return {}; });
                if (data && data.redirect) {
                    target = data.redirect;
                }
            } catch (error) {
                // 清本地会话失败也照样跳走，至少不把用户困在当前页
            }
            window.location.href = target;
        });
    }

    window.bcPrintShell = {
        formatIdentity: formatIdentity,
        renderIdentity: renderIdentity,
        loadIdentity: loadIdentity,
        confirm: confirmDialog,
        bindLogout: bindLogout
    };

    function initIdentity() {
        var node = document.getElementById('printUserText');
        // /print 页的 print-page.js 自己会读 info（要轮询间隔等），别多发一次请求；
        // 这里只补「还没人填」的页面（/design），否则设计器页头永远停在占位符「—」。
        if (node && (node.textContent || '').trim() === '—') {
            loadIdentity().catch(function () { /* 未登录时保持占位符，登录页会给提示 */ });
        }
        bindConfirm();
        bindLogout();
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initIdentity);
    } else {
        initIdentity();
    }
})();
