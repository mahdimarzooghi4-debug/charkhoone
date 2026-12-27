import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { NativeOtpAttempt, asciiDigits, nativeOtpEndpoint } from '../src/auth/nativeOtp.ts';

const issuer = new URL('https://auth.example.invalid/realms/charkhoone');
const endpoint = nativeOtpEndpoint(issuer).toString();
const state = 's'.repeat(43), challenge = 'p'.repeat(43);
const reply = (data, overrides={}) => ({ok:true,url:endpoint,redirected:false,json:async()=>data,...overrides});
const prompt = (step, n) => ({step,auth_session:String(n).repeat(43),message:''});

test('native OTP login uses only first-party challenge and standard code exchange', async()=>{
 const calls=[]; const replies=[prompt('phone',1),prompt('start',2),prompt('code',3),{code:'issuer-code',state}];
 const exchanged=[];
 const attempt = new NativeOtpAttempt(issuer,state,challenge,async(u,i)=>{calls.push([u,i,new URLSearchParams(i.body)]);return reply(replies.shift())},async c=>exchanged.push(c));
 assert.equal((await attempt.start()).step,'phone');
 assert.equal((await attempt.advance('identify',asciiDigits('۰۹۱۲٣۴۵۶۷۸۹'))).step,'start');
 assert.equal((await attempt.advance('send')).step,'code');
 assert.equal(await attempt.advance('verify','123456'),null);
 assert.deepEqual(exchanged,['issuer-code']);
 assert.equal(calls[0][2].get('code_challenge'),challenge);
 assert.equal(calls[1][2].get('mobile'),'09123456789');
 assert.equal(calls[3][2].get('code'),'123456');
 assert.ok(calls.every(([u,i])=>u===endpoint&&i.redirect==='error'&&i.credentials==='omit'));
 await assert.rejects(attempt.advance('verify','123456'));
});
test('registration reuses issuer-driven stages, including committed finish',async()=>{
 const responses=[prompt('phone',1),prompt('registration-phone',2),prompt('registration-start',3),prompt('registration-code',4),prompt('registration-created',5),{code:'registered',state}];
 let code;
 const a=new NativeOtpAttempt(issuer,state,challenge,async()=>reply(responses.shift()),async c=>{code=c});
 await a.start(); await a.advance('register'); await a.advance('identify','09123456789'); await a.advance('send');
 assert.equal((await a.advance('verify','123456')).step,'registration-created');
 assert.equal(code,undefined);
 assert.equal(await a.advance('finish'),null); assert.equal(code,'registered');
});
test('invalid inputs, skipped steps, redirect, repeated handle and forged state fail closed',async()=>{
 let count=0, exchanged=0;
 const a=new NativeOtpAttempt(issuer,state,challenge,async()=>{count++;return reply(prompt('phone',1))},async()=>exchanged++);
 await a.start(); await assert.rejects(a.advance('verify','123456')); await assert.rejects(a.advance('identify','0123')); assert.equal(count,1);
 await assert.rejects(a.advance('identify','09123456789')); // same continuation is rejected
 await assert.rejects(a.advance('identify','09123456789')); assert.equal(count,2); assert.equal(exchanged,0);
 for(const overrides of [{redirected:true},{url:'https://wrong.example/'},{ok:false}]) {
  const b=new NativeOtpAttempt(issuer,state,challenge,async()=>reply(prompt('phone',1),overrides),async()=>exchanged++);
  await assert.rejects(b.start());
 }
 const replies=[prompt('phone',1),prompt('start',2),prompt('code',3),{code:'forged',state:'x'}];
 const c=new NativeOtpAttempt(issuer,state,challenge,async()=>reply(replies.shift()),async()=>exchanged++);
 await c.start(); await c.advance('identify','09123456789'); await c.advance('send');
 await assert.rejects(c.advance('verify','123456')); assert.equal(exchanged,0);
 assert.throws(()=>nativeOtpEndpoint(new URL('https://example.invalid/evil')));
});
test('ambiguous continuation cannot be automatically replayed and cancellation blocks persistence',async()=>{
 let release;
 const a=new NativeOtpAttempt(issuer,state,challenge,async()=>reply(prompt('phone',1)),async()=>assert.fail());
 await a.start(); a.cancel(); await assert.rejects(a.advance('identify','09123456789'));
 const b=new NativeOtpAttempt(issuer,state,challenge,()=>new Promise(r=>{release=r}),async()=>assert.fail());
 const p=b.start(); b.cancel(); release(reply(prompt('phone',1))); await assert.rejects(p);
});

