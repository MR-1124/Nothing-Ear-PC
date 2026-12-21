(() => {
    if (!window.chrome || !window.chrome.webview) {
        return;
    }
    if (window.__earSerialPolyfillInstalled) {
        return;
    }
    window.__earSerialPolyfillInstalled = true;

    const REQUEST_TIMEOUT_MS = 30000;
    const MAX_RX_QUEUE_CHUNKS = 512;

    let nextReqId = 1;
    const pendingRequests = new Map();
    const portRegistry = new Map();

    function bytesToBase64(bytes) {
        let binary = "";
        const chunkSize = 0x8000;
        for (let i = 0; i < bytes.length; i += chunkSize) {
            const slice = bytes.subarray(i, i + chunkSize);
            binary += String.fromCharCode.apply(null, slice);
        }
        return btoa(binary);
    }

    function base64ToBytes(base64) {
        const binary = atob(base64);
        const len = binary.length;
        const out = new Uint8Array(len);
        for (let i = 0; i < len; i++) {
            out[i] = binary.charCodeAt(i);
        }
        return out;
    }

    function callHost(type, payload = {}) {
        const reqId = `sr_${nextReqId++}`;
        return new Promise((resolve, reject) => {
            const timer = setTimeout(() => {
                if (pendingRequests.has(reqId)) {
                    pendingRequests.delete(reqId);
                    reject(new DOMException(`Serial request '${type}' timed out.`, "TimeoutError"));
                }
            }, REQUEST_TIMEOUT_MS);
            pendingRequests.set(reqId, { resolve, reject, timer });
            window.chrome.webview.postMessage({ type, reqId, ...payload });
        });
    }

    class DesktopSerialPort {
        constructor(dto) {
            this._portId = dto.portId;
            this._serviceUuid = (dto.bluetoothServiceClassId || "").toLowerCase();
            this._deviceName = dto.deviceName || "";
            this._bluetoothAddress = dto.bluetoothAddress || "";
            this.opened = !!dto.opened;

            this._rxQueue = [];
            this._rxWaiters = [];
            this._readerLocked = false;
            this._streamClosed = !this.opened;
            this._streamError = null;
        }

        _updateFromDto(dto) {
            this._serviceUuid = (dto.bluetoothServiceClassId || this._serviceUuid).toLowerCase();
            this._deviceName = dto.deviceName || this._deviceName;
            this._bluetoothAddress = dto.bluetoothAddress || this._bluetoothAddress;
            this.opened = !!dto.opened;
        }

        getInfo() {
            return {
                bluetoothServiceClassId: this._serviceUuid,
                deviceName: this._deviceName,
                bluetoothAddress: this._bluetoothAddress
            };
        }

        async open(options = {}) {
            if (this.opened) {
                throw new DOMException("The port is already open.", "InvalidStateError");
            }
            this._rxQueue = [];
            this._rxWaiters = [];
            this._readerLocked = false;
            this._streamClosed = false;
            this._streamError = null;

            await callHost("serial:open", {
                portId: this._portId,
                baudRate: options.baudRate || 9600,
                bufferSize: options.bufferSize || 2048
            });
            this.opened = true;
        }

        async close() {
            if (!this.opened) {
                return;
            }
            this.opened = false;
            this._endStream(null);
            await callHost("serial:close", { portId: this._portId });
        }

        async forget() {
            if (this.opened) {
                await this.close();
            }
            await callHost("serial:forget", { portId: this._portId });
            portRegistry.delete(this._portId);
        }

        get readable() {
            if (!this.opened) {
                return null;
            }
            const self = this;
            return {
                get locked() {
                    return self._readerLocked;
                },
                getReader() {
                    if (self._readerLocked) {
                        throw new TypeError("ReadableStream is already locked.");
                    }
                    self._readerLocked = true;
                    return {
                        read() {
                            if (self._rxQueue.length > 0) {
                                const chunk = self._rxQueue.shift();
                                return Promise.resolve({ value: chunk, done: false });
                            }
                            if (self._streamError) {
                                const err = self._streamError;
                                self._streamError = null;
                                return Promise.reject(err);
                            }
                            if (self._streamClosed || !self.opened) {
                                return Promise.resolve({ value: undefined, done: true });
                            }
                            return new Promise((resolve, reject) => {
                                self._rxWaiters.push({ resolve, reject });
                            });
                        },
                        async cancel() {
                            const wasOpen = self.opened;
                            self._endStream(null);
                            if (wasOpen) {
                                try {
                                    await callHost("serial:close", { portId: self._portId });
                                } catch (_) { }
                            }
                        },
                        releaseLock() {
                            self._readerLocked = false;
                        }
                    };
                }
            };
        }

        // ear-web's writeFrame() calls writable.getWriter() + writer.write() + writer.close() per frame
        get writable() {
            if (!this.opened) {
                return null;
            }
            const self = this;
            return {
                locked: false,
                getWriter() {
                    return {
                        async write(chunk) {
                            if (!self.opened) {
                                throw new DOMException("The port is closed.", "InvalidStateError");
                            }
                            const u8 = chunk instanceof Uint8Array
                                ? chunk
                                : ArrayBuffer.isView(chunk)
                                    ? new Uint8Array(chunk.buffer, chunk.byteOffset, chunk.byteLength)
                                    : chunk instanceof ArrayBuffer
                                        ? new Uint8Array(chunk)
                                        : new Uint8Array(chunk);
                            await callHost("serial:write", {
                                portId: self._portId,
                                dataBase64: bytesToBase64(u8)
                            });
                        },
                        async close() {
                            // Per-frame writer drain/close in ear-web should not close the underlying RFCOMM port
                        },
                        async abort() {},
                        releaseLock() {}
                    };
                }
            };
        }

        _pushRx(chunk) {
            if (this._streamClosed || !this.opened) {
                return;
            }
            if (this._rxWaiters.length > 0) {
                const waiter = this._rxWaiters.shift();
                waiter.resolve({ value: chunk, done: false });
            } else {
                if (this._rxQueue.length >= MAX_RX_QUEUE_CHUNKS) {
                    this._rxQueue.shift();
                }
                this._rxQueue.push(chunk);
            }
        }

        _endStream(errorMessage) {
            this.opened = false;
            this._streamClosed = true;
            if (errorMessage) {
                this._streamError = new DOMException(errorMessage, "NetworkError");
            }
            while (this._rxWaiters.length > 0) {
                const waiter = this._rxWaiters.shift();
                if (this._streamError) {
                    waiter.reject(this._streamError);
                } else {
                    waiter.resolve({ value: undefined, done: true });
                }
            }
        }
    }

    function getOrCreatePort(dto) {
        let port = portRegistry.get(dto.portId);
        if (!port) {
            port = new DesktopSerialPort(dto);
            portRegistry.set(dto.portId, port);
        } else {
            port._updateFromDto(dto);
        }
        return port;
    }

    window.chrome.webview.addEventListener("message", (event) => {
        const msg = event.data;
        if (!msg || typeof msg.type !== "string" || !msg.type.startsWith("serial:")) {
            return;
        }

        if (msg.type === "serial:response") {
            const pending = pendingRequests.get(msg.reqId);
            if (!pending) {
                return;
            }
            pendingRequests.delete(msg.reqId);
            clearTimeout(pending.timer);
            if (msg.ok) {
                pending.resolve(msg.data);
            } else {
                pending.reject(new DOMException(msg.error || "Serial request failed.", msg.errorName || "NetworkError"));
            }
            return;
        }

        if (msg.type === "serial:rx") {
            const port = portRegistry.get(msg.portId);
            if (port && msg.dataBase64) {
                port._pushRx(base64ToBytes(msg.dataBase64));
            }
            return;
        }

        if (msg.type === "serial:closed") {
            const port = portRegistry.get(msg.portId);
            if (port) {
                port._endStream(msg.error || null);
            }
        }
    });

    const serialApi = {
        async getPorts() {
            const dtos = await callHost("serial:getPorts");
            return (dtos || []).map(getOrCreatePort);
        },
        async requestPort(options = {}) {
            const filters = Array.isArray(options.filters) ? options.filters : [];
            const filterServiceClassIds = filters
                .map(f => f && f.bluetoothServiceClassId)
                .filter(Boolean);
            const allowedBluetoothServiceClassIds = Array.isArray(options.allowedBluetoothServiceClassIds)
                ? options.allowedBluetoothServiceClassIds.filter(Boolean)
                : [];
            const dto = await callHost("serial:requestPort", {
                filterServiceClassIds,
                allowedBluetoothServiceClassIds
            });
            return getOrCreatePort(dto);
        }
    };

    try {
        Object.defineProperty(navigator, "serial", {
            value: serialApi,
            configurable: true,
            enumerable: true
        });
    } catch (_) {
        try {
            Object.defineProperty(Navigator.prototype, "serial", {
                value: serialApi,
                configurable: true,
                enumerable: true
            });
        } catch (err) {
            console.error("Failed to install navigator.serial polyfill:", err);
        }
    }
})();
