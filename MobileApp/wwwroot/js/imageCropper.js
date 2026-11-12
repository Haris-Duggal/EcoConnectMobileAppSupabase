/**
 * EcoConnect 3:4 Image Cropper Utility
 * Provides touch-friendly, responsive fixed 3:4 aspect ratio image cropping.
 */
window.ecoImageCropper = (function () {
    let baseImg = null;
    let canvas = null;
    let ctx = null;
    let vw = 360;
    let vh = 480; // 3:4 ratio: 360 / 480 = 0.75
    let baseW = 360;
    let baseH = 480;
    let zoom = 1.0;
    let panX = 0;
    let panY = 0;

    const activePointers = new Map();
    let lastPointerX = 0;
    let lastPointerY = 0;
    let initialPinchDist = null;
    let initialZoom = 1.0;
    let onZoomChangedCallback = null;

    function calculateBaseSize() {
        if (!baseImg) return;
        const imgRatio = baseImg.width / baseImg.height;
        const targetRatio = vw / vh; // 0.75

        if (imgRatio >= targetRatio) {
            // Image is wider than 3:4 -> fit height, let width overflow
            baseH = vh;
            baseW = vh * imgRatio;
        } else {
            // Image is taller than 3:4 -> fit width, let height overflow
            baseW = vw;
            baseH = vw / imgRatio;
        }
    }

    function clampPan() {
        const drawW = baseW * zoom;
        const drawH = baseH * zoom;

        const maxPanX = Math.max(0, (drawW - vw) / 2);
        const maxPanY = Math.max(0, (drawH - vh) / 2);

        panX = Math.min(maxPanX, Math.max(-maxPanX, panX));
        panY = Math.min(maxPanY, Math.max(-maxPanY, panY));
    }

    function render() {
        if (!ctx || !baseImg) return;

        clampPan();

        const drawW = baseW * zoom;
        const drawH = baseH * zoom;
        const x = (vw - drawW) / 2 + panX;
        const y = (vh - drawH) / 2 + panY;

        ctx.clearRect(0, 0, vw, vh);
        ctx.drawImage(baseImg, x, y, drawW, drawH);
    }

    function handlePointerDown(e) {
        if (!canvas) return;
        canvas.setPointerCapture(e.pointerId);
        activePointers.set(e.pointerId, { x: e.clientX, y: e.clientY });

        if (activePointers.size === 1) {
            lastPointerX = e.clientX;
            lastPointerY = e.clientY;
            initialPinchDist = null;
        } else if (activePointers.size === 2) {
            const pts = Array.from(activePointers.values());
            initialPinchDist = Math.hypot(pts[0].x - pts[1].x, pts[0].y - pts[1].y);
            initialZoom = zoom;
        }
    }

    function handlePointerMove(e) {
        if (!activePointers.has(e.pointerId)) return;
        activePointers.set(e.pointerId, { x: e.clientX, y: e.clientY });

        if (activePointers.size === 1) {
            const dx = e.clientX - lastPointerX;
            const dy = e.clientY - lastPointerY;
            lastPointerX = e.clientX;
            lastPointerY = e.clientY;

            panX += dx;
            panY += dy;
            render();
        } else if (activePointers.size === 2 && initialPinchDist) {
            const pts = Array.from(activePointers.values());
            const currentDist = Math.hypot(pts[0].x - pts[1].x, pts[0].y - pts[1].y);
            const factor = currentDist / initialPinchDist;
            zoom = Math.min(3.5, Math.max(1.0, initialZoom * factor));
            render();
            if (onZoomChangedCallback) {
                onZoomChangedCallback(zoom);
            }
        }
    }

    function handlePointerUp(e) {
        activePointers.delete(e.pointerId);
        if (canvas && canvas.hasPointerCapture(e.pointerId)) {
            canvas.releasePointerCapture(e.pointerId);
        }
        if (activePointers.size === 1) {
            const pt = activePointers.values().next().value;
            lastPointerX = pt.x;
            lastPointerY = pt.y;
            initialPinchDist = null;
        } else if (activePointers.size === 0) {
            initialPinchDist = null;
        }
    }

    return {
        init: function (canvasId, imageSrc, dotNetHelper) {
            canvas = document.getElementById(canvasId);
            if (!canvas) {
                console.error("Canvas element not found: " + canvasId);
                return;
            }

            vw = canvas.width || 360;
            vh = canvas.height || 480;
            ctx = canvas.getContext('2d');

            canvas.onpointerdown = handlePointerDown;
            canvas.onpointermove = handlePointerMove;
            canvas.onpointerup = handlePointerUp;
            canvas.onpointercancel = handlePointerUp;

            if (dotNetHelper) {
                onZoomChangedCallback = function (newZoom) {
                    dotNetHelper.invokeMethodAsync('OnJsZoomUpdated', newZoom);
                };
            }

            zoom = 1.0;
            panX = 0;
            panY = 0;
            activePointers.clear();

            const img = new Image();
            img.crossOrigin = "anonymous";
            img.onload = function () {
                baseImg = img;
                calculateBaseSize();
                render();
            };
            img.src = imageSrc;
        },

        setZoom: function (newZoom) {
            zoom = Math.min(3.5, Math.max(1.0, parseFloat(newZoom) || 1.0));
            render();
        },

        rotate90: function () {
            if (!baseImg) return;
            const offscreen = document.createElement('canvas');
            offscreen.width = baseImg.height;
            offscreen.height = baseImg.width;
            const octx = offscreen.getContext('2d');
            octx.translate(offscreen.width / 2, offscreen.height / 2);
            octx.rotate(90 * Math.PI / 180);
            octx.drawImage(baseImg, -baseImg.width / 2, -baseImg.height / 2);

            baseImg = offscreen;
            zoom = 1.0;
            panX = 0;
            panY = 0;
            calculateBaseSize();
            render();
            if (onZoomChangedCallback) {
                onZoomChangedCallback(1.0);
            }
        },

        reset: function () {
            zoom = 1.0;
            panX = 0;
            panY = 0;
            render();
            if (onZoomChangedCallback) {
                onZoomChangedCallback(1.0);
            }
        },

        getCroppedDataUrl: function (outputWidth, outputHeight) {
            if (!baseImg) return null;

            outputWidth = outputWidth || 1080;
            outputHeight = outputHeight || 1440; // 3:4 ratio

            const drawW = baseW * zoom;
            const drawH = baseH * zoom;
            const x = (vw - drawW) / 2 + panX;
            const y = (vh - drawH) / 2 + panY;

            // Map viewport to baseImg coordinates
            const scaleFactor = baseImg.width / drawW;
            const sx = Math.max(0, -x * scaleFactor);
            const sy = Math.max(0, -y * scaleFactor);
            const sw = Math.min(baseImg.width - sx, vw * scaleFactor);
            const sh = Math.min(baseImg.height - sy, vh * scaleFactor);

            const outCanvas = document.createElement('canvas');
            outCanvas.width = outputWidth;
            outCanvas.height = outputHeight;
            const outCtx = outCanvas.getContext('2d');

            outCtx.imageSmoothingEnabled = true;
            outCtx.imageSmoothingQuality = 'high';
            outCtx.drawImage(baseImg, sx, sy, sw, sh, 0, 0, outputWidth, outputHeight);

            return outCanvas.toDataURL('image/jpeg', 0.92);
        },

        destroy: function () {
            if (canvas) {
                canvas.onpointerdown = null;
                canvas.onpointermove = null;
                canvas.onpointerup = null;
                canvas.onpointercancel = null;
            }
            baseImg = null;
            canvas = null;
            ctx = null;
            activePointers.clear();
            onZoomChangedCallback = null;
        }
    };
})();
