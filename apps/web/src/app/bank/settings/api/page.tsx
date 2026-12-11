"use client";

import Link from "next/link";
import { useState } from "react";
import BankSettingsPage from "../page";
import styles from "./page.module.css";

export default function BankApiConnectionPage() {
  const [endpoint, setEndpoint] = useState("https://partner.example/v1");
  const [testState, setTestState] = useState<"idle" | "valid" | "invalid">("idle");

  function validateAddress() {
    try {
      const url = new URL(endpoint.trim());
      setTestState(url.protocol === "https:" && !url.username && !url.password ? "valid" : "invalid");
    } catch {
      setTestState("invalid");
    }
  }

  return (
    <div className={styles.wrap} data-node-id="430:4" data-name="Bank / Settings / API Connection">
      <BankSettingsPage />
      <div className={styles.backdrop} aria-hidden="true" />
      <section className={styles.modal} role="dialog" aria-modal="true" aria-labelledby="api-title">
        <div className={styles.header}><Link href="/bank/settings" className={styles.close} aria-label="بستن">×</Link><div className={styles.headerCopy}><h1 id="api-title">اتصال API بانک</h1><p>در این نمونه فقط قالب یک آدرس آزمایشی بررسی می‌شود.</p></div></div>
        <div className={styles.status} role="status"><strong>{testState === "valid" ? "قالب آدرس درست است؛ اتصال بررسی نشد" : testState === "invalid" ? "یک آدرس HTTPS بدون اطلاعات ورود وارد کنید" : "اتصال واقعی در دسترس نیست"}</strong><span>API سیستم بانک</span></div>
        <label className={styles.field}><span>آدرس API</span><input className={styles.input} dir="ltr" type="url" autoComplete="off" value={endpoint} onChange={(e) => { setEndpoint(e.target.value); setTestState("idle"); }} /></label>
        <div className={styles.note}>هیچ درخواست یا ذخیره‌ای انجام نمی‌شود. اطلاعات واقعی سرویس یا کلید وارد نکنید.</div>
        <div className={styles.actions}><Link href="/bank/settings" className={styles.cancel}>بازگشت</Link><button type="button" className={styles.test} onClick={validateAddress}>بررسی قالب آدرس</button></div>
      </section>
    </div>
  );
}
