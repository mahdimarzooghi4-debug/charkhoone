import {notFound} from "next/navigation";
import {OrganizationPanel} from "../../OrganizationPanel";
import {staffNominationPage} from "@/lib/partnerStaffNominations";
export const dynamic="force-dynamic";
export default async function PersonnelPage({params,searchParams}:{params:Promise<{kind:string;id:string}>;searchParams:Promise<{page?:string|string[];rosterResult?:string}>}){
 const {kind,id}=await params;if(kind!=="organization")notFound();
 const q=await searchParams;
 return <OrganizationPanel id={id} section="personnel" page={staffNominationPage(q.page)} rosterResult={q.rosterResult==="saved"||q.rosterResult==="error"?q.rosterResult:undefined}/>;
}
