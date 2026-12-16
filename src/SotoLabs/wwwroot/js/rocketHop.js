// Drives the Rocket Hop game loop. The game itself lives in C#; this module only
// forwards animation frames and keyboard input to .NET.

const thrustKeys = new Set(["Space", "ArrowUp", "KeyW"]);

export function start(element, dotNet) {
    let running = true;
    let last = null;

    const frame = timestamp => {
        if (!running) return;
        const delta = last === null ? 0 : (timestamp - last) / 1000;
        last = timestamp;
        dotNet.invokeMethod("Tick", delta);
        requestAnimationFrame(frame);
    };

    // Handled here rather than in Razor so only game keys have their default
    // action (page scrolling) cancelled and Tab still moves focus.
    const onKeyDown = e => {
        if (!thrustKeys.has(e.code)) return;
        e.preventDefault();
        if (!e.repeat) dotNet.invokeMethod("Thrust");
    };

    element.addEventListener("keydown", onKeyDown);
    element.focus();
    requestAnimationFrame(frame);

    return {
        stop() {
            running = false;
            element.removeEventListener("keydown", onKeyDown);
        }
    };
}

export function loadBest(key) {
    return Number(localStorage.getItem(key)) || 0;
}

export function saveBest(key, value) {
    localStorage.setItem(key, String(value));
}
