import {notFound} from "next/navigation";
import {OrganizationPanel} from "../../OrganizationPanel";
import {confirmedPaymentPageNumber} from "@/lib/confirmedPaymentData";
import {isStaffNominationId,staffNominationPage} from "@/lib/partnerStaffNominations";
export const dynamic="force-dynamic";
export default async function OrganizationPaymentPage({params,searchParams}:{params:Promise<{kind:string;id:string}>;searchParams:Promise<{page?:string|string[];bankPage?:string|string[];confirmedPage?:string|string[];paymentResult?:string;recordedId?:string;requestId?:string}>}){
 const {kind,id}=await params;if(kind!=="organization"||!isStaffNominationId(id))notFound();
 const q=await searchParams;const confirmedPage=confirmedPaymentPageNumber(q.confirmedPage);if(confirmedPage===null)notFound();
 return <OrganizationPanel id={id} section="payments" page={staffNominationPage(q.page)} confirmedPage={confirmedPage} paymentBankPage={staffNominationPage(q.bankPage)}
   paymentResult={q.paymentResult==="recorded"||q.paymentResult==="error"?q.paymentResult:undefined}
   recordedId={isStaffNominationId(q.recordedId)?q.recordedId:undefined} requestId={isStaffNominationId(q.requestId)?q.requestId:undefined}/>;
}
