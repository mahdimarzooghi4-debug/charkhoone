import { notFound } from "next/navigation";
import { OrganizationSampleDetail, persianSampleId } from "@/components/organization/OrganizationSampleDetail";
import { samplePayments } from "../sample-records";

export default async function OrganizationPaymentDetailPage({ params }: { params: Promise<{id:string}> }) {
  const { id } = await params;
  const row = samplePayments.find(record => record.id === id);
  if (!row) notFound();
  return <OrganizationSampleDetail kind="پرداخت" title={row.personnel} back="/organization/payments" backLabel="بازگشت به پرداخت‌ها" notice="این اطلاعات نمونه است. پرداختی ایجاد یا تأیید نشده است." rows={[["شناسه پرداخت", persianSampleId(row.id)], ["طرح بانکی", row.plan], ["نوع پرداخت", row.type], ["مبلغ نمونه", row.amount], ["وضعیت نمونه", row.status], ["سررسید", row.dueAt]]} />;
}
