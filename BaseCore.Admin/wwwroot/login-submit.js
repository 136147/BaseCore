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
        });
    }

    function hook() {
        var form = document.querySelector('[data-login-form]') || document.querySelector('form[action="/admin/api/login"]');
        if (!form || form.dataset.bcAjax === '1') {
            return;
        }

        form.dataset.bcAjax = '1';
        form.addEventListener('submit', function (event) {
            event.preventDefault();

            var button = form.querySelector('button[type="submit"]');
            if (button) {
                button.disabled = true;
            }

            fetch(form.getAttribute('action') || '/admin/api/login', {
                method: 'POST',
                body: new FormData(form),
                credentials: 'same-origin',
                headers: { 'X-Requested-With': 'fetch' }
            }).then(function (response) {
                return response.json();
            }).then(function (data) {
                if (data && data.succeeded) {
                    window.location.href = data.redirect || '/admin/home';
                    return;
                }

                showError((data && data.message) || '登录失败。');
                // 密码错、验证码错都换一张图：验证码是一次性的，输错就已失效
                refreshCaptcha();
            }).catch(function () {
                showError('网络异常，请重试。');
                refreshCaptcha();
            }).then(function () {
                if (button) {
                    button.disabled = false;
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

    window.bcLoginSubmit = { hook: hook, refreshCaptcha: refreshCaptcha, probe: startSessionProbe };

    document.addEventListener('DOMContentLoaded', showServerError);
    document.addEventListener('DOMContentLoaded', hook);
    document.addEventListener('DOMContentLoaded', startSessionProbe);
    // Blazor 增强导航后 DOM 会被替换：多挂几次，代价可忽略（已挂过会直接返回）
    window.setTimeout(showServerError, 100);
    window.setTimeout(hook, 200);
    window.setTimeout(hook, 1000);
    window.setTimeout(startSessionProbe, 300);
    window.setTimeout(startSessionProbe, 1200);
})();
