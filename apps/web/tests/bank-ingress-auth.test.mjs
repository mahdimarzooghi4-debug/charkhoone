import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { bankIngressAuthorization, mayExposeBankFixture } from '../src/lib/bankIngressAuthorization.ts';
import { requestPartnerStaffNominations } from '../src/lib/partnerStaffNominations.ts';
test('enabled bank ingress uses proxy access token, never supplied authorization fallback', ()=>{
 assert.equal(bankIngressAuthorization('bank',true,'Bearer attacker','issuer.token.value'),'Bearer issuer.token.value');
 for(const t of [null,'','bad token','Bearer a.b.c','x'.repeat(16385)]) assert.equal(bankIngressAuthorization('bank',true,'Bearer attacker',t),null);
 assert.equal(bankIngressAuthorization('bank',false,'Bearer fixture','forwarded'),'Bearer fixture');
 assert.equal(bankIngressAuthorization('organization',true,'Bearer organization','forwarded'),'Bearer organization');
});
test('only exact private bank API origin is permitted when explicitly activated', async()=>{
 const id='12345678-1234-1234-1234-123456789012';
 const context={enabled:true,authorization:'Bearer token.ok',apiBaseUrl:'http://api:8080',browserOrigin:null,configuredBrowserOrigin:'https://char-khoone.ir',allowLocalHttp:false,allowPrivateBankApi:true};
 let calls=0;
 const fak=async (url,init)=>{calls++;assert.equal(url.origin,'http://api:8080');assert.equal(init.redirect,'error');return new Response(JSON.stringify({items:[],page:1,pageSize:25,hasMore:false}),{status:200})};
 assert.equal((await requestPartnerStaffNominations(context,'bank',id,{type:'list',page:1},fak)).type,'list');
 assert.equal(await requestPartnerStaffNominations({...context,allowPrivateBankApi:false},'bank',id,{type:'list',page:1},fak),null);
 assert.equal(await requestPartnerStaffNominations(context,'organization',id,{type:'list',page:1},fak),null);
 for(const u of ['http://api:8081','http://api:8080/evil','http://api:8080?x=1','http://user@api:8080','http://other:8080']) assert.equal(await requestPartnerStaffNominations({...context,apiBaseUrl:u},'bank',id,{type:'list',page:1},fak),null);
 assert.equal(calls,1);
});
test('opt-in separated bank proxy drops spoofed headers and legacy routes redirect to real selector',()=>{
 const overlay=readFileSync(new URL('../../../deploy/compose.bank-web-ingress.yaml',import.meta.url),'utf8');
 const conf=readFileSync(new URL('../../../deploy/nginx/bank-routes.conf',import.meta.url),'utf8');
 const staff=readFileSync(new URL('../src/app/partner/[kind]/[id]/staff/staffApi.ts',import.meta.url),'utf8');
 assert.match(staff,/kind !== "bank" \|\| bankIngress \|\| process.env.NODE_ENV === "development"/);
 assert.match(overlay,/--client-id=charkhoone-bank-web/);assert.match(overlay,/--allowed-role=charkhoone-api:bank-staff/);
 assert.match(overlay,/--code-challenge-method=S256/);assert.match(overlay,/__Host-charkhoone_bank/);
 assert.match(overlay,/CHARKHOONE_BANK_WEB_INGRESS_ENABLED: "true"/);
 assert.doesNotMatch(overlay,/CHARKHOONE_(BANK_READ|DELEGATED_STAFF)_WEB_ENABLED: "true"/);
 assert.match(conf,/location = \/bank \{ return 302 \/partner\/bank; \}/);
 assert.equal((conf.match(/proxy_set_header Authorization "";/g)||[]).length,2);
 assert.equal((conf.match(/proxy_set_header X-Forwarded-Access-Token "";/g)||[]).length,2);
 assert.match(conf,/location = \/bank-auth\/auth \{ return 404; \}/);
});

test('all historical bank fixture routes are excluded from production, regardless of flag', ()=>{
  for(const env of ['production','test',undefined]) for(const flag of ['true','false',undefined]) assert.equal(mayExposeBankFixture(env,flag),false);
  assert.equal(mayExposeBankFixture('development',undefined),false);
  assert.equal(mayExposeBankFixture('development','true'),true);
  const proxy=readFileSync(new URL('../src/proxy.ts',import.meta.url),'utf8');
  const layout=readFileSync(new URL('../src/app/bank/layout.tsx',import.meta.url),'utf8');
  assert.match(proxy,/"\/bank", "\/bank\/:path\*"/);
  assert.match(proxy,/target.pathname = "\/partner\/bank"/);
  assert.match(proxy,/target.search = ""/);
  assert.match(layout,/redirect\("\/partner\/bank"\)/);
});
