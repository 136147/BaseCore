// 登录页“记住上次选择”：identity = tenant|platform，tenant = 租户编码。
// 只存这两个非敏感项；账号密码一律不进 localStorage。
(function () {
    if (window.bcLogin) {
        return;
    }

    var key = 'bc.login.last';

    window.bcLogin = {
        save: function (mode, tenant) {
            try {
                window.localStorage.setItem(key, (mode || '') + '|' + (tenant || ''));
            } catch (e) {
                // 隐私模式/存储被禁用：忽略，记不住不影响登录
            }
        },
        load: function () {
            try {
                return window.localStorage.getItem(key) || '';
            } catch (e) {
                return '';
            }
        },
        clear: function () {
            try {
                window.localStorage.removeItem(key);
            } catch (e) {
                // ignore
            }
        }
    };
})();
