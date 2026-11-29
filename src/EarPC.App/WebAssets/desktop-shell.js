(() => {
    function postToHost(payload) {
        if (window.chrome && window.chrome.webview) {
            window.chrome.webview.postMessage(payload);
        }
    }

    window.earDesktop = {
        isDesktopHost: true,
        openBluetoothSettings() {
            postToHost({ type: "openBluetoothSettings" });
        },
        setContext(label) {
            postToHost({ type: "contextChanged", label });
        }
    };

    function readVisibleText(id) {
        const el = document.getElementById(id);
        if (!el) {
            return "";
        }
        const style = window.getComputedStyle(el);
        if (style.display === "none" || style.visibility === "hidden" || style.opacity === "0") {
            return "";
        }
        return (el.textContent || "").replace(/\s+/g, " ").trim();
    }

    function collectDeviceStatus() {
        const prodEl = document.getElementById("prod_name");
        const model = prodEl ? (prodEl.textContent || "").replace(/\s+/g, " ").trim() : "";

        const stereo = readVisibleText("battery-s");
        const left = readVisibleText("battery-l");
        const right = readVisibleText("battery-r");
        const caseBat = readVisibleText("battery-c");

        let batteryParts = [];
        if (stereo && stereo.includes("%")) {
            batteryParts.push(stereo);
        } else {
            if (left && left.includes("%")) batteryParts.push(left);
            if (right && right.includes("%")) batteryParts.push(right);
            if (caseBat && caseBat.includes("%")) batteryParts.push(caseBat);
        }

        const batterySummary = batteryParts.join(" · ");
        if (model) {
            window.earDesktop.setContext(model);
        }
        postToHost({
            type: "deviceStatus",
            model,
            batterySummary
        });
    }

    function attachDeviceObservers() {
        const ids = ["prod_name", "battery-l", "battery-r", "battery-c", "battery-s"];
        const hasAny = ids.some(id => !!document.getElementById(id));
        if (!hasAny) {
            return;
        }

        collectDeviceStatus();
        if (typeof MutationObserver !== "undefined") {
            const observer = new MutationObserver(collectDeviceStatus);
            for (const id of ids) {
                const el = document.getElementById(id);
                if (el) {
                    observer.observe(el, {
                        childList: true,
                        characterData: true,
                        subtree: true,
                        attributes: true
                    });
                }
            }
        }
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", attachDeviceObservers);
    } else {
        attachDeviceObservers();
    }
})();
