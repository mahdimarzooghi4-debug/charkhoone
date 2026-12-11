import { notFound } from "next/navigation";
import { OrganizationSampleDetail, persianSampleId } from "@/components/organization/OrganizationSampleDetail";
import { sampleCases } from "../sample-records";

export default async function OrganizationCaseDetailPage({ params }: { params: Promise<{id:string}> }) {
  const { id } = await params;
  const row = sampleCases.find(record => record.id === id);
  if (!row) notFound();
  return <OrganizationSampleDetail kind="پرونده" title={row.personnel} back="/organization/cases" backLabel="بازگشت به پرونده‌ها" notice="این اطلاعات نمونه است؛ وضعیت واقعی پرونده، بانک یا سازمان را نشان نمی‌دهد." rows={[["شماره پرونده", persianSampleId(row.id)], ["طرح بانکی", row.plan], ["وضعیت چارخونه", row.charkhooneh], ["وضعیت بانک", row.bank], ["وضعیت پرداخت", row.payment], ["آخرین به‌روزرسانی", row.updatedAt]]} />;
}
