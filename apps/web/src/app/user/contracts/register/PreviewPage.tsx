import Link from "next/link";
import styles from "./page.module.css";
import { UserPanelSidebar } from "@/components/user/UserPanelSidebar";
import { ContractPdfForm } from "./ContractPdfForm";

// Match the permanent same-origin Figma sidebar assets used on home and contracts.
export default function RegisterContractPdfPage() {
  return (
    <main className={styles.page} data-node-id="150:706" data-name="Web App / Register Tracking Code">
      <section className={styles.mainContent} data-node-id="150:707">
        <header className={styles.headerBar} data-node-id="150:708">
          <Link href="/user/contracts" className={styles.backButton} aria-label="بازگشت به قراردادها" data-node-id="150:710">‹</Link>
          <div className={styles.headerRight} data-node-id="150:712"><h1 data-node-id="150:713">بارگذاری قرارداد</h1></div>
        </header>

        <section className={styles.pageHeader} data-node-id="150:715"><p data-node-id="150:716">قراردادها / ثبت قرارداد</p><h2 data-node-id="150:717">بارگذاری PDF قرارداد</h2><p data-node-id="150:718">فایل اصلی خودنویس را انتخاب کنید و اطلاعات خوانده‌شده را در مرحله بعد بررسی کنید.</p></section>

        <div className={styles.columns} data-node-id="150:719">
          <aside className={styles.infoPanel} data-node-id="150:720"><h2 data-node-id="150:721">کدام فایل را انتخاب کنم؟</h2><div className={styles.divider} /><p data-node-id="150:723">فایل PDF متنی را مستقیماً از خودنویس دریافت کنید.</p><p data-node-id="150:724">فایل در مرورگر شما خوانده می‌شود و به سرور ارسال نمی‌شود.</p></aside>

          <section className={styles.primaryCard} data-node-id="150:725">
            <div className={styles.cardHeader} data-node-id="150:726"><h2 data-node-id="150:727">فایل قرارداد</h2><p data-node-id="150:728">خواندن فایل به معنی استعلام رسمی یا تأیید اصالت قرارداد نیست.</p></div>
            <div className={styles.divider} />
            <ContractPdfForm />
            <div className={styles.actions} data-node-id="150:731"><Link href="/user/contracts" className={styles.backLink} data-node-id="150:735">بازگشت به قراردادها</Link></div>
          </section>
        </div>
      </section>

      <UserPanelSidebar nodeId="142:1878" />
    </main>
  );
}
