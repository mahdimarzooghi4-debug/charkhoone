"use client";
import { usePathname } from "next/navigation";

export function BankPreviewNotice() {
  const path = usePathname();
  if (path === "/bank/review" || path.startsWith("/bank/review/")) return null;
  return <p role="note" dir="rtl" style={{margin: 0, padding: "8px 16px", background: "#eef7f4", color: "#174940"}}>
    پیش‌نمایش بانک: داده‌ها نمونه‌اند و تأیید، پرداخت یا دسترسی واقعی ایجاد نمی‌شود.
  </p>;
}
