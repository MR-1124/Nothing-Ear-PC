(function () {
  "use strict";

  // Polyfill window.chrome.webview over WebKitGTK's window.webkit.messageHandlers.earHost
  // so shared desktop-shell.js and serial-polyfill.js run identically on Linux and Windows.
  if (window.chrome && window.chrome.webview && window.chrome.webview.__earLinuxShim) {
    return;
  }

  const listeners = new Set();

  function dispatchHostPayload(payload) {
    let normalized = payload;
    if (typeof normalized === "string") {
      try {
        normalized = JSON.parse(normalized);
      } catch {
        // Keep plain string payloads as-is.
      }
    }

    const event =
      typeof MessageEvent === "function"
        ? new MessageEvent("message", { data: normalized })
        : { type: "message", data: normalized };

    for (const listener of Array.from(listeners)) {
      try {
        if (typeof listener === "function") {
          listener.call(webview, event);
        } else if (listener && typeof listener.handleEvent === "function") {
          listener.handleEvent(event);
        }
      } catch (err) {
        console.error("[EarPC Linux] Message listener error:", err);
      }
    }

    if (typeof webview.onmessage === "function") {
      try {
        webview.onmessage.call(webview, event);
      } catch (err) {
        console.error("[EarPC Linux] onmessage handler error:", err);
      }
    }
  }

  const webview = {
    __earLinuxShim: true,
    onmessage: null,
    postMessage(message) {
      const handler = window.webkit?.messageHandlers?.earHost;
      if (!handler || typeof handler.postMessage !== "function") {
        console.warn("[EarPC Linux] WebKit earHost message handler is unavailable.");
        return;
      }

      const serialized = typeof message === "string" ? message : JSON.stringify(message);
      handler.postMessage(serialized);
    },
    addEventListener(type, listener) {
      if (type === "message" && listener) {
        listeners.add(listener);
      }
    },
    removeEventListener(type, listener) {
      if (type === "message" && listener) {
        listeners.delete(listener);
      }
    }
  };

  window.chrome = window.chrome || {};
  window.chrome.webview = webview;
  window.__earReceiveHostMessage = dispatchHostPayload;
})();
