import type {WebsiteSettings} from "@/lib/adminSettings";
type PublicPlatform={name:string;supportEmail:string;supportPhone:string;maintenance:boolean;maintenanceMessage:string;website:WebsiteSettings};
export async function readPublicPlatform():Promise<PublicPlatform|null>{
  let base:URL;
  try{base=new URL(process.env.CHARKHOONE_API_BASE_URL??"");}catch{return null;}
  if(!["https:","http:"].includes(base.protocol)||base.username||base.password||base.pathname!=="/"||base.search||base.hash)return null;
  try{const response=await fetch(new URL("/api/v1/public/platform",base),{cache:"no-store",redirect:"error",signal:AbortSignal.timeout(4000)});
    return response.ok?await response.json() as PublicPlatform:null;
  }catch{return null;}
}
