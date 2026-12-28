import {NextRequest,NextResponse} from "next/server";
import {brokerageId} from "@/lib/brokeragePortalData";
import {parsePlatformRevenuePaymentForm,platformRevenueWebEnabled} from "@/lib/brokeragePlatformRevenue";
import {submitPlatformRevenue} from "../../platformRevenueApi";
import {BROKERAGE_PROFIT_ORIGIN} from "../../profitApi";
export async function POST(request:NextRequest,{params}:{params:Promise<{id:string}>}){
 const {id}=await params;
 if(!brokerageId(id)||!platformRevenueWebEnabled())return new NextResponse(null,{status:404});
 if(request.headers.get("origin")!==BROKERAGE_PROFIT_ORIGIN)return new NextResponse(null,{status:403});
 if(!request.headers.get("content-type")?.startsWith("application/x-www-form-urlencoded"))return new NextResponse(null,{status:400});
 const f=await request.formData().catch(()=>null),input=f&&parsePlatformRevenuePaymentForm(f);
 if(!input)return new NextResponse(null,{status:400});
 const ok=await submitPlatformRevenue(id,input);
 const result=NextResponse.redirect(new URL("/partner/brokerage/"+id+"/agreements?shareResult="+(ok?"saved":"error"),BROKERAGE_PROFIT_ORIGIN),303);
 result.headers.set("cache-control","private, no-store");return result;
}
