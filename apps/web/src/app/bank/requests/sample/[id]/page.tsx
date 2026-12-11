import Link from "next/link";
import { notFound } from "next/navigation";
import { requests, sampleRequestId } from "../../preview-requests";
import styles from "../../../panel.module.css";

export default async function BankSampleRequestPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const sample = requests.find(row => sampleRequestId(row.contract) === id);
  if (!sample) notFound();
  return <main className={styles.mainContent} dir="rtl">
    <Link href="/bank/requests">بازگشت به درخواست‌ها</Link>
    <h1>درخواست نمونهٔ {sample.applicant}</h1>
    <p>کد قرارداد: {sample.contract}</p><p>{sample.plan} · {sample.amount}</p>
    <p>این پرونده نمایشی است؛ تأیید و پرداخت واقعی از این صفحه انجام نمی‌شود.</p>
  </main>;
}
