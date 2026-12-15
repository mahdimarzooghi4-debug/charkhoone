"use client";

import { usePathname } from "next/navigation";
import { AdminSidebar } from "@/components/admin/AdminSidebar";

export function AdminShell({ children }: Readonly<{ children: React.ReactNode }>) {
  const pathname = usePathname();
  const isAuthRoute = pathname === "/admin/login" || pathname.startsWith("/admin/login/");

  if (isAuthRoute) {
    return <main className="admin-auth-shell" lang="fa" dir="rtl">{children}</main>;
  }

  // Only the users list is live; its legacy detail route is still a preview.
  const isOperationalRoute = pathname === "/admin" || pathname === "/admin/payments" ||
    pathname === "/admin/users" ||
    pathname === "/admin/cases" || pathname.startsWith("/admin/cases/");

  return (
    <div className="admin-shell" lang="fa" dir="rtl">
      <main className="admin-shell__main">
        <div className="admin-shell__frame">
          {!isOperationalRoute && <p className="admin-shell__preview-note" role="note">پیش‌نمایش: داده‌ها نمونه‌اند. دکمه‌های غیرفعال به سرویس عملیاتی متصل نیستند و هیچ تغییری ثبت نمی‌کنند.</p>}
          {children}
        </div>
      </main>
      <AdminSidebar />
    </div>
  );
}