test('native build is opted in and legal headers place back on left and brand on right',()=>{
 const login=readFileSync(new URL('../app/(auth)/login.tsx',import.meta.url),'utf8');
 const form=readFileSync(new URL('../src/components/NativeOtpForm.tsx',import.meta.url),'utf8');
 const legal=readFileSync(new URL('../src/components/LegalDocumentScreen.tsx',import.meta.url),'utf8');
 assert.match(login,/if \(nativeOtpEnabled && nativePhone\) return <NativeOtpForm/);
 assert.match(login,/nativeOtpEnabled \? \(\) => setNativePhone\(true\) : beginSignIn/);
 assert.match(form,/Array.from\(\{length:6\}/);
 assert.doesNotMatch(form,/WebBrowser|promptAsync|WebView/);
 assert.match(form,/autoComplete="sms-otp"/);
 assert.ok(legal.indexOf('accessibilityLabel="بازگشت"') < legal.indexOf('<BrandLogo variant="header"'));
 assert.match(legal,/direction: "ltr"/);
});

test('native SMS input is behind the opaque six-box display even on autofill',()=>{
 const form=readFileSync(new URL('../src/components/NativeOtpForm.tsx',import.meta.url),'utf8');
 assert.ok(form.indexOf('<TextInput ref={codeInput}') < form.indexOf('<View pointerEvents="none"'));
 assert.match(form,/codeRow: \{ position:"relative", zIndex:1, width:"100%", backgroundColor:colors.primary/);
 assert.match(form,/codeInput: \{ position:"absolute", zIndex:0/);
 assert.match(form,/autoComplete="sms-otp" textContentType="oneTimeCode" importantForAutofill="yes"/);
 assert.match(form,/accessible=\{false\} accessibilityRole="none" style=\{styles.codeWrap\}/);
 assert.match(form,/nativeAdvance\("verify", code\)/);
});

test('native Retriever is scoped to the issuer send/resend and does not auto-submit OTP',()=>{
 const form=readFileSync(new URL('../src/components/NativeOtpForm.tsx',import.meta.url),'utf8');
 const bridge=readFileSync(new URL('../src/auth/smsRetriever.ts',import.meta.url),'utf8');
 const native=readFileSync(new URL('../modules/charkhoone-sms-retriever/android/src/main/java/ir/charkhoone/smsretriever/CharkhooneSmsRetrieverModule.kt',import.meta.url),'utf8');
 const manifest=readFileSync(new URL('../modules/charkhoone-sms-retriever/android/src/main/AndroidManifest.xml',import.meta.url),'utf8');
 assert.match(form,/await prepareSms\(\);\s*return nativeAdvance\("send"\)/);
 assert.match(form,/await prepareSms\(\); return nativeAdvance\("resend"\)/);
 assert.match(form,/current.id !== event.id/);
 assert.match(form,/setCode\(previous => previous \|\| event.code\)/);
 assert.match(form,/subscription\?\.remove\(\); clearSms\(\); nativeCancel\(\)/);
 assert.match(bridge,/requireOptionalNativeModule/);
 assert.match(native,/SmsRetriever.SEND_PERMISSION/);
 assert.match(native,/startSmsRetriever\(\)/);
 assert.doesNotMatch(manifest,/READ_SMS|RECEIVE_SMS/);
});
