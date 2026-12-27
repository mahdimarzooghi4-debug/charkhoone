import {notFound} from "next/navigation";
import {OrganizationPanel} from "../../OrganizationPanel";
import {staffNominationPage} from "@/lib/partnerStaffNominations";
export const dynamic="force-dynamic";
export default async function PersonnelPage({params,searchParams}:{params:Promise<{kind:string;id:string}>;searchParams:Promise<{page?:string|string[];rosterResult?:string;added?:string;existing?:string;duplicates?:string}>}){
 const {kind,id}=await params;if(kind!=="organization")notFound();
 const q=await searchParams;
 const counts=[q.added,q.existing,q.duplicates].map(v=>typeof v==="string"&&/^[0-9]{1,3}$/.test(v)?Number(v):NaN);
 const bulkCounts=counts.every(v=>Number.isSafeInteger(v)&&v>=0&&v<=500)&&counts.reduce((a,b)=>a+b,0)<=500?{added:counts[0],existing:counts[1],duplicates:counts[2]}:undefined;
 return <OrganizationPanel id={id} section="personnel" page={staffNominationPage(q.page)} bulkCounts={bulkCounts} rosterResult={q.rosterResult==="saved"||q.rosterResult==="error"||q.rosterResult==="bulkSaved"?q.rosterResult:undefined}/>;
}
