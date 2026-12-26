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

test('partner username-password presentation is a separately bound exact-client provider',()=>{
  const base=new URL('../../deploy/keycloak/otp-spi/src/main/',import.meta.url);
  const java=readFileSync(new URL('java/ir/charkhoone/identity/BankUsernamePasswordForm.java',base),'utf8');
  const staff=readFileSync(new URL('java/ir/charkhoone/identity/StaffInitialPasswordFlow.java',base),'utf8');
  const build=readFileSync(new URL('./build-otp-provider.sh',import.meta.url),'utf8');
  assert.match(java,/CLIENT = "charkhoone-bank-web"/);
  assert.match(java,/extends UsernamePasswordForm/);
  assert.match(java,/super\.authenticate\(c\)/);
  assert.match(java,/super\.action\(c\)/);
  assert.match(java,/if \(!partner\(c\)\) \{ c\.failure/);
  assert.match(java,/case "charkhoone-organization-web" -> "organization-manager"/);
  assert.match(java,/case "charkhoone-brokerage-web" -> "brokerage-manager"/);
  assert.match(java,/case CLIENT -> "bank-manager"/);
  assert.match(java,/StaffInitialPasswordFlow\.active\(c\)\) \{ StaffInitialPasswordFlow\.action\(c\); return; \}/);
  assert.match(java,/StaffInitialPasswordFlow\.enabled\(c\.getRealm\(\), c\.getAuthenticationSession\(\)\)/);
  assert.match(java,/StaffInitialPasswordFlow\.begin\(c\)/);
  assert.match(java,/!isConditionalPasskeysEnabled\(c\.getUser\(\)\)/);
  assert.match(java,/fields\.containsKey\("username"\) \|\| fields\.containsKey\("password"\)/);
  assert.doesNotMatch(java,/\.success\(|\.setUser\(|\.setEnabled\(|\.grantRole\(|\.updateCredential\(/);
  assert.match(staff,/BankUsernamePasswordForm\.partner\(c\)/);
  assert.match(staff,/form\.createForm\("charkhoone-bank-staff\.ftl"\)/);
  assert.match(staff,/form\.createForm\("charkhoone-otp-login\.ftl"\)/);
  assert.match(build,/BankUsernamePasswordForm\$Factory/);
});

test('bank templates use the existing Keycloak form action and exact staff operations',()=>{
  const base=new URL('../../deploy/keycloak/otp-spi/src/main/resources/theme-resources/',import.meta.url);
  const login=readFileSync(new URL('templates/charkhoone-bank-login.ftl',base),'utf8');
  const staff=readFileSync(new URL('templates/charkhoone-bank-staff.ftl',base),'utf8');
  const layout=readFileSync(new URL('templates/charkhoone-bank-layout.ftl',base),'utf8');
  const css=readFileSync(new URL('resources/charkhoone-otp/bank.css',base),'utf8');
  const forms=[...login.matchAll(/<form[^>]*>([\s\S]*?)<\/form>/g)].map(x=>x[1]);
  assert.equal(forms.length,2);
  assert.match(forms[0],/name="username" type="text" autocomplete="username"/);
  assert.match(forms[0],/name="password" type="password" autocomplete="current-password"/);
  assert.doesNotMatch(forms[0],/staff-initial-password/);
  assert.match(forms[1],/name="operation" value="staff-initial-password"/);
  assert.doesNotMatch(forms[1],/name="username"|name="password"/);
  assert.match(login,/bankSetupEnabled\?\? && bankSetupEnabled/);
  for (const src of [login,staff]) {
    assert.ok([...src.matchAll(/<form[^>]*>/g)].every(x=>x[0].includes('method="post" action="${url.loginAction}"')));
    assert.doesNotMatch(src,/data-otp-auto-send|<script|<iframe/);
    assert.match(src,/auto_esc=true/);
  }
  assert.deepEqual([...staff.matchAll(/name="operation" value="([^"]+)"/g)].map(x=>x[1]),['identify','send','verify','resend','set-password','finish-password']);
  assert.match(staff,/name="code" type="text" inputmode="numeric" autocomplete="one-time-code" maxlength="6"/);
  for (const name of ['password-new','password-confirm']) assert.ok(staff.includes('name="'+name+'" type="password" autocomplete="new-password"'));
  assert.match(staff,/staff-password-confirmed[\s\S]*حساب شما هنوز فعال نیست/);
  assert.match(layout,/wordmark\.png/);
  assert.match(layout,/پنل \$\{partner\}/);
  assert.match(login,/partner=panel/);
  assert.match(staff,/partner=\(partnerLabel!"بانک"\)/);
  assert.match(layout,/bank\.css\?v=1/);
  assert.match(css,/grid-template-columns:minmax\(0,44%\) minmax\(0,56%\)/);
});

test('initial staff proof uses the same configured SMS.ir OTP transport',()=>{
  const base=new URL('../../',import.meta.url);
  const bridge=readFileSync(new URL('deploy/keycloak/otp-spi/src/main/java/ir/charkhoone/identity/OtpBridgeClient.java',base),'utf8');
  const runtime=readFileSync(new URL('src/Charkhoone.Api/Identity/OtpRegistrationRuntime.cs',base),'utf8');
  const delivery=readFileSync(new URL('src/Charkhoone.Infrastructure/IdentityMessaging/OtpDeliveryCoordinator.cs',base),'utf8');
  const transport=readFileSync(new URL('src/Charkhoone.Infrastructure/IdentityMessaging/SmsIrOtpTransport.cs',base),'utf8');
  assert.match(bridge,/Receipt sendStaffInitialPassword[\s\S]*?"InitialPassword", id, revision, null/);
  assert.match(runtime,/IOtpSmsTransport>\(\) is not SmsIrOtpTransport/);
  assert.match(delivery,/transport\.SendAsync\(challenge\.Binding\.Mobile, issued\.Code, ct\)/);
  assert.match(transport,/IdentityMessaging:SmsIr:TemplateId/);
});

test('bank setup localizes only mobile and code with caret, paste, autofill and no submission', () => {
  const base=new URL('../../deploy/keycloak/otp-spi/src/main/resources/theme-resources/',import.meta.url);
  const localizer=readFileSync(new URL('resources/charkhoone-otp/bank-digits.js',base),'utf8');
  const layout=readFileSync(new URL('templates/charkhoone-bank-layout.ftl',base),'utf8');
  assert.match(layout, /<#if step gt 0><script defer src="\$\{url.resourcesPath\}\/charkhoone-otp\/bank-digits\.js\?v=1"><\/script><\/#if>/);
  function field(value) {
    const events={};
    return {value,selectionStart:2,selectionEnd:3,events,addEventListener(k,v){events[k]=v;},setSelectionRange(s,e){this.selectionStart=s;this.selectionEnd=e;}};
  }
  const mobile=field('0912٩۸76543'), code=field('12٣۴56'), username=field('bank123'), password=field('password123');
  const byId={'staff-mobile':mobile,'staff-code':code,'staff-username':username,'staff-password-new':password};
  const windowEvents={};
  vm.runInNewContext(localizer,{document:{getElementById(id){return byId[id];}},window:{addEventListener(k,v){windowEvents[k]=v;}}});
  assert.equal(mobile.value,'۰۹۱۲۹۸۷۶۵۴۳');assert.equal(code.value,'۱۲۳۴۵۶');
  assert.equal(mobile.selectionStart,2);assert.equal(mobile.selectionEnd,3);
  assert.equal(username.value,'bank123');assert.equal(password.value,'password123');
  mobile.value='09123456789';mobile.events.input({isComposing:false});assert.equal(mobile.value,'۰۹۱۲۳۴۵۶۷۸۹');
  code.value='123456';code.events.change();assert.equal(code.value,'۱۲۳۴۵۶');
  code.value='456789';code.events.input({isComposing:true});assert.equal(code.value,'456789');
  code.events.compositionend();assert.equal(code.value,'۴۵۶۷۸۹');
  code.value='654321';windowEvents.pageshow();assert.equal(code.value,'۶۵۴۳۲۱');
  vm.runInNewContext(localizer,{document:{getElementById(){return null;}},window:{addEventListener(){}}});
  assert.doesNotMatch(localizer,/fetch\(|requestSubmit\(|\.submit\(/);
});
