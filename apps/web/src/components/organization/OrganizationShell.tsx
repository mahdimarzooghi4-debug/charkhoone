"use client";

import { usePathname } from "next/navigation";
import { OrganizationSidebar } from "@/components/organization/OrganizationSidebar";

export function OrganizationShell({ children }: Readonly<{ children: React.ReactNode }>) {
  const pathname = usePathname();
  const isAuthRoute = pathname === "/organization/login" || pathname.startsWith("/organization/login/");

  if (isAuthRoute) {
    return <main className="org-auth-shell">{children}</main>;
  }

  return (
    <div className="org-shell">
      <main className="org-shell__main">
        <p role="note" dir="rtl" style={{margin:0,padding:"8px 16px",background:"#eef7f4",color:"#174940"}}>
          پیش‌نمایش سازمان: همهٔ داده‌ها نمونه‌اند؛ هیچ معرفی، همگام‌سازی، پرداخت یا دسترسی واقعی ایجاد نمی‌شود.
        </p>
        {children}
      </main>
      <OrganizationSidebar />
    </div>
  );
}
