import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import vm from 'node:vm';

// Exercise the exact client script shipped in the provider JAR, without an SMS,
// credentials, an auth session, or a call to a production endpoint.
const source = readFileSync(new URL('../../deploy/keycloak/otp-spi/src/main/resources/theme-resources/resources/charkhoone-otp/auto-send.js', import.meta.url), 'utf8');

function run({ navigation = 'navigate', marker = true, modern = true } = {}) {
  const events = {}, windowEvents = {}, attrs = {}, progress = { textContent: 'fallback' };
  let sent = 0;
  const submit = (submitter) => {
    assert.equal(submitter.name, 'operation');
    assert.equal(submitter.value, 'send');
    let prevented = false;
    events.submit?.({ preventDefault() { prevented = true; } });
    if (!prevented) sent++;
  };
  const button = { name:'operation', value:'send', click: () => submit(button) };
  const form = {
    dataset:{},
    querySelector(v) { return v === '[data-otp-progress]' ? progress : button; },
    addEventListener(k,v) { events[k]=v; }, setAttribute(k,v) { attrs[k]=v; }, removeAttribute(k) { delete attrs[k]; },
    ...(modern ? { requestSubmit: submit } : {})
  };
  vm.runInNewContext(source, {
    document: { querySelector(selector) { assert.equal(selector,'form[data-otp-auto-send="true"]'); return marker ? form : null; } },
    window:{ addEventListener(k,v) { windowEvents[k]=v; } },
    performance:{ getEntriesByType() { return [{type:navigation}]; } }
  });
  return { sent:()=>sent, form, attrs, progress, click:()=>submit(button), restore:()=>windowEvents.pageshow?.({persisted:true}) };
}

test('new customer start sends the existing POST exactly once and progress replaces fallback',()=>{
  const page=run(); assert.equal(page.sent(),1); assert.equal(page.form.dataset.otpPosting,'true');
  assert.equal(page.attrs['aria-busy'],'true'); assert.match(page.progress.textContent,/در حال آماده‌سازی/);
  page.click(); assert.equal(page.sent(),1);
});
test('no explicit customer marker means no automatic request',()=>assert.equal(run({marker:false}).sent(),0));
test('reload/history never auto-send; original manual action remains',()=>{
  for(const navigation of ['reload','back_forward']) {
    const page=run({navigation}); assert.equal(page.sent(),0); assert.equal(page.form.dataset.otpPosting,undefined);
    assert.equal(page.progress.textContent,'fallback'); page.click(); assert.equal(page.sent(),1);
  }
});
test('history restoration resets progress without automatic POST',()=>{
  const page=run(); page.restore(); assert.equal(page.sent(),1); assert.equal(page.form.dataset.otpPosting,undefined);
  assert.equal(page.progress.textContent,'fallback'); assert.equal(page.attrs['aria-busy'],undefined);
});
test('older supported browser submits the named button rather than dropping operation=send',()=>assert.equal(run({modern:false}).sent(),1));
