"use client";

import { usePathname } from "next/navigation";
import { isCaseDetailPath,isPaymentDetailPath } from "@/lib/adminRoutePolicy";
import { AdminSidebar } from "@/components/admin/AdminSidebar";

export function AdminShell({ children, accessMode = "admin", staffPaths = [], staffCaseDetail = false, staffPaymentDetail=false,nativeLogout = false, previewMode = false }: Readonly<{ children: React.ReactNode; accessMode?: "admin" | "staff" | "denied"; staffPaths?: string[]; staffCaseDetail?: boolean; staffPaymentDetail?:boolean; nativeLogout?: boolean; previewMode?: boolean }>) {
  const pathname = usePathname();
  const isAuthRoute = pathname === "/admin/login" || pathname.startsWith("/admin/login/");

  if (isAuthRoute) {
    return <main className="admin-auth-shell" lang="fa" dir="rtl">{children}</main>;
  }

  const allowed = accessMode === "admin" || (accessMode === "staff" && (staffPaths.includes(pathname) || (staffCaseDetail && isCaseDetailPath(pathname)) || (staffPaymentDetail&&isPaymentDetailPath(pathname))));
  const isOperationalRoute = pathname === "/admin" || pathname === "/admin/payments" || pathname === "/admin/revenue" ||
    (!previewMode && ["/admin/settings", "/admin/users", "/admin/users/internal-staff", "/admin/partners", "/admin/partners/new", "/admin/partners/people", "/admin/partners/brokerage-people"].includes(pathname)) ||
    pathname === "/admin/cases" || pathname.startsWith("/admin/cases/");

  return (
    <div className="admin-shell" lang="fa" dir="rtl">
      <main className="admin-shell__main">
        <div className="admin-shell__frame">
          {accessMode === "admin" && previewMode && !isOperationalRoute && <p className="admin-shell__preview-note" role="note">پیش‌نمایش: داده‌ها نمونه‌اند. دکمه‌های غیرفعال به سرویس عملیاتی متصل نیستند و هیچ تغییری ثبت نمی‌کنند.</p>}
          {allowed ? children : <p role="alert">دسترسی به این بخش تأیید نشد.</p>}
        </div>
      </main>
      <AdminSidebar accessMode={accessMode} staffPaths={staffPaths} nativeLogout={nativeLogout} />
    </div>
  );
}
