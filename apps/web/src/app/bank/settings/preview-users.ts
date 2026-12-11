export type BankUser = {
  slug?: string;
  name: string;
  role: string;
  mobile: string;
  last: string;
  status: "فعال" | "غیرفعال";
  tone: "active" | "inactive";
};

export const baseUsers: BankUser[] = [
  { slug:"ali-rezaei", name:"علی رضایی", role:"مدیر تیم", mobile:"۰۹۱۲•••۱۲۳۴", last:"امروز، ۱۰:۴۵", status:"فعال", tone:"active" },
  { slug:"maryam-ahmadi", name:"مریم احمدی", role:"کارشناس", mobile:"۰۹۱۲•••۵۶۷۸", last:"دیروز، ۱۶:۲۰", status:"فعال", tone:"active" },
  { slug:"hossein-karimi", name:"حسین کریمی", role:"کارشناس", mobile:"۰۹۱۲•••۹۸۷۶", last:"۵ روز پیش", status:"غیرفعال", tone:"inactive" },
];

