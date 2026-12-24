"use client";
import { useEffect, useRef, useState } from "react";
import { useRouter } from "next/navigation";

export function ActivateCustomerAccount({ activate, buttonClass }: {
  activate: () => Promise<boolean>; buttonClass: string;
}) {
  const router = useRouter();
  const started = useRef(false);
  const running = useRef(false);
  const [failed, setFailed] = useState(false);
  async function run() {
    if (running.current) return;
    running.current = true;
    setFailed(false);
    try {
      // The server action only activates the authenticated issuer subject;
      // no profile details, role, mobile number or browser token are accepted.
      if (await activate()) router.refresh();
      else setFailed(true);
    } catch { setFailed(true); }
    finally { running.current = false; }
  }
  useEffect(() => {
    if (started.current) return;
    started.current = true;
    void run();
  }, []);
  return failed ? <>
    <p role="alert">فعال‌سازی حساب انجام نشد. دوباره تلاش کنید.</p>
    <button className={buttonClass} onClick={() => void run()}>تلاش مجدد</button>
    <a href="/customer-auth/sign_out?rd=%2Flogin">خروج از نشست</a>
  </> : <p role="status">در حال آماده‌سازی حساب کاربری…</p>;
}
