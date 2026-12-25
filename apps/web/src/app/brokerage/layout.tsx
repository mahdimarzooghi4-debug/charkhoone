import { redirect } from "next/navigation";
import { mayExposeBankFixture } from "@/lib/bankIngressAuthorization";
import type { Metadata } from "next";
import { BrokerageShell } from "@/components/brokerage/BrokerageShell";
import "./brokerage.css";
import "./login.css";

export const metadata: Metadata = {
  title: "پنل کارگزاری | چارخونه",
  description: "مدیریت پرونده‌ها، منابع، سود و انتقالات کارگزاری در چارخونه",
};

export const dynamic = "force-dynamic";
export default function BrokerageLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  if (!mayExposeBankFixture(process.env.NODE_ENV,process.env.CHARKHOONE_BROKERAGE_PREVIEW_ENABLED)) redirect("/partner/brokerage");
  return <BrokerageShell>{children}</BrokerageShell>;
}
