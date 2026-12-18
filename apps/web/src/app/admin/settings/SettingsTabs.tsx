import Link from "next/link";

const tabs = [
  ["عمومی", "/admin/settings"],
  ["ماشین‌حساب", "/admin/settings/calculator"],
  ["سایت", "/admin/settings/website"],
  ["اتصال سرویس‌ها (API)", "/admin/settings/integrations"],
  ["طرح‌های مالی", "/admin/settings/financial-products"],
  ["طرح‌های عضویت", "/admin/settings/membership-plans"],
] as const;

export default function SettingsTabs({ activePath }: { activePath: string }) {
  const currentPath = activePath.startsWith("/admin/settings/sms") ? "/admin/settings/integrations" : activePath;
  return <nav className="admin-settings__tabs" dir="rtl" aria-label="بخش‌های تنظیمات">
    {tabs.map(([label, href]) => <Link className={`admin-settings__tab${href === currentPath ? " admin-settings__tab--active" : ""}`} href={href} key={href} aria-current={href === currentPath ? "page" : undefined}>{label}</Link>)}
  </nav>;
}
