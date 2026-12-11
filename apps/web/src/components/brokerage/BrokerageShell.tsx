"use client";

import { usePathname } from "next/navigation";
import { BrokerageSidebar } from "@/components/brokerage/BrokerageSidebar";

export function BrokerageShell({ children }: Readonly<{ children: React.ReactNode }>) {
  const pathname = usePathname();
  const isAuthRoute = pathname === "/brokerage/login" || pathname.startsWith("/brokerage/login/");

  if (isAuthRoute) {
    return <main className="brokerage-auth-shell">{children}</main>;
  }

  return (
    <div className="brokerage-shell">
      <main className="brokerage-shell__main">
        <p role="note" dir="rtl" style={{margin: 0, padding: "8px 16px", background: "#eef7f4", color: "#174940"}}>
          پیش‌نمایش کارگزاری: همهٔ داده‌ها نمونه‌اند؛ هیچ انتقال، همگام‌سازی یا دسترسی واقعی ایجاد نمی‌شود.
        </p>
        {children}
      </main>
      <BrokerageSidebar />
    </div>
  );
}
