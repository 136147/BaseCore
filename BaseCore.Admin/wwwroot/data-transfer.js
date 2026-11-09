// 网格的 Excel 导入：浏览器端选文件 + multipart 上传，返回服务端 ImportResult 的 JSON 文本。
// 之所以放在浏览器端做：Blazor Server 组件拿不到原始上传流，用 JS 上传避免把文件塞进 SignalR 消息。
// 目标必须是 /admin/api/transfer/import 这个代理端点：浏览器 Cookie 身份只对 /admin/** 生效，
// 直接 POST /api/UiDataTransfer/Import 只会拿到 401（/api/** 只认 Bearer 令牌）。
window.bcTransfer = {
    importFile: function (code) {
        return new Promise(function (resolve) {
            var settled = false;
            var clickedAt = 0;
            var input = document.createElement('input');
            input.type = 'file';
            input.accept = '.xlsx,.xls';
            input.style.display = 'none';
            document.body.appendChild(input);

            function cleanup() {
                window.removeEventListener('focus', onFocus, true);
                document.removeEventListener('visibilitychange', onVisibilityChange);
                if (pollTimer) {
                    window.clearInterval(pollTimer);
                    pollTimer = null;
                }
                if (settleTimer) {
                    window.clearTimeout(settleTimer);
                    settleTimer = null;
                }
                if (input.parentNode) {
                    input.parentNode.removeChild(input);
                }
            }

            // 只会 resolve 一次：change / cancel / 轮询可能同时触发，先到先算
            function finish(value) {
                if (settled) {
                    return;
                }
                settled = true;
                cleanup();
                resolve(value);
            }

            // 用户点了“取消”或按 Esc 关掉文件选择框时，change 根本不会触发；
            // 不自己收尾的话这个 Promise 永远挂着，按钮就一直停在“导入中…（无法点击）”。
            function finishIfNothingPicked() {
                if (settled) {
                    return;
                }
                if (input.files && input.files.length > 0) {
                    return; // 真的选了文件：交给 change 事件去上传
                }
                finish(null);
            }

            var settleTimer = null;
            var pollTimer = null;

            function onFocus() {
                // 文件框关闭后窗口/文档才重新拿到焦点；留一点时间给 change 事件抢跑（选文件和取消是两条路）
                if (settled) {
                    return;
                }
                if (settleTimer) {
                    window.clearTimeout(settleTimer);
                }
                settleTimer = window.setTimeout(finishIfNothingPicked, 600);
            }

            // 兜底轮询：个别浏览器不派发 window focus，但 native 文件框打开期间 document.hasFocus() 是 false，
            // 关闭后恢复 true，这时 files 还是空就说明用户没选文件。1.2 秒内不动手，避免误杀“手快”的选择。
            function onVisibilityChange() {
                if (!document.hidden && !settled) {
                    onFocus();
                }
            }

            input.addEventListener('change', async function () {
                var file = input.files && input.files[0];
                if (!file) {
                    finish(null);
                    return;
                }

                try {
                    var form = new FormData();
                    form.append('file', file);
                    form.append('code', code);
                    var response = await fetch('/admin/api/transfer/import', {
                        method: 'POST',
                        body: form,
                        credentials: 'same-origin'
                    });
                    finish(await response.text());
                } catch (error) {
                    finish(JSON.stringify({ succeeded: false, errors: [String(error)] }));
                }
            });

            // Chrome 113+ 原生支持：点“取消”/按 Esc 时直接派发 cancel，最准确的一条路
            input.addEventListener('cancel', function () {
                finish(null);
            });

            window.addEventListener('focus', onFocus, true);
            document.addEventListener('visibilitychange', onVisibilityChange);

            pollTimer = window.setInterval(function () {
                if (settled || Date.now() - clickedAt < 1200) {
                    return;
                }

                if (document.hasFocus()) {
                    finishIfNothingPicked();
                }
            }, 1000);

            clickedAt = Date.now();
            input.click();
        });
    }
};
