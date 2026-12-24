import { connection } from "next/server";
import CustomerPanelPage from "@/app/customer-panel/[section]/CustomerPanelPage";
import PreviewPage from "./PreviewPage";

type Query = Record<string, string | string[] | undefined>;
export default async function Page({ searchParams }: { searchParams: Promise<Query> }) {
  await connection();
  if (process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED === "true")
    return <CustomerPanelPage params={Promise.resolve({ section: "calculator" })} searchParams={searchParams} />;
  return <PreviewPage />;
}
