import { redirect } from "next/navigation";
import { mayExposeBankFixture } from "@/lib/bankIngressAuthorization";
import type { Metadata } from "next";
import { OrganizationShell } from "@/components/organization/OrganizationShell";
import "./organization.css";
import "./personnel.css";
import "./organization-personnel.css";
import "./bank-plans.css";
import "./cases.css";
import "./payments.css";
import "./settings.css";
import "./users.css";
import "./login.css";

export const metadata: Metadata = {
  title: "پنل سازمان | چارخونه",
  description: "مدیریت پرسنل، طرح‌های بانکی، پرونده‌ها و پرداخت‌های سازمان در چارخونه",
};

export const dynamic="force-dynamic";
export default function OrganizationLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  if(!mayExposeBankFixture(process.env.NODE_ENV,process.env.CHARKHOONE_ORGANIZATION_PREVIEW_ENABLED))redirect("/partner/organization");
  return <OrganizationShell>{children}</OrganizationShell>;
}
