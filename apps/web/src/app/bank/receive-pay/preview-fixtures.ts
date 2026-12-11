export const transactions = [
  { action: "مشاهده", status: "انجام‌شده", tone: "done", id: "TXN-۹۸۳۲۴۰", date: "۱۴۰۵/۰۲/۲۵ — ۱۱:۴۰", amount: "۱۵۰٬۰۰۰٬۰۰۰", caseName: "۱۴۰۵-۸۳۲۱ — محمد رضایی", type: "انتقال وجه مستأجر به کارگزاری" },
  { action: "مشاهده", status: "موفق", tone: "done", id: "TXN-۹۸۴۵۱۲", date: "۱۴۰۵/۰۶/۰۵ — ۱۰:۳۲", amount: "۸۵۰٬۰۰۰٬۰۰۰", caseName: "۱۴۰۵-۶۰۱۲ — علی رضایی", type: "تأمین اصل تسهیلات" },
  { action: "مشاهده", status: "دریافت‌شده", tone: "done", id: "TXN-۹۷۸۳۲۰", date: "۱۴۰۵/۰۳/۳۱ — ۲۳:۵۹", amount: "۳٬۸۵۰٬۰۰۰٬۰۰۰", caseName: "خرداد ۱۴۰۵ — انبوه", type: "واریز سود ماهانه" },
  { action: "پیگیری", status: "در حال پردازش", tone: "processing", id: "TXN-۹۸۳۸۸۱", date: "۱۴۰۵/۰۵/۲۸ — ۱۴:۱۵", amount: "۵۰۰٬۰۰۰٬۰۰۰", caseName: "۱۴۰۵-۵۹۸۷ — سارا کریمی", type: "تأمین اصل تسهیلات" },
  { action: "مشاهده", status: "تسویه‌شده", tone: "done", id: "TXN-۹۸۱۲۰۵", date: "۱۴۰۵/۰۵/۱۵ — ۰۹:۴۸", amount: "۶۲۰٬۰۰۰٬۰۰۰", caseName: "۱۴۰۵-۵۸۴۰ — مهدی نوری", type: "تسویه اصل تسهیلات" },
  { action: "تلاش مجدد", status: "ناموفق", tone: "failed", id: "TXN-۹۷۹۸۴۳", date: "۱۴۰۵/۰۵/۰۲ — ۱۱:۲۰", amount: "۷۲۰٬۰۰۰٬۰۰۰", caseName: "۱۴۰۵-۵۷۹۲ — رضا احمدی", type: "تأمین اصل تسهیلات" },
] as const;

export const fundingCases = [
  { id: "1405-8321", request: "درخواست ۱۴۰۵-۸۳۲۱", name: "محمد رضایی", amount: "۵۰۰٬۰۰۰٬۰۰۰ تومان", href: "/bank/receive-pay/case/1/fund" },
  { id: "1405-7542", request: "درخواست ۱۴۰۵-۷۵۴۲", name: "فاطمه احمدی", amount: "۳۵۰٬۰۰۰٬۰۰۰ تومان", href: "/bank/receive-pay/case/sample/1405-7542" },
] as const;

export function sampleId(value: string) {
  return value.trim().replace(/[۰-۹٠-٩]/gu, digit => String("۰۱۲۳۴۵۶۷۸۹٠١٢٣٤٥٦٧٨٩".indexOf(digit) % 10)).toLocaleLowerCase("fa");
}
