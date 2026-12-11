"use client";

import Link from "next/link";
import { useEffect } from "react";
import styles from "./page.module.css";

export function IbanForm() {
  useEffect(() => {
    // Migrate the public preview away from retaining bank details in the browser.
    try { window.localStorage.removeItem("charkhoone.preview.iban"); } catch { /* Storage may be disabled. */ }
  }, []);

  return (
    <section className={styles.modal} aria-labelledby="preview-iban-title">
      <header className={styles.modalHeader}>
        <Link href="/user/account" className={styles.closeButton} aria-label="بستن">×</Link>
        <h1 id="preview-iban-title">شماره شبا</h1>
      </header>
      <div className={styles.modalBody}>
        <p>در پیش‌نمایش شماره شبا وارد یا ذخیره نمی‌شود. ثبت شماره شبا برای دریافت و تسویه پس از اتصال حساب احراز‌شده و سرویس اعتبارسنجی بانکی فعال خواهد شد.</p>
      </div>
      <div className={styles.actions}>
        <Link href="/user/account" className={styles.cancelAction}>بازگشت به حساب</Link>
      </div>
    </section>
  );
}
