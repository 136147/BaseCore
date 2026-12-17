// 登录表单改为“页内提交”：密码或验证码错了，弹窗提示 + 换一张验证码，
// 不再整页刷新（整页刷新的后果是刚输入的账号、密码、验证码全被清空，用户得重来一遍）。
// 服务端按 X-Requested-With: fetch 判断，返回 JSON；没有 JS 或脚本没加载时，
// 表单仍然是普通 POST（服务端 302 回登录页），功能不会退化。
(function () {
    if (window.bcLoginSubmit) {
        return;
    }

    var hooked = false;
    var dialog = null;

    // 弹窗代替页面顶部的内联提示：登录页只有几行表单，内联提示容易被忽略，
    // 弹窗只有「确定」一条出口，用户一定能看到失败原因。
    function ensureDialog() {
        if (dialog && document.body.contains(dialog.mask)) {
            return dialog;
        }

        var mask = document.createElement('div');
        mask.className = 'bc-login-dialog-mask';
        mask.setAttribute('data-login-dialog', '');
        mask.hidden = true;
        mask.innerHTML = '<div class="bc-login-dialog" role="alertdialog" aria-modal="true">'
            + '<div class="bc-login-dialog-icon" aria-hidden="true">!</div>'
            + '<div class="bc-login-dialog-message"></div>'
            + '<button type="button" class="btn btn-primary w-100 bc-login-dialog-ok">确定</button>'
            + '</div>';
        document.body.appendChild(mask);

        var message = mask.querySelector('.bc-login-dialog-message');
        var ok = mask.querySelector('.bc-login-dialog-ok');

        function close() {
            mask.hidden = true;
        }

        ok.addEventListener('click', close);
        mask.addEventListener('click', function (event) {
            // 点遮罩空白处也能关掉；点弹窗本体不关
            if (event.target === mask) {
                close();
            }
        });
        document.addEventListener('keydown', function (event) {
            if (event.key === 'Escape' && !mask.hidden) {
                close();
            }
        });

        dialog = { mask: mask, message: message, ok: ok, close: close };
        return dialog;
    }

    function showError(message) {
        var d = ensureDialog();
        d.message.textContent = message || '登录失败。';
        d.mask.hidden = false;
        d.ok.focus();
    }

    // 服务端 ?error= 带回的错误先渲染在隐藏节点里，页面加载后统一用弹窗展示
    function showServerError() {
        var source = document.querySelector('[data-login-error-message]');
        if (!source) {
            return;
        }

        var message = (source.textContent || '').trim();
        source.textContent = '';
        if (message) {
            showError(message);
        }
    }

    // 只换验证码图片与隐藏的 captchaId，其他输入一律不动
    function refreshCaptcha() {
        var row = document.querySelector('.bc-captcha-row');
        if (row) {
            row.classList.add('is-busy');
            row.setAttribute('aria-busy', 'true');
        }

        return fetch('/admin/api/captcha', {
            method: 'GET',
            credentials: 'same-origin',
            headers: { 'X-Requested-With': 'fetch' }
        }).then(function (response) {
            return response.ok ? response.json() : null;
        }).then(function (data) {
            if (!data || !data.captchaId) {
                return;
            }

            var image = document.querySelector('[data-captcha-image]');
            if (image) {
                image.src = data.image;
            }

            var hidden = document.querySelector('input[name="captchaId"]');
            if (hidden) {
                hidden.value = data.captchaId;
            }

            var input = document.querySelector('[data-captcha-input]');
            if (input) {
                input.value = '';
                input.focus();
            }
        }).catch(function () {
            // 换图失败不影响用户继续输入：服务端会给出“验证码已过期”的提示
        }).then(function () {
            if (row) {
                row.classList.remove('is-busy');
                row.removeAttribute('aria-busy');
            }
        });
    }

    // 登录提交等待态：整张表单盖一层“正在登录…”遮罩，按钮文案切“登录中…”并禁用可见输入。
    // 表单数据必须在禁用前先 FormData(form) 取好，否则被禁用的控件不会进 FormData（隐藏域也要保留）。
    function setSubmitting(form, on) {
        var mask = form.querySelector('[data-login-mask="submit"]');
        if (on) {
            if (!mask) {
                mask = document.createElement('div');
                mask.className = 'bc-login-mask';
                mask.setAttribute('data-login-mask', 'submit');
                mask.setAttribute('role', 'status');
                mask.setAttribute('aria-live', 'polite');
                mask.innerHTML = '<span class="bc-busy-dots" aria-hidden="true"><i></i><i></i><i></i></span>'
                    + '<span>正在登录…</span>';
                form.appendChild(mask);
            }
            mask.hidden = false;
        } else if (mask) {
            mask.hidden = true;
        }

        var button = form.querySelector('button[type="submit"]');
        if (button) {
            if (on) {
                if (!button.dataset.bcOriginalText) {
                    button.dataset.bcOriginalText = button.textContent || '登录';
                }
                button.textContent = '登录中…';
                button.disabled = true;
                if (window.bcBusy) {
                    window.bcBusy.begin(button);
                }
            } else {
                if (button.dataset.bcOriginalText) {
                    button.textContent = button.dataset.bcOriginalText;
                    delete button.dataset.bcOriginalText;
                }
                button.disabled = false;
                if (window.bcBusy) {
                    window.bcBusy.end(button);
                }
            }
        }

        var fields = form.querySelectorAll('input:not([type="hidden"]), select, textarea');
        for (var i = 0; i < fields.length; i++) {
            fields[i].disabled = !!on;
        }
    }

    function hook() {
        var form = document.querySelector('[data-login-form]') || document.querySelector('form[action="/admin/api/login"]');
        if (!form || form.dataset.bcAjax === '1') {
            return;
        }

        form.dataset.bcAjax = '1';
        form.addEventListener('submit', function (event) {
            event.preventDefault();

            // 先取表单数据，再进入等待态（setSubmitting 会禁用可见控件）
            var body = new FormData(form);
            setSubmitting(form, true);
            var navigating = false;

            fetch(form.getAttribute('action') || '/admin/api/login', {
                method: 'POST',
                body: body,
                credentials: 'same-origin',
                headers: { 'X-Requested-With': 'fetch' }
            }).then(function (response) {
                return response.json();
            }).then(function (data) {
                if (data && data.succeeded) {
                    navigating = true;
                    window.location.href = data.redirect || '/admin/home';
                    return;
                }

                showError((data && data.message) || '登录失败。');
                // 密码错、验证码错都换一张图：验证码是一次性的，输错就已失效
                return refreshCaptcha();
            }).catch(function () {
                showError('网络异常，请重试。');
                return refreshCaptcha();
            }).then(function () {
                // 成功时页面正在跳走，保持等待态直到离开；失败时恢复正常输入
                if (!navigating) {
                    setSubmitting(form, false);
                }
            });
        });
    }

    // 登录页「等一会儿就自己进去」：登录页是静态渲染的，用户在另一个标签页（或另一个主机名上）登录完成后，
    // 这一页并不知道自己已经登录了，只能干等着人手动点。这里隔几秒问一次服务端的会话探活，
    // 已登录就按服务端给的回跳地址走——回跳规则与登录 POST 完全一致
    // （returnUrl 深链 → 外部应用「应用编码直进」桥 → 对应区域首页），前端不自己拼地址。
    var probing = false;

    function probeUrl() {
        var params = new URLSearchParams(window.location.search);
        var app = params.get('app');
        var returnUrl = params.get('returnUrl');
        var query = [];
        if (app) {
            query.push('app=' + encodeURIComponent(app));
        }

        if (returnUrl) {
            query.push('returnUrl=' + encodeURIComponent(returnUrl));
        }

        return '/admin/api/session-probe' + (query.length > 0 ? '?' + query.join('&') : '');
    }

    function startSessionProbe() {
        if (probing) {
            return;
        }

        // 只在登录页上跑：后台其它页面没有这个表单
        if (!document.querySelector('[data-login-form]')) {
            return;
        }

        // switch=1 是「我要换账号」、logout=1 是「刚退出」，这两种情况绝不能自动进去
        var search = window.location.search || '';
        if (search.indexOf('switch=') >= 0 || search.indexOf('logout=') >= 0) {
            return;
        }

        probing = true;
        var url = probeUrl();
        var attempts = 0;

        function check() {
            attempts += 1;
            fetch(url, {
                method: 'GET',
                credentials: 'same-origin',
                cache: 'no-store',
                headers: { 'X-Requested-With': 'fetch' }
            }).then(function (response) {
                return response.ok ? response.json() : null;
            }).then(function (data) {
                if (data && data.authenticated) {
                    window.clearInterval(timer);
                    window.location.replace(data.redirect || '/admin/home');
                }
            }).catch(function () {
                // 网络抖动忽略，下一轮再试
            });
        }

        // 5 分钟还没等到就停：再久也没人盯着这张表单了，别让定时器一直空转
        var timer = window.setInterval(function () {
            if (attempts >= 100) {
                window.clearInterval(timer);
                return;
            }

            check();
        }, 3000);

        // 切回这个标签页时立刻查一次，不用等下一个 3 秒
        document.addEventListener('visibilitychange', function () {
            if (!document.hidden && attempts < 100) {
                check();
            }
        });
    }

    // 租户登录页的表单要等首轮配置接口返回后才由 Blazor 渲染出来，
    // 固定几次 setTimeout 可能赶在表单出现之前就全部错过，所以用 MutationObserver 盯着 DOM：
    // 表单（或 Blazor 增强导航后的新表单）一出现就立刻挂提交监听并启动会话探活。
    function watchForForm() {
        showServerError();
        if (!document.querySelector('[data-login-form]')) {
            return;
        }

        hook();
        startSessionProbe();
    }

    window.bcLoginSubmit = { hook: hook, refreshCaptcha: refreshCaptcha, probe: startSessionProbe };

    function startWatching() {
        watchForForm();
        window.setTimeout(watchForForm, 100);
        window.setTimeout(watchForForm, 200);
        window.setTimeout(watchForForm, 1000);
        window.setTimeout(watchForForm, 1200);

        if (typeof MutationObserver === 'undefined' || !document.body) {
            return;
        }

        // Blazor 增强导航后 DOM 会被替换：重新挂载已挂过的表单不会重复监听（dataset 标记拦截）
        var observer = new MutationObserver(watchForForm);
        observer.observe(document.body, { childList: true, subtree: true });
    }

    document.addEventListener('DOMContentLoaded', startWatching);
    if (document.readyState !== 'loading') {
        startWatching();
    }
})();
