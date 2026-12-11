type TransactionTone = "success" | "warning" | "danger";

export type Transaction = {
  id: string;
  flow: string;
  caseRef: string;
  route: string;
  amount: string;
  date: string;
  status: string;
  tone: TransactionTone;
  slug: string;
};

export const transactions: Transaction[] = [
  {
    id: "TRX-۸۴۲۷۱",
    flow: "وجه مستأجر",
    caseRef: "۱۴۰۵-۸۳۲۱",
    route: "چارخونه ← کارگزاری",
    amount: "۱۵۰٬۰۰۰٬۰۰۰ تومان",
    date: "۱۴۰۵/۰۶/۰۸",
    status: "ثبت‌شده",
    tone: "success",
    slug: "TRX-A4271",
  },
  {
    id: "TRX-۸۴۲۶۴",
    flow: "اصل تأمین مالی",
    caseRef: "۱۴۰۵-۸۳۲۱",
    route: "بانک نمونه ← کارگزاری",
    amount: "۵۰۰٬۰۰۰٬۰۰۰ تومان",
    date: "۱۴۰۵/۰۶/۰۸",
    status: "ثبت‌شده",
    tone: "success",
    slug: "TRX-A4264",
  },
  {
    id: "TRX-۸۴۲۳۸",
    flow: "سود تجمیعی",
    caseRef: "دوره شهریور",
    route: "کارگزاری ← چارخونه",
    amount: "۲٬۴۶۰٬۰۰۰٬۰۰۰ تومان",
    date: "۱۴۰۵/۰۶/۰۸",
    status: "آماده انتقال",
    tone: "warning",
    slug: "TRX-A4238",
  },
  {
    id: "TRX-۸۴۱۹۶",
    flow: "وجه مستأجر",
    caseRef: "—",
    route: "چارخونه ← کارگزاری",
    amount: "۲۲۰٬۰۰۰٬۰۰۰ تومان",
    date: "۱۴۰۵/۰۶/۰۷",
    status: "نیازمند تطبیق",
    tone: "warning",
    slug: "TRX-A4196",
  },
  {
    id: "TRX-۸۴۱۶۳",
    flow: "اصل منبع صندوق",
    caseRef: "۱۴۰۵-۸۱۹۴",
    route: "صندوق نمونه ← کارگزاری",
    amount: "۷۵۰٬۰۰۰٬۰۰۰ تومان",
    date: "۱۴۰۵/۰۶/۰۷",
    status: "ثبت‌شده",
    tone: "success",
    slug: "TRX-A4163",
  },
  {
    id: "TRX-۸۴۰۸۸",
    flow: "سهم چارخونه از درآمد",
    caseRef: "تسویه همکاری",
    route: "کارگزاری ← چارخونه",
    amount: "۳۵٬۵۰۰٬۰۰۰ تومان",
    date: "۱۴۰۵/۰۶/۰۶",
    status: "ناموفق",
    tone: "danger",
    slug: "TRX-A4088",
  },
  {
    id: "TRX-۸۴۰۵۱",
    flow: "وجه مستأجر",
    caseRef: "۱۴۰۵-۸۰۷۷",
    route: "چارخونه ← کارگزاری",
    amount: "۱۸۰٬۰۰۰٬۰۰۰ تومان",
    date: "۱۴۰۵/۰۶/۰۶",
    status: "ثبت‌شده",
    tone: "success",
    slug: "TRX-A4051",
  },
  {
    id: "TRX-۸۳۹۷۴",
    flow: "اصل تأمین مالی",
    caseRef: "۱۴۰۵-۷۹۶۳",
    route: "بانک نمونه ← کارگزاری",
    amount: "۶۲۰٬۰۰۰٬۰۰۰ تومان",
    date: "۱۴۰۵/۰۶/۰۵",
    status: "ثبت‌شده",
    tone: "success",
    slug: "TRX-A3974",
  },
];

