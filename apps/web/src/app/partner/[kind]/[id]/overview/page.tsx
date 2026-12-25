import { notFound } from "next/navigation";
import { OrganizationPanel } from "../../OrganizationPanel";
export const dynamic="force-dynamic";
export default async function Overview({params}:{params:Promise<{kind:string;id:string}>}){const {kind,id}=await params;if(kind!=="organization")notFound();return <OrganizationPanel id={id} section="overview" page={1}/>;}
