// 机器指纹（window.bcDeviceFp）：同一台电脑上的不同浏览器（Chrome / Edge / Firefox）应当被当成
// 「同一台设备」，否则「设备单点登录」在换浏览器登录时永远判不出冲突。
//
// 为什么必须在浏览器端算：服务端能看到的只有 IP 与 User-Agent，而这两样都随浏览器变
// （Chrome 与 Edge 的 UA 不同），设备 Cookie 又各自独立（HttpOnly、按浏览器隔离），
// 所以「同设备」只能靠与浏览器无关的机器特征拼出来：屏幕尺寸 / 色深 / 缩放比 / 时区 /
// 语言 / 逻辑核数 / 内存 / 触摸点数 / 显卡渲染器，取一次哈希即可。
//
// 只采集上面这些设备特征，不碰任何可识别个人的信息，也不上传原始值——只上传 16 位十六进制哈希。
// 结果形如 mf_1a2b3c4d5e6f7a8b（服务端按 8~128 位字母数字下划线中划线校验后使用）。
(function () {
    "use strict";

    if (window.bcDeviceFp) {
        return;
    }

    var INPUT_SELECTOR = "input[data-device-fp]";

    // 非密码学哈希（FNV-1a 变体 + 混合常量）：只需要「稳定、同机器同值」，
    // 不用 crypto.subtle —— 它在非 HTTPS / 非 localhost 的部署里直接不可用（不是安全上下文）。
    function hash64(text) {
        var h1 = 0x811c9dc5;
        var h2 = 0x9e3779b9;
        for (var i = 0; i < text.length; i++) {
            var c = text.charCodeAt(i);
            h1 ^= c;
            h1 = (h1 + (h1 << 1) + (h1 << 4) + (h1 << 7) + (h1 << 8) + (h1 << 24)) >>> 0;
            h2 ^= (c + i) >>> 0;
            h2 = (h2 ^ (h2 >>> 13)) >>> 0;
            h2 = (h2 * 0x5bd1e995) >>> 0;
        }

        function pad(value) {
            return ("0000000" + (value >>> 0).toString(16)).slice(-8);
        }

        return pad(h1) + pad(h2);
    }

    // 显卡型号：同一台机器上 Chrome / Edge 走的是同一套 ANGLE/D3D 后端，取到的字符串一致，
    // 而不同型号的机器基本不会撞；取不到（隐私模式 / 软件渲染被禁）就留空，不影响其它特征。
    function gpuSignature() {
        try {
            var canvas = document.createElement("canvas");
            var gl = canvas.getContext("webgl") || canvas.getContext("experimental-webgl");
            if (!gl) {
                return "";
            }

            var info = gl.getExtension("WEBGL_debug_renderer_info");
            if (!info) {
                return "";
            }

            var vendor = gl.getParameter(info.UNMASKED_VENDOR_WEBGL) || "";
            var renderer = gl.getParameter(info.UNMASKED_RENDERER_WEBGL) || "";
            return vendor + "/" + renderer;
        } catch (error) {
            return "";
        }
    }

    function localeSignature() {
        try {
            var options = Intl.DateTimeFormat().resolvedOptions();
            return (options.timeZone || "") + "/" + (options.locale || "");
        } catch (error) {
            return "";
        }
    }

    function compute() {
        var nav = navigator || {};
        var screenInfo = window.screen || {};

        var parts = [
            "plat:" + (nav.platform || ""),
            "cpu:" + (nav.hardwareConcurrency || 0),
            "mem:" + (nav.deviceMemory || 0),
            "touch:" + (nav.maxTouchPoints || 0),
            "screen:" + screenInfo.width + "x" + screenInfo.height
                + "/" + screenInfo.availWidth + "x" + screenInfo.availHeight,
            "depth:" + (screenInfo.colorDepth || 0),
            "dpr:" + (window.devicePixelRatio || 1),
            "tz:" + localeSignature(),
            "lang:" + (nav.language || ""),
            "gpu:" + gpuSignature()
        ];

        return "mf_" + hash64(parts.join("|"));
    }

    // 把指纹写进登录表单的隐藏域；同一页面里可能有多个（一般只有一个）。
    function fill() {
        try {
            var value = compute();
            var inputs = document.querySelectorAll(INPUT_SELECTOR);
            for (var i = 0; i < inputs.length; i++) {
                inputs[i].value = value;
            }
        } catch (error) {
            // 算不出来就让服务端退回 Cookie 设备标识：登录本身不能因此失败
        }
    }

    window.bcDeviceFp = { compute: compute, fill: fill };

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", fill);
    } else {
        fill();
    }

    // Blazor 增强导航/重渲染会把输入框重建：再补几次，代价可忽略（已填过就是覆盖同一个值）
    window.setTimeout(fill, 200);
    window.setTimeout(fill, 1000);
    window.setTimeout(fill, 2500);
})();
