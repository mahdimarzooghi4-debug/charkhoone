import type { Metadata } from "next";
import { AdminShell } from "@/components/admin/AdminShell";
import { readAdminPanelAccess, staffPanelPaths, scopedAdminPanelEnabled } from "@/lib/adminPanelAccess";
import { mayShowNativeAdminLogout } from "@/lib/adminRoutePolicy";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import "./admin.css";
import "./users.css";
import "./preview.css";
import "./product.css";

// Admin flags and session-dependent presentation must be read at request time,
// never frozen by a standalone image build with default-off environment variables.
export const dynamic = "force-dynamic";

export const metadata: Metadata = {
  title: "پنل مدیریت | چارخونه",
  description: "مدیریت کاربران، پرونده‌ها، پرداخت‌ها، درآمدها، همکاران و سرویس‌های چارخونه",
};

export default async function AdminLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  const access = await readAdminPanelAccess();
  const previewMode = isAdminPreviewMode();
  // The reviewed VPS gateway owns the native POST logout; other deployments must opt in.
  // Scoped use requires its own independent browser/IdP/Redis acceptance.
  const nativeLogout = mayShowNativeAdminLogout(previewMode, scopedAdminPanelEnabled(),
    process.env.CHARKHOONE_ADMIN_NATIVE_LOGOUT_ENABLED === "true",
    process.env.CHARKHOONE_ADMIN_SCOPED_NATIVE_LOGOUT_ENABLED === "true");
  return <AdminShell nativeLogout={nativeLogout} previewMode={previewMode} accessMode={access.mode} staffPaths={staffPanelPaths(access)} staffCaseDetail={access.mode === "staff" && access.operations.canReadCaseDetail} staffPaymentDetail={access.mode==="staff"&&access.operations.canReadPaymentDetail===true}>{children}</AdminShell>;
}
