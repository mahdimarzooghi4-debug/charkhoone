import Link from "next/link";
import { notFound } from "next/navigation";
import { sampleId, transactions } from "../../../preview-fixtures";
import styles from "../../../../panel.module.css";

export default async function BankSampleTransaction({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const row = transactions.find(item => sampleId(item.id) === id);
  if (!row) notFound();
  return <main className={styles.mainContent} dir="rtl">
    <Link href="/bank/receive-pay">بازگشت به تاریخچهٔ تراکنش‌ها</Link>
    <h1>تراکنش نمونهٔ <bdi>{row.id}</bdi></h1>
    <p>{row.type} · {row.status}</p>
    <p>{row.caseName}</p><p>{row.amount} تومان · {row.date}</p>
    <p>این فقط جزئیات ردیف انتخاب‌شده است؛ هیچ دستور پرداختی صادر نشده است.</p>
  </main>;
}
