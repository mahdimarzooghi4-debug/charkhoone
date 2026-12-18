import Link from "next/link";

export default function PaymentSectionNav({active}:{active:"payments"|"settlements"|"reconciliation"|"revenue"}) {
  const tabs = [
    {key:"payments",path:"/admin/payments",label:"تراکنش‌ها"},
    {key:"settlements",path:"/admin/payments/settlements",label:"تسویه‌ها"},
    {key:"reconciliation",path:"/admin/payments/reconciliation",label:"مغایرت‌ها"},
    {key:"revenue",path:"/admin/payments/revenue",label:"درآمدهای چارخونه"},
  ] as const;
  return <nav className="admin-payments__tabs" aria-label="بخش‌های پرداخت">
    {tabs.map(tab=><Link key={tab.key} href={tab.path} aria-current={active===tab.key?"page":undefined} className={`admin-payments__tab ${active===tab.key?"admin-payments__tab--active":""}`}>{tab.label}</Link>)}
    <Link className="admin-payments__manual" href="/admin/payments/manual">مستند پرداخت دستی</Link>
  </nav>;
}
