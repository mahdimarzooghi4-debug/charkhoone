import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { setTimeout as sleep } from 'node:timers/promises';

test('production bank entry and all historical sample URLs cannot render fixtures',async()=>{
  const probe=createServer();probe.listen(0,'127.0.0.1');await once(probe,'listening');
  const port=probe.address().port;await new Promise(r=>probe.close(r));
  const base='http://127.0.0.1:'+port;
  const child=spawn(process.execPath,['.next/standalone/server.js'],{cwd:process.cwd(),env:{...process.env,NODE_ENV:'production',HOSTNAME:'127.0.0.1',PORT:String(port),CHARKHOONE_BANK_PREVIEW_ENABLED:'true',CHARKHOONE_BANK_WEB_INGRESS_ENABLED:'false',CHARKHOONE_BANK_READ_WEB_ENABLED:'false',CHARKHOONE_BANK_REQUEST_REFERENCES_WEB_ENABLED:'false',NEXT_TELEMETRY_DISABLED:'1'},stdio:['ignore','pipe','pipe']});
  let logs='';child.stdout.on('data',d=>logs+=d);child.stderr.on('data',d=>logs+=d);
  try{
    let ready=false;
    for(let i=0;i<60;i++){try{const r=await fetch(base+'/login',{signal:AbortSignal.timeout(1500)});if(r.ok){ready=true;break}}catch{}await sleep(500)}
    assert(ready,logs.slice(-2000));
    for(const path of ['/bank','/bank/login','/bank/requests','/bank/requests/1','/bank/requests/sample/1405-8321','/bank/plans','/bank/plans/new','/bank/receive-pay','/bank/receive-pay/transaction/sample/txn-978320','/bank/settings']){
      for(const headers of [{},{RSC:'1'}]){
        const r=await fetch(base+path+'?fixture=1',{redirect:'manual',headers});
        assert.equal(r.status,303,path);
        assert.equal(new URL(r.headers.get('location'),base).pathname,'/partner/bank',path);
        assert.equal(new URL(r.headers.get('location'),base).search,'',path);
        assert.match(r.headers.get('cache-control')??'',/no-store/);
        assert.doesNotMatch(await r.text(),/بانک نمونه|محمد رضایی|سارا کریمی|۳٬۸۵۰٬۰۰۰٬۰۰۰/);
      }
    }
    const forbidden=await fetch(base+'/partner/bank',{redirect:'manual'});
    assert.equal(forbidden.status,200);
    const pending=await forbidden.text();
    assert(pending.includes("دسترسی سازمانی هنوز فعال نشده است.")&&pending.includes("ورود به پنل بانک"));
    assert.doesNotMatch(pending,/بانک نمونه|محمد رضایی|سارا کریمی|name="password"/);
    assert.equal((await fetch(base+'/partner/bank/11111111-1111-4111-8111-111111111111/summary')).status,404);
  }finally{child.kill();}
});

test('production brokerage sample paths are redirected to protected own portal',async()=>{
  const probe=createServer();probe.listen(0,'127.0.0.1');await once(probe,'listening');const port=probe.address().port;await new Promise(r=>probe.close(r));const base='http://127.0.0.1:'+port;
  const child=spawn(process.execPath,['.next/standalone/server.js'],{cwd:process.cwd(),env:{...process.env,NODE_ENV:'production',HOSTNAME:'127.0.0.1',PORT:String(port),CHARKHOONE_BROKERAGE_PREVIEW_ENABLED:'true',CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED:'false',CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED:'false',NEXT_TELEMETRY_DISABLED:'1'},stdio:['ignore','pipe','pipe']});
  let logs='';child.stdout.on('data',d=>logs+=d);child.stderr.on('data',d=>logs+=d);
  try {let ready=false;for(let i=0;i<60;i++){try{const r=await fetch(base+'/login',{signal:AbortSignal.timeout(1500)});if(r.ok){ready=true;break}}catch{}await sleep(500)}assert(ready,logs.slice(-2000));
    for(const path of ['/brokerage','/brokerage/login','/brokerage/cases','/brokerage/cases/1405-8321','/brokerage/receive-transfer','/brokerage/receive-transfer/TRX-A4238','/brokerage/resources-profit','/brokerage/settings/sync-errors']){const r=await fetch(base+path,{redirect:'manual'});assert.equal(r.status,303,path);assert.equal(new URL(r.headers.get('location'),base).pathname,'/partner/brokerage');assert.match(r.headers.get('cache-control')??'',/no-store/);assert.doesNotMatch(await r.text(),/کارگزاری نمونه|۶۵۰٬۰۰۰٬۰۰۰/)}
    const pending=await fetch(base+'/partner/brokerage',{redirect:'manual'});assert.equal(pending.status,200);const html=await pending.text();assert(html.includes("دسترسی سازمانی هنوز فعال نشده است.")&&html.includes("ورود به پنل کارگزاری"));assert.doesNotMatch(html,/کارگزاری نمونه|name="password"/);assert.equal((await fetch(base+'/partner/brokerage/11111111-1111-4111-8111-111111111111')).status,404);
  }finally{child.kill()}
});

test('production organization sample paths are redirected to protected own portal',async()=>{
 const probe=createServer();probe.listen(0,'127.0.0.1');await once(probe,'listening');const port=probe.address().port;await new Promise(r=>probe.close(r));const base='http://127.0.0.1:'+port;
 const child=spawn(process.execPath,['.next/standalone/server.js'],{cwd:process.cwd(),env:{...process.env,NODE_ENV:'production',HOSTNAME:'127.0.0.1',PORT:String(port),CHARKHOONE_ORGANIZATION_PREVIEW_ENABLED:'true',CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED:'false',CHARKHOONE_ORGANIZATION_PANEL_WEB_ENABLED:'false',NEXT_TELEMETRY_DISABLED:'1'},stdio:['ignore','pipe','pipe']});
 let logs='';child.stdout.on('data',d=>logs+=d);child.stderr.on('data',d=>logs+=d);
 try{let ready=false;for(let i=0;i<60;i++){try{const r=await fetch(base+'/login',{signal:AbortSignal.timeout(1500)});if(r.ok){ready=true;break}}catch{}await sleep(500)}assert(ready,logs.slice(-2000));for(const path of ['/organization','/organization/login','/organization/personnel','/organization/personnel/new','/organization/bank-plans','/organization/cases','/organization/payments','/organization/settings']){const r=await fetch(base+path,{redirect:'manual'});assert.equal(r.status,303,path);assert.equal(new URL(r.headers.get('location'),base).pathname,'/partner/organization');assert.match(r.headers.get('cache-control')??'',/no-store/);assert.doesNotMatch(await r.text(),/سازمان نمونه|علی رضایی/)}const pending=await fetch(base+'/partner/organization',{redirect:'manual'});assert.equal(pending.status,200);const html=await pending.text();assert(html.includes("دسترسی سازمانی هنوز فعال نشده است.")&&html.includes("ورود به پنل سازمان"));assert.doesNotMatch(html,/سازمان نمونه|name="password"/);assert.equal((await fetch(base+'/partner/organization/11111111-1111-4111-8111-111111111111/overview')).status,404);}finally{child.kill()}
});
