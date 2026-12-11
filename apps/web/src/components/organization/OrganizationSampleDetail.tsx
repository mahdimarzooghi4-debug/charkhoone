import Link from "next/link";

export function persianSampleId(value: string) {
  return value.replace(/[0-9]/g, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]);
}

export function OrganizationSampleDetail({kind,title,notice,rows,back,backLabel}: {
  kind: string; title: string; notice: string; rows: [string,string][]; back: string; backLabel: string;
}) {
  return <section className="org-personnel-detail" dir="rtl">
    <header className="org-personnel-detail__header">
      <Link className="org-action-button org-action-button--surface" href={back}>{backLabel}</Link>
      <div><p>{kind} نمونه</p><h1>{title}</h1></div>
    </header>
    <article className="org-detail-card org-personnel-detail__summary">
      <h2>جزئیات {kind}</h2><p role="status">{notice}</p>
      <dl className="org-personnel-detail__summary-grid">{rows.map(([label,value]) => <div key={label} className="org-detail-metric"><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
    </article>
  </section>;
}
