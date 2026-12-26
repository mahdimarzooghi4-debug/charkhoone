import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { bankGrantOperation, bankGrantSegment,parseBankAdminGrant } from '../src/lib/bankAdminGrantData.ts';
test('exact bank capability and independent revoke operation',()=>{
 assert.deepEqual(bankGrantOperation('bank-summary-grant'),{capability:'summary',segment:'read-summary-grant',revoke:false});
 assert.equal(bankGrantOperation('bank-requests-revoke').revoke,true);
 assert.equal(bankGrantSegment('request-references'),'request-reference-grant');
 for(const action of ['grant','__proto__','bank-approve','bank-transfer'])assert.equal(bankGrantOperation(action),null);
});
test('grant readback rejects wrong nomination/user and capability',()=>{
 const row={nominationId:'n',userId:'u',capability:'summary',bankId:'BANK-X',authorizedAtUtc:'2026-12-25T10:00:00Z',revokedAtUtc:null};
 assert.ok(parseBankAdminGrant(row,'summary','n','u'));
 for(const v of [{...row,userId:'other'},{...row,nominationId:'other'},{...row,capability:'request-references'},{...row,revokedAtUtc:'bad'}])assert.equal(parseBankAdminGrant(v,'summary','n','u'),null);
});
test('separate admin-only opt-in grant control requires exact confirmation and HTTPS origin',()=>{
 const route=readFileSync(new URL('../src/app/admin/api/partners/people/route.ts',import.meta.url),'utf8');
 const lib=readFileSync(new URL('../src/lib/adminPartnerPeople.ts',import.meta.url),'utf8');
 const page=readFileSync(new URL('../src/app/admin/partners/people/page.tsx',import.meta.url),'utf8');
 assert.match(route,/request.headers.get\("origin"\) !== origin.origin/);
 assert.match(route,/kind!=="banks"\|\|!bankGrantWebEnabled\(\)\|\|form.get\("confirm"\)!=="true"/);
 assert.match(lib,/CHARKHOONE_ADMIN_BANK_READ_GRANTS_ENABLED === "true"/);
 assert.match(lib,/method:bankOp.revoke\?"POST":"PUT"/);
 assert.match(page,/readAdminPanelAccess\(\)/);
 assert.match(page,/تأیید وام، پرداخت و تسویه مجاز نیست/);
});

test('access controls use plain Persian and retain explicit confirmation',()=>{
 const page=readFileSync(new URL('../src/app/admin/partners/people/page.tsx',import.meta.url),'utf8');
 const staff=readFileSync(new URL('../src/app/admin/users/internal-staff/page.tsx',import.meta.url),'utf8');
 for(const text of [page,staff]){
   assert.match(text,/ذخیره دسترسی‌ها/);
   assert.doesNotMatch(text,/ثبت صریح|تأیید صریح/);
 }
 assert.match(page,/name="confirm" value="true" required/);
 assert.match(page,/این تغییر را تأیید می‌کنم/);
});
