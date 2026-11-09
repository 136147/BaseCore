// 登录表单改为“页内提交”：密码或验证码错了，只在页面上提示 + 换一张验证码，
// 不再整页刷新（整页刷新的后果是刚输入的账号、密码、验证码全被清空，用户得重来一遍）。
// 服务端按 X-Requested-With: fetch 判断，返回 JSON；没有 JS 或脚本没加载时，
// 表单仍然是普通 POST（服务端 302 回登录页），功能不会退化。
(function () {
    if (window.bcLoginSubmit) {
        return;
    }

    var hooked = false;

    function errorBox() {
        var box = document.querySelector('[data-login-error-ajax]');
        if (box) {
            return box;
        }

        // 模板被精简/改版时兜底：临时造一个提示条插到表单前面
        box = document.createElement('div');
        box.className = 'alert alert-danger py-2';
        box.setAttribute('data-login-error-ajax', '');
        box.hidden = true;
        var anchor = document.querySelector('[data-login-form]') || document.body.firstChild;
        if (anchor && anchor.parentNode) {
            anchor.parentNode.insertBefore(box, anchor);
        }

        return box;
    }

    function showError(message) {
        var legacy = document.querySelector('[data-login-error]');
        if (legacy) {
            legacy.hidden = true;
        }

        var box = errorBox();
        box.textContent = message || '登录失败。';
        box.hidden = false;
    }

    function clearError() {
        var box = errorBox();
        box.textContent = '';
        box.hidden = true;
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
            clearError();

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

    window.bcLoginSubmit = { hook: hook, refreshCaptcha: refreshCaptcha };

    document.addEventListener('DOMContentLoaded', hook);
    // Blazor 增强导航后 DOM 会被替换：多挂几次，代价可忽略（已挂过会直接返回）
    window.setTimeout(hook, 200);
    window.setTimeout(hook, 1000);
})();
