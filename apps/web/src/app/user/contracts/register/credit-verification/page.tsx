import { connection } from "next/server";
import { notFound } from "next/navigation";
import CustomerPanelPage from "@/app/customer-panel/[section]/CustomerPanelPage";
export default async function Page({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  await connection();
  if (process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED !== "true") notFound();
  return <CustomerPanelPage params={Promise.resolve({ section: "credit-verification" })} searchParams={searchParams} />;
}
