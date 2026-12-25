import "server-only";
import { headers } from "next/headers";
import { bankReadAuthorization, type BankReadContext } from "@/lib/bankReadSummary";

export async function bankReadContext(references=false):Promise<BankReadContext> {
  const incoming=await headers();
  const ingress=process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED==="true";
  return {
    enabled:process.env.CHARKHOONE_BANK_READ_WEB_ENABLED==="true"&&(ingress||process.env.NODE_ENV==="development")&&
      (!references||process.env.CHARKHOONE_BANK_REQUEST_REFERENCES_WEB_ENABLED==="true"),
    authorization:bankReadAuthorization(incoming,ingress),
    apiBaseUrl:process.env.CHARKHOONE_API_BASE_URL??"",
    allowLocalHttp:process.env.NODE_ENV==="development",
    // Exact internal origin behind reviewed private Docker network only.
    allowInternalApiHttp:ingress,
  };
}
