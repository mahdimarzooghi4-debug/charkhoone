import { notFound } from "next/navigation";
import { ManageUserForm } from "./ManageUserForm";

type PanelUser = {
  name: string;
  mobile: string;
  role: string;
  access: string;
  status: "فعال" | "غیرفعال";
};

const users: Record<string, PanelUser> = {
  "ali-rezaei": { name: "علی رضایی", mobile: "۰۹۱۲۳۴۵۶۷۸۹", role: "مدیر پنل", access: "کامل", status: "فعال" },
  "maryam-ahmadi": { name: "مریم احمدی", mobile: "—", role: "عملیات مالی", access: "مالی و انتقال", status: "فعال" },
  "reza-kazemi": { name: "رضا کاظمی", mobile: "—", role: "کارشناس عملیات", access: "پرونده‌ها و منابع", status: "فعال" },
  "sara-mohammadi": { name: "سارا محمدی", mobile: "—", role: "ناظر", access: "فقط مشاهده", status: "غیرفعال" },
};

type PageProps = {
  params: Promise<{ id: string }>;
};

export default async function BrokerageSettingsManageUserPage({ params }: PageProps) {
  const { id } = await params;
  if (!Object.hasOwn(users, id) && !/^preview-[0-9]{10,15}$/u.test(id)) notFound();
  const user = Object.hasOwn(users, id) ? users[id] : null;
  return <ManageUserForm id={id} initial={user} />;
}
