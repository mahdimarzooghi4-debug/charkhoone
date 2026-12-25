import { redirect } from "next/navigation";
import { mayExposeBankFixture } from "@/lib/bankIngressAuthorization";
import { BankPreviewNotice } from "@/components/partners/BankPreviewNotice";

export const dynamic = "force-dynamic";

export default function BankLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  if (!mayExposeBankFixture(process.env.NODE_ENV, process.env.CHARKHOONE_BANK_PREVIEW_ENABLED)) redirect("/partner/bank");
  return <><BankPreviewNotice />{children}</>;
}
