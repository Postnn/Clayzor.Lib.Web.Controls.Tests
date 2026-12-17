import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";

const code = readFileSync(new URL("../../src/Clayzor.Lib.Web.Controls/wwwroot/js/clayTooltipViewport.js", import.meta.url), "utf8");
const handlers = {};
let visible;
runInNewContext(code, {
    document: {
        addEventListener(name, callback) { handlers[name] = callback; },
        body: { appendChild(el) { visible = el; } },
        documentElement: { clientWidth: 1024 },
        createElement() {
            return { style: {}, offsetWidth: 200, offsetHeight: 24, setAttribute() {}, remove() { visible = null; } };
        }
    },
    setTimeout(callback) { callback(); }, clearTimeout() {},
    window: { addEventListener() {}, innerHeight: 600 },
    MutationObserver: class { observe() {} },
    getComputedStyle: el => ({ textOverflow: el.ellipsis ? "ellipsis" : "clip" })
});

function element(properties = {}) {
    const attrs = new Map();
    return {
        isConnected: true, clientHeight: 20, scrollHeight: 20, scrollWidth: 150, clientWidth: 100,
        innerText: "Полная подпись", ellipsis: true,
        getBoundingClientRect() { return { left: 20, top: 0, bottom: 20 }; },
        getAttribute: name => attrs.get(name), hasAttribute: name => attrs.has(name),
        setAttribute: (name, value) => attrs.set(name, value),
        matches(selector) { return selector === ".clay-select-button" ? this.button : this.input && selector.includes("input"); },
        closest(selector) { return selector === ".clay-select-field" ? this.field : this.sensitive && selector.includes("password"); },
        contains(el) { return el === this; }, querySelector() { return null; }, ...properties
    };
}

test("Подпись узла целиком, включая код, и расширение панели", () => {
    const caption = element({innerText: "(184) доллар США"});
    caption.setAttribute("data-clay-tree-caption", "");
    const code = element({scrollWidth: 30, parentElement: caption});
    handlers.pointerover({target: code});
    assert.equal(visible.textContent, caption.innerText);
    caption.clientWidth = 200;
    handlers.pointerover({target: code});
    assert.ok(!visible);
});

test("Изменения значения и защита чувствительных полей", () => {
    const target = element({input: true, value: "Очень длинное значение"});
    handlers.focusin({target});
    assert.equal(visible.textContent, target.value);
    target.value = "Другое длинное значение";
    handlers.input({target});
    assert.ok(!visible);
    handlers.pointerover({target});
    assert.equal(visible.textContent, target.value);
    target.sensitive = true;
    handlers.pointerover({target});
    assert.ok(!visible);
});

test("Кнопка выбора показывает обрезанное значение или название действия", () => {
    const input = element({input: true, value: "Полное название"});
    const target = element({button: true, field: { querySelector: () => input }});
    target.setAttribute("aria-label", "Открыть список");
    handlers.pointerover({target});
    assert.equal(visible.textContent, input.value);
    input.scrollWidth = 50;
    handlers.pointerover({target});
    assert.equal(visible.textContent, "Открыть список");
    handlers.pointerout({target, relatedTarget: null});
    assert.ok(!visible);
});

test("Существующая подсказка и полностью видимое значение остаются без изменений", () => {
    const target = element();
    target.setAttribute("title", "Описание действия");
    handlers.pointerover({target});
    assert.equal(target.getAttribute("title"), "Описание действия");
    assert.ok(!visible);
    handlers.pointerover({target: element({scrollWidth: 50})});
    assert.ok(!visible);
});
