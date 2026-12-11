type PlanStatus = "فعال" | "قابل انتخاب";

export type BankPlanRow = {
  bank: string;
  name: string;
  limit: string;
  interest: string;
  organizationPayment: string;
  eligible: string;
  status: PlanStatus;
  id: string;
};

export const sampleBankPlans: BankPlanRow[] = [
  { bank: "بانک نمونه", name: "طرح کارکنان سازمانی", limit: "تا ۵۰۰ میلیون تومان", interest: "۱۸٪", organizationPayment: "۲۴۰ میلیون / دوره", eligible: "۱۸۶ نفر", status: "فعال", id: "employee-plan" },
  { bank: "بانک توسعه", name: "طرح مسکن کارکنان", limit: "تا ۷۵۰ میلیون تومان", interest: "۱۹٪", organizationPayment: "بدون تعهد", eligible: "۹۴ نفر", status: "فعال", id: "housing-plan" },
  { bank: "بانک نمونه", name: "طرح حمایتی کارکنان", limit: "تا ۳۵۰ میلیون تومان", interest: "۱۷٪", organizationPayment: "پرداخت کامل سازمان", eligible: "۲۲۰ نفر", status: "قابل انتخاب", id: "supportive-employees" },
  { bank: "بانک همکاری", name: "طرح ویژه سازمان‌ها", limit: "تا ۶۰۰ میلیون تومان", interest: "۱۸.۵٪", organizationPayment: "بدون تعهد", eligible: "۳۴۲ نفر", status: "قابل انتخاب", id: "organization-special" },
  { bank: "بانک توسعه", name: "طرح کارکنان جدید", limit: "تا ۴۵۰ میلیون تومان", interest: "۲۰٪", organizationPayment: "۱۲۰ میلیون / دوره", eligible: "۱۲۸ نفر", status: "قابل انتخاب", id: "new-employees" },
  { bank: "بانک همکاری", name: "طرح مسکن ۱۲ ماهه", limit: "تا ۸۰۰ میلیون تومان", interest: "۱۹.۵٪", organizationPayment: "پرداخت کامل سازمان", eligible: "۷۶ نفر", status: "قابل انتخاب", id: "housing-12-month" },
];
