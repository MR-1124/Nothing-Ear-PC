(() => {
    function postToHost(payload) {
        if (window.chrome && window.chrome.webview) {
            window.chrome.webview.postMessage(payload);
        }
    }

    function isElementShown(el) {
        let cur = el;
        while (cur && cur.nodeType === 1) {
            const style = window.getComputedStyle(cur);
            const opacity = parseFloat(style.opacity || "1");
            if (style.display === "none" || style.visibility === "hidden" || opacity < 0.85) {
                return false;
            }
            cur = cur.parentElement;
        }
        return true;
    }

    function readVisibleText(id) {
        const el = document.getElementById(id);
        if (!el || !isElementShown(el)) {
            return "";
        }
        return (el.textContent || "").replace(/\s+/g, " ").trim();
    }

    function isDeviceSessionReady() {
        const prodEl = document.getElementById("prod_name");
        if (!prodEl) {
            return false;
        }
        const overlay = document.getElementById("device_loading_overlay");
        if (overlay && window.getComputedStyle(overlay).display !== "none") {
            return false;
        }
        return typeof SPPsocket !== "undefined" && SPPsocket !== null;
    }

    function parsePercent(text) {
        if (!text || /DISCONNECTED/i.test(text)) {
            return null;
        }
        const m = /(\d{1,3})\s*%/.exec(text);
        if (!m) {
            return null;
        }
        const val = parseInt(m[1], 10);
        return Number.isFinite(val) ? Math.max(0, Math.min(100, val)) : null;
    }

    function isButtonActiveWhite(btn) {
        if (!btn) {
            return false;
        }
        const bg = (btn.style.backgroundColor || "").replace(/\s+/g, "").toLowerCase();
        return bg === "white" || bg === "#ffffff" || bg === "#fff" || bg === "rgb(255,255,255)";
    }

    function collectAncState() {
        const supported = typeof ancSupported === "function"
            ? !!ancSupported()
            : !!document.getElementById("anc_widget_container");
        const hasTransparency = typeof ancHasTransparency === "function" ? !!ancHasTransparency() : true;
        const hasStrength = typeof ancHasStrengthControl === "function" ? !!ancHasStrengthControl() : true;
        const hasMid = typeof ancHasMidStrength === "function" ? !!ancHasMidStrength() : true;
        const hasAdaptive = typeof ancHasAdaptiveStrength === "function" ? !!ancHasAdaptiveStrength() : true;

        let mode = "off";
        if (typeof lastAncMode !== "undefined" && lastAncMode) {
            mode = lastAncMode;
        } else if (typeof ANC_type !== "undefined") {
            mode = ANC_type === 0 ? "on" : ANC_type === 2 ? "transparency" : "off";
        }

        let strength = "high";
        if (typeof ANC_strength !== "undefined") {
            strength = ({ 0: "high", 1: "low", 2: "mid", 3: "adaptive" }[ANC_strength]) || "high";
        } else if (typeof lastAncStrength !== "undefined" && lastAncStrength) {
            strength = ({ 1: "high", 2: "mid", 3: "low", 4: "adaptive" }[lastAncStrength]) || "high";
        }

        return {
            supported,
            hasTransparency,
            hasStrength,
            hasMid,
            hasAdaptive,
            mode,
            strength
        };
    }

    function collectBassState() {
        const hasWidget = !!(document.getElementById("bass_enhance_container") || document.getElementById("selector_bass"));
        const threeStage = typeof sharedPageUsesThreeStageBass === "function" && !!sharedPageUsesThreeStageBass();
        const enabled = typeof bassEnhanceEnabled !== "undefined"
            ? !!bassEnhanceEnabled
            : (typeof bass_enhance !== "undefined" && Array.isArray(bass_enhance) && bass_enhance[0] === 1);

        let level = threeStage ? 0 : 1;
        if (typeof bass_enhance !== "undefined" && Array.isArray(bass_enhance) && typeof bass_enhance[1] === "number") {
            level = bass_enhance[1];
        } else if (typeof window.level === "number") {
            level = window.level;
        }

        const minLevel = threeStage ? 0 : 1;
        const maxLevel = threeStage ? 2 : 5;
        level = Math.max(minLevel, Math.min(maxLevel, level));

        return {
            supported: hasWidget,
            enabled,
            threeStage,
            level,
            minLevel,
            maxLevel
        };
    }

    function collectQuickSettingsState() {
        const inEarEl = document.getElementById("in_ear");
        const lowLatEl = document.getElementById("low_latency");

        const spatialSupported = typeof SPATIAL_AUDIO_MODES !== "undefined" &&
            typeof availableSpatialAudioIndexes === "function" &&
            typeof modelSpecs !== "undefined" &&
            !!(modelSpecs && modelSpecs.spatialAudio);

        let spatialIndex = 0;
        let spatialName = "Off";
        let spatialOptions = [];
        if (spatialSupported) {
            spatialIndex = typeof currentSpatialAudioMode === "number" ? currentSpatialAudioMode : 0;
            const entry = SPATIAL_AUDIO_MODES[spatialIndex] || SPATIAL_AUDIO_MODES[0];
            spatialName = entry ? entry.name : "Off";
            spatialOptions = availableSpatialAudioIndexes().map(idx => ({
                index: idx,
                name: (SPATIAL_AUDIO_MODES[idx] && SPATIAL_AUDIO_MODES[idx].name) || String(idx)
            }));
        }

        const dualSupported = typeof modelSpecs !== "undefined" && !!(modelSpecs && modelSpecs.dualConnection);
        const dualEnabled = typeof dualConnectEnabled !== "undefined" ? !!dualConnectEnabled : false;
        const dualDevices = (typeof dualConnectList !== "undefined" && Array.isArray(dualConnectList))
            ? dualConnectList.map(d => ({
                mac: d.mac || "",
                name: d.isSelf ? "This PC" : (d.name || d.mac || "Unknown device"),
                isConnected: !!d.isConnected,
                isSelf: !!d.isSelf
            }))
            : [];

        const ringC = document.getElementById("ring_button-c");
        const ringL = document.getElementById("ring_button-l");
        const ringR = document.getElementById("ring_button-r");
        const findBudsSupported = !!(ringC || ringL || ringR);
        const isRinging = !!(
            (ringC && ringC.classList.contains("ringing")) ||
            (ringL && ringL.classList.contains("ringing-l")) ||
            (ringR && ringR.classList.contains("ringing-r"))
        );

        return {
            inEarSupported: !!inEarEl,
            inEarEnabled: !!(inEarEl && inEarEl.checked),
            lowLatencySupported: !!lowLatEl,
            lowLatencyEnabled: !!(lowLatEl && lowLatEl.checked),
            spatialAudioSupported: spatialSupported,
            spatialAudioIndex: spatialIndex,
            spatialAudioName: spatialName,
            spatialAudioOptions: spatialOptions,
            dualConnectSupported: dualSupported,
            dualConnectEnabled: dualEnabled,
            dualConnectDevices: dualDevices,
            findBudsSupported,
            isRinging
        };
    }

    function collectEqualizerState() {
        const buttons = document.getElementsByClassName("eq-button");
        const modes = [];
        for (let i = 0; i < buttons.length; i++) {
            const btn = buttons[i];
            const name = (btn.textContent || "").replace(/\s+/g, " ").trim();
            if (!name) {
                continue;
            }
            modes.push({
                index: i,
                name,
                isActive: isButtonActiveWhite(btn)
            });
        }
        return {
            supported: modes.length > 0,
            modes
        };
    }

    function collectFlyoutState() {
        const prodEl = document.getElementById("prod_name");
        const isDevicePage = !!prodEl;
        const ready = isDeviceSessionReady();

        if (!isDevicePage || !ready) {
            return {
                isConnected: false,
                deviceName: "Nothing Ear (PC)",
                modelBase: "",
                firmware: "",
                battery: { isStereo: false, left: null, right: null, caseLevel: null, stereo: null },
                anc: { supported: false, hasTransparency: false, hasStrength: false, hasMid: false, hasAdaptive: false, mode: "off", strength: "high" },
                bass: { supported: false, enabled: false, threeStage: false, level: 1, minLevel: 1, maxLevel: 5 },
                quickSettings: {
                    inEarSupported: false, inEarEnabled: false,
                    lowLatencySupported: false, lowLatencyEnabled: false,
                    spatialAudioSupported: false, spatialAudioIndex: 0, spatialAudioName: "Off", spatialAudioOptions: [],
                    dualConnectSupported: false, dualConnectEnabled: false, dualConnectDevices: [],
                    findBudsSupported: false, isRinging: false
                },
                equalizer: { supported: false, modes: [] }
            };
        }

        let storedModelName = "";
        try {
            const parsed = JSON.parse(localStorage.getItem("model") || "{}");
            storedModelName = parsed.name || "";
        } catch (_) { }

        const deviceName = storedModelName || (prodEl.textContent || "").replace(/\s+/g, " ").trim() || "Nothing Device";
        const fwEl = document.getElementById("settings_subtitle_firmware");
        const firmware = (typeof firmwareVersion !== "undefined" && firmwareVersion)
            ? firmwareVersion
            : (fwEl ? (fwEl.textContent || "").trim() : "");

        const stereoVal = parsePercent(readVisibleText("battery-s"));
        const leftVal = parsePercent(readVisibleText("battery-l"));
        const rightVal = parsePercent(readVisibleText("battery-r"));
        const caseVal = parsePercent(readVisibleText("battery-c"));
        const isStereo = stereoVal !== null && leftVal === null && rightVal === null;

        return {
            isConnected: true,
            deviceName,
            modelBase: typeof modelBase !== "undefined" ? (modelBase || "") : "",
            firmware: firmware || "",
            battery: {
                isStereo,
                left: leftVal,
                right: rightVal,
                caseLevel: caseVal,
                stereo: stereoVal
            },
            anc: collectAncState(),
            bass: collectBassState(),
            quickSettings: collectQuickSettingsState(),
            equalizer: collectEqualizerState()
        };
    }

    let lastFlyoutJson = "";
    let sessionRecognizedReported = false;

    function maybeReportRecognizedDevice(prodName) {
        if (sessionRecognizedReported || !isDeviceSessionReady()) {
            return;
        }
        try {
            const sku = localStorage.getItem("sku") || "";
            const modelJson = localStorage.getItem("model") || "";
            const btAddress = localStorage.getItem("btAddress") || "";
            const btName = localStorage.getItem("btDeviceName") || prodName || "";
            if (!sku || !modelJson) {
                return;
            }
            sessionRecognizedReported = true;
            postToHost({
                type: "deviceRecognized",
                bluetoothAddress: btAddress,
                deviceName: btName,
                sku,
                modelBase: typeof modelBase !== "undefined" ? (modelBase || "") : "",
                modelJson
            });
        } catch (_) { }
    }

    function emitLiveStatus() {
        const prodEl = document.getElementById("prod_name");
        const model = prodEl ? (prodEl.textContent || "").replace(/\s+/g, " ").trim() : "";

        let batterySummary = "";
        if (isDeviceSessionReady()) {
            maybeReportRecognizedDevice(model);
            const stereo = parsePercent(readVisibleText("battery-s"));
            const left = parsePercent(readVisibleText("battery-l"));
            const right = parsePercent(readVisibleText("battery-r"));
            const caseBat = parsePercent(readVisibleText("battery-c"));

            const batteryParts = [];
            if (stereo !== null) {
                batteryParts.push(`${stereo}%`);
            } else {
                if (left !== null) batteryParts.push(`${left}% L`);
                if (right !== null) batteryParts.push(`${right}% R`);
                if (caseBat !== null) batteryParts.push(`${caseBat}% CASE`);
            }
            batterySummary = batteryParts.join(" · ");
        }

        if (model) {
            window.earDesktop.setContext(model);
        }
        postToHost({
            type: "deviceStatus",
            model,
            batterySummary
        });

        const state = collectFlyoutState();
        const json = JSON.stringify(state);
        if (json !== lastFlyoutJson) {
            lastFlyoutJson = json;
            postToHost({ type: "flyoutState", state });
        }
    }

    function executeFlyoutCommand(cmd) {
        if (!cmd || !cmd.action) {
            return;
        }
        try {
            switch (cmd.action) {
                case "setAncMode":
                    if (typeof setANC === "function") {
                        const code = cmd.mode === "on" ? 0 : cmd.mode === "transparency" ? 1 : 2;
                        if (typeof lastAncMode !== "undefined") {
                            lastAncMode = cmd.mode;
                        }
                        setANC(code);
                    }
                    break;

                case "setAncStrength":
                    if (typeof setANC === "function") {
                        const code = ({ high: 3, mid: 4, low: 5, adaptive: 6 }[cmd.strength]);
                        if (code !== undefined) {
                            if (typeof lastAncStrength !== "undefined") {
                                lastAncStrength = ({ high: 1, mid: 2, low: 3, adaptive: 4 }[cmd.strength]);
                            }
                            setANC(code);
                        }
                    }
                    break;

                case "toggleBassEnhance":
                    if (typeof setBassEnhance === "function") {
                        const currentlyOn = typeof bassEnhanceEnabled !== "undefined"
                            ? !!bassEnhanceEnabled
                            : (typeof bass_enhance !== "undefined" && bass_enhance[0] === 1);
                        setBassEnhance(currentlyOn ? 0 : 1, 1);
                    }
                    break;

                case "setBassLevel":
                    if (typeof setBassLevel === "function" && typeof cmd.level === "number") {
                        setBassLevel(cmd.level, 1);
                    }
                    break;

                case "toggleInEar": {
                    const el = document.getElementById("in_ear");
                    if (el) el.click();
                    break;
                }

                case "toggleLowLatency": {
                    const el = document.getElementById("low_latency");
                    if (el) el.click();
                    break;
                }

                case "cycleSpatialAudio":
                    if (typeof availableSpatialAudioIndexes === "function" && typeof selectSpatialAudioMode === "function") {
                        const options = availableSpatialAudioIndexes();
                        const current = typeof currentSpatialAudioMode === "number" ? currentSpatialAudioMode : 0;
                        const pos = options.indexOf(current);
                        const next = options[(pos + 1) % options.length];
                        selectSpatialAudioMode(next);
                    }
                    break;

                case "toggleDualConnect": {
                    const el = document.getElementById("dual_connect_enable");
                    if (el) {
                        el.click();
                        if (typeof modelSpecs !== "undefined" && modelSpecs && modelSpecs.dualConnectionReboot) {
                            postToHost({ type: "showMainWindow" });
                        }
                    }
                    break;
                }

                case "toggleDualDevice":
                    if (typeof toggleDualDeviceConnect === "function" && cmd.mac) {
                        toggleDualDeviceConnect(cmd.mac, !!cmd.connect);
                    }
                    break;

                case "refreshDualDevices":
                    if (typeof getDualList === "function") {
                        getDualList();
                    }
                    break;

                case "toggleFindBuds": {
                    const ringC = document.getElementById("ring_button-c");
                    if (ringC) {
                        ringC.click();
                    } else if (typeof ringBuds_UI === "function") {
                        ringBuds_UI();
                    } else if (typeof ringBudLeft === "function") {
                        ringBudLeft();
                    }
                    break;
                }

                case "selectEqMode": {
                    const buttons = document.getElementsByClassName("eq-button");
                    const idx = typeof cmd.index === "number" ? cmd.index : -1;
                    if (idx >= 0 && idx < buttons.length) {
                        buttons[idx].click();
                    }
                    break;
                }
            }
        } finally {
            setTimeout(emitLiveStatus, 60);
        }
    }

    function applyTheme(theme) {
        const normalized = theme === "light" ? "light" : "dark";
        window.__earInitialTheme = normalized;
        document.documentElement.dataset.theme = normalized;

        // Sync active carousel selector dot color with active theme
        const activeDotColor = normalized === "light" ? "#18181b" : "#ffffff";
        const dots = [
            document.getElementById("stage_one_selector_button"),
            document.getElementById("stage_two_selector_button"),
            document.getElementById("stage_three_selector_button")
        ];
        const activeIdx = typeof window.__earCurrentCarouselPage === "number" ? window.__earCurrentCarouselPage : 0;
        dots.forEach((dot, i) => {
            if (dot) {
                dot.style.backgroundColor = i === activeIdx ? activeDotColor : "#6B7280";
            }
        });

        // Update Chart.js EQ graph colors when present
        try {
            if (typeof myChart !== "undefined" && myChart && myChart.data && myChart.data.datasets && myChart.data.datasets[0]) {
                const lineCol = normalized === "light" ? "#18181b" : "#ffffff";
                const tickCol = normalized === "light" ? "#52525b" : "#a1a1aa";
                const gridCol = normalized === "light" ? "rgba(0,0,0,0.08)" : "rgba(255,255,255,0.08)";
                const ds = myChart.data.datasets[0];
                ds.borderColor = lineCol;
                ds.pointBackgroundColor = lineCol;
                ds.pointBorderColor = lineCol;
                if (myChart.options && myChart.options.scales) {
                    const xAxes = myChart.options.scales.xAxes || [];
                    const yAxes = myChart.options.scales.yAxes || [];
                    [...xAxes, ...yAxes].forEach(ax => {
                        if (ax.ticks) ax.ticks.fontColor = tickCol;
                        if (ax.gridLines) ax.gridLines.color = gridCol;
                    });
                }
                myChart.update(0);
            }
        } catch (_) { }
    }

    // Apply initial theme immediately so document paints in correct theme with zero flash
    if (window.__earInitialTheme) {
        applyTheme(window.__earInitialTheme);
    }

    function installFixedCarouselSwitchPage() {
        const page1 = document.getElementById("page_1_container");
        const page2 = document.getElementById("page_2_container");
        if (!page1 || !page2) {
            return;
        }
        const page3 = document.getElementById("page_3_container");

        let fadeOutTimer = null;
        let fadeInTimer = null;
        window.__earCurrentCarouselPage = 0;

        function setPaneVisibility(activeIdx) {
            const pages = page3 ? [page1, page2, page3] : [page1, page2];
            const isLight = document.documentElement.dataset.theme === "light";
            const activeDot = isLight ? "#18181b" : "#ffffff";

            const dots = [
                document.getElementById("stage_one_selector_button"),
                document.getElementById("stage_two_selector_button"),
                document.getElementById("stage_three_selector_button")
            ];
            dots.forEach((dot, i) => {
                if (dot) {
                    dot.style.backgroundColor = i === activeIdx ? activeDot : "#6B7280";
                }
            });

            if (fadeOutTimer) clearTimeout(fadeOutTimer);
            if (fadeInTimer) clearTimeout(fadeInTimer);

            pages.forEach((p, idx) => {
                if (idx !== activeIdx) {
                    p.style.opacity = "0";
                    p.style.pointerEvents = "none";
                }
            });

            fadeOutTimer = setTimeout(() => {
                pages.forEach((p, idx) => {
                    if (idx !== activeIdx) {
                        p.style.zIndex = "-1";
                        p.style.pointerEvents = "none";
                        p.style.opacity = "0";
                    }
                });
                const target = pages[activeIdx];
                if (target) {
                    target.style.zIndex = "1";
                    target.style.pointerEvents = "auto";
                    fadeInTimer = setTimeout(() => {
                        target.style.opacity = "1";
                    }, 35);
                }
            }, 90);
        }

        // Ensure hidden panes cannot leak clicks or overlap initially
        page1.style.pointerEvents = "auto";
        page1.style.opacity = "1";
        page2.style.pointerEvents = "none";
        page2.style.opacity = "0";
        page2.style.zIndex = "-1";
        if (page3) {
            page3.style.pointerEvents = "none";
            page3.style.opacity = "0";
            page3.style.zIndex = "-1";
        }

        window.switchPage = function (page, force = false, legacy = true) {
            const pageCount = page3 ? 3 : 2;
            let current = window.__earCurrentCarouselPage || 0;

            if (legacy) {
                if (current === 1 && page === 1 && !force) {
                    page = 0;
                } else if (current === 0 && page === 0 && !force) {
                    page = 1;
                }
                current = Math.max(0, Math.min(pageCount - 1, Number(page) || 0));
            } else {
                current += (page === "next" ? 1 : -1);
                if (current >= pageCount) current = 0;
                if (current < 0) current = pageCount - 1;
            }

            window.__earCurrentCarouselPage = current;
            if (typeof current_page !== "undefined") {
                try { current_page = current; } catch (_) { }
            }
            setPaneVisibility(current);
        };

        // Allow direct dot navigation too
        const dotMap = [
            ["stage_one_selector", 0],
            ["stage_two_selector", 1],
            ["stage_three_selector", 2]
        ];
        dotMap.forEach(([id, idx]) => {
            const el = document.getElementById(id);
            if (el && (idx < 2 || page3)) {
                el.onclick = () => {
                    window.__earCurrentCarouselPage = idx;
                    setPaneVisibility(idx);
                };
            }
        });
    }

    function applyBrandingFooter() {
        document.title = "Nothing Ear (PC)";
        const sub = document.getElementById("settings_subtitle");
        if (sub && !document.getElementById("mr1124_credit_line")) {
            const credit = document.createElement("div");
            credit.id = "mr1124_credit_line";
            const ver = window.__earAppVersion ? ` · v${window.__earAppVersion}` : "";
            credit.innerHTML = `Developed with <span class="credit-heart">&#9829;</span> by <strong>MR-1124</strong>${ver}`;
            sub.appendChild(credit);
        }
    }

    window.earDesktop = {
        isDesktopHost: true,
        openBluetoothSettings() {
            postToHost({ type: "openBluetoothSettings" });
        },
        openDiagnostics() {
            postToHost({ type: "openDiagnostics" });
        },
        setContext(label) {
            postToHost({ type: "contextChanged", label });
        },
        getFlyoutState() {
            return collectFlyoutState();
        },
        executeFlyoutCommand,
        applyTheme
    };

    function attachDeviceObservers() {
        if (window.__earInitialTheme) {
            applyTheme(window.__earInitialTheme);
        }
        installFixedCarouselSwitchPage();
        applyBrandingFooter();
        emitLiveStatus();

        const prodEl = document.getElementById("prod_name");
        if (!prodEl) {
            return;
        }

        if (typeof MutationObserver !== "undefined") {
            const observer = new MutationObserver(emitLiveStatus);
            observer.observe(document.body, {
                childList: true,
                characterData: true,
                subtree: true,
                attributes: true
            });
        }

        // Catch pure JS-variable updates (like ANC/Bass/Spatial/DualConnect) promptly
        setInterval(emitLiveStatus, 400);
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", attachDeviceObservers);
    } else {
        attachDeviceObservers();
    }
})();
