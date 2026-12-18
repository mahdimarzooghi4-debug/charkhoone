"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { BrandLogo } from "@/components/marketing/BrandLogo";
import { SidebarIcon, type SidebarIconName } from "@/components/organization/OrganizationSidebar";

type AdminNavItem = {
  href: string;
  label: string;
  icon: SidebarIconName;
  exact?: boolean;
};

const navItems: AdminNavItem[] = [
  { href: "/admin", label: "داشبورد", icon: "home", exact: true },
  { href: "/admin/users", label: "کاربران", icon: "personnel" },
  { href: "/admin/cases", label: "پرونده‌ها", icon: "plans" },
  { href: "/admin/payments", label: "پرداخت‌ها", icon: "cases" },
  { href: "/admin/revenue", label: "درآمدهای چارخونه", icon: "revenue" },
  { href: "/admin/partners", label: "همکاران", icon: "personnel" },
  { href: "/admin/settings", label: "تنظیمات", icon: "settings" },
];

function isActive(pathname: string, item: AdminNavItem) {
  if (item.exact) return pathname === item.href;
  return pathname === item.href || pathname.startsWith(`${item.href}/`);
}

export function AdminSidebar({ accessMode = "admin", staffPaths = [], nativeLogout = false }: { accessMode?: "admin" | "staff" | "denied"; staffPaths?: string[]; nativeLogout?: boolean }) {
  const pathname = usePathname();

  return (
    <aside className="admin-sidebar" lang="fa" dir="rtl" aria-label="ناوبری پنل مدیریت">
      <div className="admin-sidebar__brand">
        <BrandLogo className="admin-sidebar__logo" />
        <div className="admin-sidebar__identity">
          <strong>مدیریت چارخونه</strong>
          <span>پنل مدیریت پلتفرم</span>
        </div>
      </div>

      <nav className="admin-sidebar__nav">
        {navItems.filter(item => accessMode === "admin" || (accessMode === "staff" && staffPaths.includes(item.href))).map((item) => {
          const active = isActive(pathname, item);
          return (
            <Link
              key={item.href}
              href={item.href}
              className={["admin-sidebar__link", active ? "admin-sidebar__link--active" : ""].filter(Boolean).join(" ")}
              aria-current={active ? "page" : undefined}
            >
              <SidebarIcon name={item.icon} />
              <span>{item.label}</span>
            </Link>
          );
        })}
      </nav>

      {nativeLogout && accessMode !== "denied" ? (
        <form method="post" action="/admin/logout" className="admin-sidebar__logout-form">
          <button type="submit" className="admin-sidebar__link admin-sidebar__logout">
            <span>خروج از حساب کاربری</span>
            <SidebarIcon name="logout" />
          </button>
        </form>
      ) : (
        <Link href="/admin/login" className="admin-sidebar__link admin-sidebar__logout">
          <span>صفحهٔ ورود مدیران</span>
          <SidebarIcon name="logout" />
        </Link>
      )}
    </aside>
  );
}
