export type Status = "ready" | "review" | "approved" | "rejected";

export type RequestRow = {
  applicant: string;
  contract: string;
  plan: string;
  amount: string;
  time: string;
  status: Status;
};

export const requests: RequestRow[] = [
  { applicant: "محمد رضایی", contract: "۱۴۰۵-۸۳۲۱", plan: "طرح مسکن ویژه", amount: "۵۰۰٬۰۰۰٬۰۰۰ تومان", time: "امروز، ۱۰:۴۵", status: "ready" },
  { applicant: "فاطمه احمدی", contract: "۱۴۰۵-۷۵۴۲", plan: "طرح مسکن ویژه", amount: "۳۵۰٬۰۰۰٬۰۰۰ تومان", time: "دیروز، ۱۴:۳۰", status: "review" },
  { applicant: "علی محمدی", contract: "۱۴۰۵-۶۱۰۳", plan: "طرح مسکن جوانان", amount: "۲۸۰٬۰۰۰٬۰۰۰ تومان", time: "۱۴۰۴/۰۶/۱۵", status: "approved" },
  { applicant: "سارا کریمی", contract: "۱۴۰۵-۵۹۸۷", plan: "طرح مسکن ویژه", amount: "۴۲۰٬۰۰۰٬۰۰۰ تومان", time: "۱۴۰۴/۰۶/۱۴", status: "rejected" },
  { applicant: "رضا حسینی", contract: "۱۴۰۵-۵۴۳۲", plan: "طرح عمومی بانک", amount: "۶۰۰٬۰۰۰٬۰۰۰ تومان", time: "۱۴۰۴/۰۶/۱۳", status: "approved" },
  { applicant: "مریم نوری", contract: "۱۴۰۵-۵۱۰۰", plan: "طرح مسکن جوانان", amount: "۳۱۰٬۰۰۰٬۰۰۰ تومان", time: "۱۴۰۴/۰۶/۱۲", status: "ready" },
];

export function sampleRequestId(contract: string) {
  return contract.replace(/[۰-۹]/gu, digit => String("۰۱۲۳۴۵۶۷۸۹".indexOf(digit)));
}
