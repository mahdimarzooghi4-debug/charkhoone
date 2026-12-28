import test from 'node:test';
import assert from 'node:assert/strict';
import {parseOrganizationAcceptanceForm,parseOrganizationPlanAcceptance,parseOrganizationAcceptanceSummary} from '../src/lib/organizationPlanAcceptance.ts';
const id='11111111-1111-4111-8111-111111111111',org='22222222-2222-4222-8222-222222222222';
function form(entries){const f=new FormData();for(const [k,v] of Object.entries(entries))f.append(k,v);return f;}
test('exact explicit modes admit shares only as whole basis points',()=>{
 const base={action:'accept',id,confirm:'true'};
 assert.deepEqual(parseOrganizationAcceptanceForm(form({...base,mode:'Tenant'})),{action:'accept',id,mode:'Tenant',organizationShareBps:0});
 assert.deepEqual(parseOrganizationAcceptanceForm(form({...base,mode:'Organization'})),{action:'accept',id,mode:'Organization',organizationShareBps:10000});
 assert.deepEqual(parseOrganizationAcceptanceForm(form({...base,mode:'Shared',percent:'۲۵٫۵'})),{action:'accept',id,mode:'Shared',organizationShareBps:2550});
 for(const percent of ['۰','100','50.001','-3','1e2'])assert.equal(parseOrganizationAcceptanceForm(form({...base,mode:'Shared',percent})),null);
 assert.equal(parseOrganizationAcceptanceForm(form({...base,mode:'Tenant',percent:'30'})),null);
 assert.equal(parseOrganizationAcceptanceForm(form({...base,mode:'Tenant',confirm:'false'})),null);
 const dup=form({...base,mode:'Shared',percent:'50'});dup.append('percent','1');assert.equal(parseOrganizationAcceptanceForm(dup),null);
 assert.deepEqual(parseOrganizationAcceptanceForm(form({action:'revoke',id,confirm:'true'})),{action:'revoke',id});
});
test('readback binds exact organization and plan version and requires typed financial terms for acceptance',()=>{
 const v={organizationId:org,organizationName:'organization',plan:{id,title:'plan',version:'v1',bankName:'bank',interestTerms:'terms',termMonths:18,canAccept:true,details:{annualRatePercent:'23',minFinanceToman:'1000000',maxFinanceToman:'500000000',totalResourcesToman:'1000000000',startsOn:'2027-01-01',endsOn:'2027-06-30',grades:['A1']}},active:null,history:[],hasMoreHistory:false};
 assert.ok(parseOrganizationPlanAcceptance(v,org,id));
 assert.equal(parseOrganizationPlanAcceptance(v,id,org),null);
 assert.equal(parseOrganizationPlanAcceptance({...v,plan:{...v.plan,details:null}},org,id),null);
 assert.equal(parseOrganizationPlanAcceptance({...v,plan:{...v.plan,details:{...v.plan.details,maxFinanceToman:'1'}}},org,id),null);
});
import {isPartnerGrantRoute} from '../src/lib/partnerGrantRoutePolicy.ts';
test('admin acceptance grant transport permits only exact organization grant path and no body',()=>{
 const target=new URL("https://example.test/api/v1/admin/organizations/"+org+"/manager-nominations/"+id+"/organization-plan-acceptance-grant");
 assert.equal(isPartnerGrantRoute(target,{method:"PUT"}),true);
 assert.equal(isPartnerGrantRoute(target,{method:"PUT",body:"{}"}),false);
 assert.equal(isPartnerGrantRoute(new URL(target.href.replace("/organizations/","/banks/")),{method:"PUT"}),false);
 assert.equal(isPartnerGrantRoute(new URL(target.href+"/revoke"),{method:"POST"}),true);
 assert.equal(isPartnerGrantRoute(new URL(target.href+"/revoke"),{method:"PUT"}),false);
});

test("accepted plan summary binds exact organization, page, and displayed versions; zero share is accepted",()=>{
 const second="33333333-3333-4333-8333-333333333333";
 const v={organizationId:org,page:1,pageSize:25,hasMore:false,items:[{planVersionId:id,organizationShareBps:0},{planVersionId:second,organizationShareBps:null}]};
 assert.deepEqual([...parseOrganizationAcceptanceSummary(v,org,1,[id,second])],[[id,0],[second,null]]);
 for(const bad of [{...v,organizationId:id},{...v,page:2},{...v,items:[v.items[0],v.items[0]]},{...v,items:[{...v.items[0],organizationShareBps:10001},v.items[1]]},{...v,items:[v.items[0]]}])
   assert.equal(parseOrganizationAcceptanceSummary(bad,org,1,[id,second]),null);
});
