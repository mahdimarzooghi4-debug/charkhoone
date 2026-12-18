import "./settings.css";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";

export default async function AdminSettingsLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  if ((await readAdminPanelAccess()).mode !== "admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  return children;
}
