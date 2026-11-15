/*!
 * bluetooth-printer.js — Web Bluetooth（BLE）标签机连接与发送
 * ---------------------------------------------------------------------------
 * 只做三件事：申请设备 → 记下可写特征 → 分包发字节。指令内容由 cpcl.js 生成。
 *
 * 常见蓝牙标签机（精臣/芝柯/汉印/佳博等）的通道：
 *   · 0000FFE0… / 0000FFE1  —— 最常见（透传）
 *   · 000018F0… / 00002AF1  —— 部分型号
 *   · 49535343-FE7D-4AE5-8FA9-9FAFD205E455 —— ISSC 透传
 *   · 6E400001-B5A3-F393-E0A9-E50E24DCCA9E / 6E400002 —— Nordic UART
 * 拿不到已知通道时，退化成「遍历所有服务找第一个可写特征」。
 *
 * 注意：Web Bluetooth 只在 HTTPS 或 localhost/127.0.0.1 下可用，浏览器限 Chrome/Edge 桌面版与 ChromeOS/Android。
 */
(function (global) {
    'use strict';

    var KNOWN_SERVICES = [
        '0000ffe0-0000-1000-8000-00805f9b34fb',
        '000018f0-0000-1000-8000-00805f9b34fb',
        '49535343-fe7d-4ae5-8fa9-9fafd205e455',
        '6e400001-b5a3-f393-e0a9-e50e24dcca9e',
        '0000ff00-0000-1000-8000-00805f9b34fb'
    ];

    // 优先尝试的写特征
    var KNOWN_CHARACTERISTICS = [
        '0000ffe1-0000-1000-8000-00805f9b34fb',
        '00002af1-0000-1000-8000-00805f9b34fb',
        '49535343-8841-43f4-a8d4-ecbe34729bb3',
        '6e400002-b5a3-f393-e0a9-e50e24dcca9e'
    ];

    var CHUNK_SIZE = 120;      // 多数模块单包 20 字节，部分支持 512；120 是折中且兼容性最好
    var state = {
        device: null,
        characteristic: null,
        server: null,
        name: ''
    };

    function bluetooth() {
        return global.navigator && global.navigator.bluetooth;
    }

    function available() {
        return !!bluetooth();
    }

    function connected() {
        return !!(state.device && state.device.gatt && state.device.gatt.connected && state.characteristic);
    }

    function deviceName() {
        if (!state.device) {
            return '';
        }
        return state.name || state.device.name || '未命名设备';
    }

    function delay(ms) {
        return new Promise(function (resolve) { setTimeout(resolve, ms); });
    }

    function disconnect() {
        var device = state.device;
        state.characteristic = null;
        state.server = null;
        if (device && device.gatt && device.gatt.connected) {
            try {
                device.gatt.disconnect();
            } catch (e) {
                // 设备已走远/已断开时 disconnect 会抛，忽略即可
            }
        }
        state.device = null;
        state.name = '';
    }

    async function pickCharacteristic(server) {
        var services = await server.getPrimaryServices();

        // 1) 先按已知服务 + 已知特征找
        for (var s = 0; s < services.length; s++) {
            var service = services[s];
            var uuid = (service.uuid || '').toLowerCase();
            var characteristics = [];
            try {
                characteristics = await service.getCharacteristics();
            } catch (e) {
                continue;
            }

            var writable = characteristics.filter(function (characteristic) {
                return characteristic.properties.write || characteristic.properties.writeWithoutResponse;
            });
            if (!writable.length) {
                continue;
            }

            if (KNOWN_SERVICES.indexOf(uuid) >= 0) {
                var preferred = writable.filter(function (characteristic) {
                    return KNOWN_CHARACTERISTICS.indexOf((characteristic.uuid || '').toLowerCase()) >= 0;
                });
                return preferred[0] || writable[0];
            }
        }

        // 2) 任意可写特征兜底
        for (var i = 0; i < services.length; i++) {
            var fallback = [];
            try {
                fallback = await services[i].getCharacteristics();
            } catch (e) {
                continue;
            }
            var candidate = fallback.filter(function (characteristic) {
                return characteristic.properties.write || characteristic.properties.writeWithoutResponse;
            })[0];
            if (candidate) {
                return candidate;
            }
        }

        return null;
    }

    /**
     * 申请并连接一台设备（必须在用户手势里调用，浏览器才会弹选择框）。
     * @param {string} [namePrefix] 设备名前缀过滤，留空表示列出全部
     */
    async function connect(namePrefix) {
        var api = bluetooth();
        if (!api) {
            throw new Error('当前浏览器不支持 Web Bluetooth，请改用 Chrome / Edge（并在 https 或本机地址下打开）。');
        }

        if (connected()) {
            return { name: deviceName(), reused: true };
        }

        var options = { optionalServices: KNOWN_SERVICES.slice() };
        if (namePrefix) {
            options.filters = [{ namePrefix: namePrefix }];
        } else {
            options.acceptAllDevices = true;
        }

        var device = await api.requestDevice(options);
        state.device = device;
        state.name = device.name || '';

        device.addEventListener('gattserverdisconnected', function () {
            state.characteristic = null;
            state.server = null;
        });

        var server = await device.gatt.connect();
        var characteristic = await pickCharacteristic(server);
        if (!characteristic) {
            try {
                device.gatt.disconnect();
            } catch (e) {
                // 忽略
            }
            state.device = null;
            throw new Error('这台设备没有可写特征，无法发送数据（可能不是标签打印机，或需要先在其 App 里配对）。');
        }

        state.server = server;
        state.characteristic = characteristic;
        return { name: deviceName(), reused: false };
    }

    /**
     * 分包发送字节。
     * @param {Uint8Array} bytes
     * @param {(sent:number,total:number)=>void} [onProgress]
     */
    async function send(bytes, onProgress) {
        if (!bytes || !bytes.length) {
            throw new Error('没有要发送的数据。');
        }
        if (!connected()) {
            throw new Error('还没有连接蓝牙打印机，请先点「连接蓝牙」。');
        }

        var characteristic = state.characteristic;
        var total = bytes.length;
        var offset = 0;

        while (offset < total) {
            var end = Math.min(offset + CHUNK_SIZE, total);
            var chunk = bytes.slice(offset, end);

            var wrote = false;
            if (characteristic.properties.writeWithoutResponse && characteristic.writeValueWithoutResponse) {
                await characteristic.writeValueWithoutResponse(chunk);
                wrote = true;
            } else if (characteristic.writeValueWithResponse) {
                await characteristic.writeValueWithResponse(chunk);
                wrote = true;
            } else if (characteristic.writeValue) {
                await characteristic.writeValue(chunk);
                wrote = true;
            }

            if (!wrote) {
                throw new Error('写入特征失败：设备不支持写入。');
            }

            offset = end;
            if (typeof onProgress === 'function') {
                onProgress(offset, total);
            }
            // 给模块留一点处理时间：一口气灌下去便宜模块会掉包
            await delay(12);
        }

        return { total: total };
    }

    global.BtPrinter = {
        available: available,
        connected: connected,
        deviceName: deviceName,
        connect: connect,
        disconnect: disconnect,
        send: send
    };
})(window);
