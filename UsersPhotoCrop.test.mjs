import assert from "node:assert/strict";
import { test } from "node:test";
import { start, cancel, selection } from "../../src/Kesco.App.Web.Users/wwwroot/js/photoCrop.js";

function fixture(scale) {
    const image = {
        complete: true, naturalWidth: 300, naturalHeight: 400,
        getBoundingClientRect: () => ({ left: 10, top: 20, width: 300 * scale, height: 400 * scale })
    };
    const square = { style: {}, dataset: {} };
    const frame = Object.assign(new EventTarget(), {
        dataset: {},
        querySelector: selector => selector === "img" ? image : square,
        classList: { add() {}, remove() {} },
        focus() {}, removeAttribute() {}, setPointerCapture() {}, hasPointerCapture: () => true
    });
    function pointer(type, target, x, y) {
        const event = Object.assign(new Event(type), {
            pointerId: 1, isPrimary: true, button: 0,
            clientX: 10 + x * scale, clientY: 20 + y * scale
        });
        Object.defineProperty(event, "target", { value: target });
        frame.dispatchEvent(event);
    }
    function drag(target, x, y, endX, endY) {
        pointer("pointerdown", target, x, y);
        pointer("pointermove", target, endX, endY);
        pointer("pointerup", target, endX, endY);
    }
    start(frame);
    return { frame, square, image, drag, pointer };
}

for (const scale of [0.5, 1, 1.5]) {
    test("move the square without resizing, scale " + scale, () => {
        const { frame, square, drag } = fixture(scale);
        const initial = selection(frame);
        drag(square, 120, 110, 135, 110);
        assert.deepEqual(selection(frame), { ...initial, x: initial.x + 15 });
        drag(square, 140, 110, 140, 140);
        assert.equal(selection(frame).y, initial.y + 30);
        drag(square, 140, 140, 500, 600);
        assert.deepEqual(selection(frame), { ...initial, x: 300 - initial.side, y: 400 - initial.side });
        drag(square, 200, 300, -20, -20);
        assert.deepEqual(selection(frame), { ...initial, x: 0, y: 0 });
    });
}

test("all four handles keep the opposite corner fixed", () => {
    for (const corner of ["nw", "ne", "sw", "se"]) {
        const { frame, drag } = fixture(1);
        const { x, y, side } = selection(frame);
        const left = corner.includes("w"), top = corner.includes("n");
        const a = left ? x : x + side;
        const b = top ? y : y + side;
        drag({ dataset: { corner } }, a, b, a + (left ? 20 : -20), b + (top ? 20 : -20));
        assert.deepEqual(selection(frame), { width: 300, height: 400, x: left ? x + 20 : x,
            y: top ? y + 20 : y, side: side - 20 });
    }
});

test("draw outside, end drag and reset on cancel", () => {
    const { frame, image, square, drag, pointer } = fixture(1);
    const initial = selection(frame);
    drag(image, 300, 400, 150, 250);
    pointer("pointermove", square, 80, 90);
    assert.deepEqual(selection(frame), { width: 300, height: 400, x: 150, y: 250, side: 150 });
    cancel(frame);
    assert.equal(square.hidden, true);
    start(frame);
    assert.deepEqual(selection(frame), initial);
});
