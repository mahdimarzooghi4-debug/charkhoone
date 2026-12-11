"use client";

import Link from "next/link";
import { useState } from "react";
import BrokerageSettingsPage from "../page";

export default function BrokerageSettingsApiConnectionPage() {
  const [apiUrl, setApiUrl] = useState("https://partner.example/v1");
  const [state, setState] = useState<"idle" | "valid" | "invalid">("idle");

  function validateAddress() {
    try {
      const url = new URL(apiUrl.trim());
      setState(url.protocol === "https:" && !url.username && !url.password ? "valid" : "invalid");
    } catch {
      setState("invalid");
    }
  }

  return (
    <div className="brokerage-api-connection" data-node-id="427:2" data-name="Brokerage / Settings / API Connection">
      <BrokerageSettingsPage />
      <div className="brokerage-api-connection__backdrop" aria-hidden="true" />
      <section className="brokerage-api-connection__modal" role="dialog" aria-modal="true" aria-labelledby="brokerage-api-connection-title">
        <header className="brokerage-api-connection__header">
          <Link className="brokerage-api-connection__close" href="/brokerage/settings" aria-label="بستن اتصال API">×</Link>
          <div className="brokerage-api-connection__header-copy"><h1 id="brokerage-api-connection-title">اتصال API کارگزاری</h1><p>در این نمونه فقط قالب یک آدرس آزمایشی بررسی می‌شود.</p></div>
        </header>

        <div className="brokerage-api-connection__status" role="status">
          <strong>{state === "valid" ? "قالب آدرس درست است؛ اتصال بررسی نشد" : state === "invalid" ? "یک آدرس HTTPS بدون اطلاعات ورود وارد کنید" : "اتصال واقعی در دسترس نیست"}</strong>
          <span>API سیستم کارگزاری</span>
        </div>

        <form className="brokerage-api-connection__form" onSubmit={(event) => event.preventDefault()}>
          <label className="brokerage-api-connection__field"><span>آدرس API</span><input dir="ltr" type="url" name="apiUrl" value={apiUrl} onChange={(event) => { setApiUrl(event.target.value); setState("idle"); }} autoComplete="off" /></label>

          <p className="brokerage-api-connection__security-note">هیچ درخواست یا ذخیره‌ای انجام نمی‌شود. اطلاعات واقعی سرویس یا کلید وارد نکنید.</p>

          <div className="brokerage-api-connection__actions">
            <Link className="brokerage-api-connection__button brokerage-api-connection__button--secondary brokerage-api-connection__button--cancel" href="/brokerage/settings">بازگشت</Link>
            <button className="brokerage-api-connection__button brokerage-api-connection__button--secondary brokerage-api-connection__button--test" type="button" onClick={validateAddress}>بررسی قالب آدرس</button>
          </div>
        </form>
      </section>
    </div>
  );
}
