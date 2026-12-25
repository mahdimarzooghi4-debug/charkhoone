/* Exercise the exact served script in a deterministic DOM boundary. The
 * cross-process smoke performs the real Keycloak form POST separately. */
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const source = fs.readFileSync(0, 'utf8');
function execute({ navigation = 'navigate', legacyType, noForm = false, noButton = false, fallback = false } = {}) {
    const listeners = new Map(), windowListeners = new Map();
    const dataset = {};
    const attributes = {};
    const posts = [];
    const progress = { textContent: 'برای دریافت کد تأیید ادامه دهید.' };
    const initialProgress = progress.textContent;
    const button = { name: 'operation', value: 'send', click: () => submit(button) };
    function submit(submitter) {
        let prevented = false;
        listeners.get('submit')?.({ preventDefault() { prevented = true; } });
        if (!prevented) posts.push({ name: submitter.name, value: submitter.value });
        return !prevented;
    }
    const form = {
        querySelector(selector) {
            if (selector === '[data-otp-progress]') return progress;
            assert.equal(selector, 'button[data-otp-send-button]');
            return noButton ? null : button;
        },
        addEventListener(name, fn) { listeners.set(name, fn); },
        dataset,
        setAttribute(name, val) { attributes[name] = val; },
        removeAttribute(name) { delete attributes[name]; },
    };
    if (!fallback) form.requestSubmit = submit;
    vm.runInNewContext(source, {
        document: { querySelector(selector) { assert.equal(selector, 'form[data-otp-auto-send="true"]'); return noForm ? null : form; } },
        window: { addEventListener(name, fn) { windowListeners.set(name, fn); } },
        performance: legacyType === undefined ? { getEntriesByType(type) { assert.equal(type, 'navigation'); return [{ type: navigation }]; } } : { navigation: { type: legacyType } },
    }, { timeout: 1000 });
    return { posts, submit: () => submit(button), windowListeners, dataset, attributes, progress, initialProgress };
}
const active = execute();
assert.deepEqual(active.posts, [{ name: 'operation', value: 'send' }]);
assert.equal(active.attributes['aria-busy'], 'true');
assert.notEqual(active.progress.textContent, active.initialProgress);
assert.equal(active.submit(), false, 'duplicate click must not send');
active.windowListeners.get('pageshow')({ persisted: true });
assert.equal(active.posts.length, 1, 'history restore must not auto-send');
assert.equal(active.attributes['aria-busy'], undefined);
assert.equal(active.progress.textContent, active.initialProgress);
for (const options of [{ fallback: true }, { legacyType: 0 }]) {
    assert.deepEqual(execute(options).posts, [{ name: 'operation', value: 'send' }]);
}
for (const options of [{ navigation: 'reload' }, { navigation: 'back_forward' }, { legacyType: 1 }, { legacyType: 2 }, { noForm: true }, { noButton: true }]) {
    assert.deepEqual(execute(options).posts, []);
}
console.log('PASS: served customer OTP continuation submits one bound POST, preserves operation=send, excludes reload/history/unmarked forms');
