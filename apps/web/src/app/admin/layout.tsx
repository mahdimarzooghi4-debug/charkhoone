import type { Metadata } from "next";
import { AdminShell } from "@/components/admin/AdminShell";
import { readAdminPanelAccess, staffPanelPaths } from "@/lib/adminPanelAccess";
import "./admin.css";
import "./users.css";
import "./preview.css";

export const metadata: Metadata = {
  title: "پنل مدیریت | چارخونه",
  description: "مدیریت کاربران، پرونده‌ها، پرداخت‌ها، همکاران و سرویس‌های چارخونه",
};

export default async function AdminLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  const access = await readAdminPanelAccess();
  return <AdminShell accessMode={access.mode} staffPaths={staffPanelPaths(access)} staffCaseDetail={access.mode === "staff" && access.operations.canReadCaseDetail}>{children}</AdminShell>;
}
