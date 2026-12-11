import Link from "next/link";
import { notFound } from "next/navigation";
import { fundingCases } from "../../../preview-fixtures";
import styles from "../../../../panel.module.css";

export default async function BankSampleFundingCase({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const item = fundingCases.find(row => row.id === id);
  if (!item) notFound();
  return <main className={styles.mainContent} dir="rtl">
    <Link href="/bank/receive-pay">بازگشت به دریافت و پرداخت</Link>
    <h1>پروندهٔ تأمین وجه نمونهٔ {item.name}</h1>
    <p>{item.request} · {item.amount}</p>
    <p>بانک عملیاتی متصل نیست؛ هیچ تأمین وجه یا پرداختی از این صفحه انجام نمی‌شود.</p>
  </main>;
}
