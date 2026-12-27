import Link from "next/link";
import {notFound} from "next/navigation";
import {OrganizationPortalFrame} from "../../../../OrganizationPanel";
import {organizationContext} from "../../../../organizationContext";
import {requestOrganizationOverview} from "@/lib/organizationOverview";
import {organizationManagerDisplayName} from "@/lib/organizationPresentation";
import {structuredCollectionId} from "@/lib/structuredCollectionData";
import {organizationStructuredWebEnabled,readOrganizationStructuredCollections,structuredCollectionOrigin} from "@/lib/structuredCollectionApi";
import {StructuredCollectionScheduleCard} from "@/components/partners/StructuredCollectionSchedule";
import styles from "../../../../organization-product.module.css";
export const dynamic="force-dynamic";
export default async function OrganizationCaseCollections({params,searchParams}:{
 params:Promise<{kind:string;id:string;consentId:string}>;
 searchParams:Promise<{collectionMonth?:string|string[];collectionResult?:string|string[]}>;
}){
 const {kind,id,consentId}=await params;
 if(kind!=="organization"||!structuredCollectionId(id)||!structuredCollectionId(consentId)||!organizationStructuredWebEnabled())notFound();
 const context=await organizationContext(),overview=await requestOrganizationOverview(context,id,1);
 if(!overview)notFound();
 // Exact consent, organization and current manager are checked by the scoped
 // schedule endpoint. No use of arbitrary contract or employee-supplied amount.
 const schedule=await readOrganizationStructuredCollections(context,id,consentId);if(!schedule)notFound();
 const base="/partner/organization/"+id.toLowerCase(),path=base+"/cases/"+consentId.toLowerCase()+"/collections/request";
 return <OrganizationPortalFrame id={id} name={overview.organization.name} managerName={organizationManagerDisplayName(context.authorization)} section="cases">
   <header className={styles.header}><div className={styles.headerCopy}><p className={styles.breadcrumb}>پنل سازمان / پرونده‌ها</p><h1>پرداخت سهم سازمان</h1><p>برنامه پرداخت پرونده دارای رضایت</p></div><Link href={base+"/cases"} className={styles.primaryLink}>بازگشت به پرونده‌ها ‹</Link></header>
   <StructuredCollectionScheduleCard schedule={schedule} scope="organization" requestPath={path}
     canSubmit={!!structuredCollectionOrigin()&&context.allowPrivateApi===true} query={await searchParams}/>
 </OrganizationPortalFrame>;
}
