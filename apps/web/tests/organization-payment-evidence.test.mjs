import test from 'node:test';
import assert from 'node:assert/strict';
import {parseOrganizationPaymentForm,parseOrganizationPaymentPage} from '../src/lib/organizationPaymentEvidence.ts';
import {isPartnerGrantRoute} from '../src/lib/partnerGrantRoutePolicy.ts';
const id='11111111-1111-4111-8111-111111111111',org='22222222-2222-4222-8222-222222222222',bank='33333333-3333-4333-8333-333333333333';
const base={id,issuerBankId:bank,bankReference:'ref-۰۱',amountRial:'۱۰۰۰۰',paidAtLocal:'2026-12-27T09:00',method:'transfer',reason:'document',confirm:'true',receipt:new File(['%PDF-test'],'receipt.pdf',{type:'application/pdf'})};
function form(entries){const f=new FormData();for(const [k,v] of Object.entries(entries))f.append(k,v);return f;}
test('payment form accepts only exact documentary receipt, not case or direction override',()=>{
 const parsed=parseOrganizationPaymentForm(form(base));assert.ok(parsed);assert.equal(parsed.bankReference,'REF-01');assert.equal(parsed.amountRial,'10000');
 for(const bad of [{caseId:id},{targetId:org},{direction:'incoming'},{confirm:'false'},{amountRial:'1.2'},{receipt:'not a file'}])assert.equal(parseOrganizationPaymentForm(form({...base,...bad})),null);
 const dup=form(base);dup.append('issuerBankId',bank);assert.equal(parseOrganizationPaymentForm(dup),null);
});
test('readback binds exact organization and pending status; no authorization inferred from fake response',()=>{
 const v={organizationId:org,page:1,bankPage:1,pageSize:20,hasMore:false,banksHaveMore:false,banks:[{id:bank,name:'Bank'}],items:[{id,issuerName:'Bank',bankReference:'REF-01',amountRial:'10000',paidAtUtc:'2026-12-27T09:00:00Z',createdAtUtc:'2026-12-27T09:00:00Z',status:'PendingReconciliation'}]};
 assert.ok(parseOrganizationPaymentPage(v,org,1,1));assert.equal(parseOrganizationPaymentPage(v,id,1,1),null);
 assert.equal(parseOrganizationPaymentPage({...v,items:[{...v.items[0],status:'Paid'}]},org,1,1),null);
});
test('only exact admin organization grant path, no body and correct verb',()=>{
 const url=new URL("https://example.test/api/v1/admin/organizations/"+org+"/manager-nominations/"+id+"/organization-payment-evidence-grant");
 assert.equal(isPartnerGrantRoute(url,{method:"PUT"}),true);
 assert.equal(isPartnerGrantRoute(url,{method:"PUT",body:"{}"}),false);
 assert.equal(isPartnerGrantRoute(new URL(url.href.replace("/organizations/","/banks/")),{method:"PUT"}),false);
 assert.equal(isPartnerGrantRoute(new URL(url.href+"/revoke"),{method:"POST"}),true);
});
