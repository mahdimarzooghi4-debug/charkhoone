import { redirect } from "next/navigation";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
export default async function LegacyRevenuePage({searchParams}:{searchParams:Promise<Record<string,string|string[]|undefined>>}){
  if((await readAdminPanelAccess()).mode!=="admin")return <p role="alert">دسترسی تأیید نشد.</p>;
  const query=await searchParams;
  const page=typeof query.page==="string"&&/^\d{1,5}$/.test(query.page)&&Number(query.page)>=1&&Number(query.page)<=10000?Number(query.page):1;
  redirect("/admin/revenue"+(page>1?"?page="+page:""));
}
