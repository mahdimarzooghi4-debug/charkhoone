import Link from "next/link";
import { notFound } from "next/navigation";
import { personnelRouteId, samplePersonnel } from "../sample-personnel";

export default async function OrganizationPersonnelDetailPage({ params }: { params: Promise<{id:string}> }) {
  const { id } = await params;
  const record = samplePersonnel.find(row => personnelRouteId(row.employeeCode) === personnelRouteId(id));
  if (!record) notFound();
  const details = [["کد پرسنلی", record.employeeCode], ["واحد سازمانی", record.unit], ["طرح بانکی", record.plan], ["وضعیت نمونه", record.status]];
  return <section className="org-personnel-detail" data-node-id="448:6" dir="rtl">
    <header className="org-personnel-detail__header">
      <Link className="org-action-button org-action-button--surface" href="/organization/personnel">بازگشت به پرسنل</Link>
      <h1>{record.name}</h1>
    </header>
    <article className="org-detail-card org-personnel-detail__summary">
      <h2>اطلاعات پرسنل نمونه</h2>
      <p role="status">این پرونده برای نمایش است. معرفی، استعلام یا تأیید بانکی انجام نشده است.</p>
      <dl className="org-personnel-detail__summary-grid">{details.map(([label,value]) => <div key={label} className="org-detail-metric"><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
    </article>
  </section>;
}
