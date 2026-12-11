import { notFound } from "next/navigation";
import { OrganizationSampleDetail } from "@/components/organization/OrganizationSampleDetail";
import { sampleBankPlans } from "../sample-records";

export default async function OrganizationBankPlanDetailPage({ params }: { params: Promise<{id:string}> }) {
  const { id } = await params;
  const row = sampleBankPlans.find(record => record.id === id);
  if (!row) notFound();
  return <OrganizationSampleDetail kind="طرح بانکی" title={row.name} back="/organization/bank-plans" backLabel="بازگشت به طرح‌های بانکی" notice="این طرح آموزشی است؛ فعال‌سازی یا ایجاد تعهد انجام نشده است." rows={[["بانک نمونه", row.bank], ["سقف طرح", row.limit], ["نرخ نمونه", row.interest], ["تعهد نمونه سازمان", row.organizationPayment], ["تعداد مشمول نمونه", row.eligible], ["وضعیت نمونه", row.status]]} />;
}
