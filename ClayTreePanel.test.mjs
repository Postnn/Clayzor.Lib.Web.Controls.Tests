import assert from "node:assert/strict";
import { test } from "node:test";
import { attach, detach } from "../../src/Clayzor.Lib.Web.Controls/wwwroot/js/clayTreePanel.js";

class Element extends EventTarget {
    attributes = new Map();
    styles = new Map();
    style = {
        setProperty: (name, value) => this.styles.set(name, value),
        removeProperty: name => this.styles.delete(name),
    };

    setAttribute(name, value) { this.attributes.set(name, value); }
    getClientRects() { return [{}]; }
    setPointerCapture(id) { this.captured = id; }
    focus() { }
    emit(type, data) {
        const event = Object.assign(new Event(type, { cancelable: true }), data);
        this.dispatchEvent(event);
        return event;
    }
}

class Observer {
    constructor(update) { this.update = update; }
    observe(target) { target.reportResize = this.update; }
    disconnect() { }
}

globalThis.ResizeObserver = Observer;

test("the splitter resizes the tree, preserves reading space and supports keyboard reset", () => {
    const layout = new Element();
    const pane = new Element();
    const separator = new Element();
    const widthProperty = "--clay-tree-pane-width";
    let available = 1000;
    layout.getBoundingClientRect = () => ({ left: 20, width: available });
    pane.getBoundingClientRect = () => ({ width: parseInt(layout.styles.get(widthProperty) ?? "270", 10) });
    separator.getBoundingClientRect = () => ({ width: 12 });
    separator.offsetWidth = 12;

    attach(layout, pane, separator);
    assert.equal(separator.attributes.get("aria-valuenow"), "27");
    separator.emit("pointerdown", { button: 0, pointerId: 7 });
    assert.equal(separator.captured, 7);
    separator.emit("pointermove", { pointerId: 7, clientX: 526 });
    assert.equal(layout.styles.get(widthProperty), "500px");
    separator.emit("pointermove", { pointerId: 7, clientX: 950 });
    assert.equal(layout.styles.get(widthProperty), "748px");
    separator.emit("lostpointercapture", { pointerId: 7 });
    separator.emit("pointermove", { pointerId: 7, clientX: 300 });
    assert.equal(layout.styles.get(widthProperty), "748px");
    assert.ok(separator.emit("keydown", { key: "Home" }).defaultPrevented);
    assert.equal(layout.styles.get(widthProperty), "208px");
    separator.emit("keydown", { key: "ArrowRight" });
    assert.equal(layout.styles.get(widthProperty), "224px");
    separator.emit("keydown", { key: "End" });
    available = 700;
    layout.reportResize();
    assert.equal(layout.styles.get(widthProperty), "448px");
    separator.emit("keydown", { key: "Enter" });
    assert.equal(layout.styles.has(widthProperty), false);

    detach(layout);
    assert.equal(separator.emit("keydown", { key: "End" }).defaultPrevented, false);
});
