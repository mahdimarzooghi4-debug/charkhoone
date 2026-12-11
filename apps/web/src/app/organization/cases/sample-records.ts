type CaseTone = "success" | "warning" | "muted" | "danger";
export type CaseRow = {
  id: string;
  personnel: string;
  plan: string;
  charkhooneh: string;
  charkhoonehTone: CaseTone;
  bank: string;
  bankTone?: CaseTone;
  payment: string;
  paymentTone: CaseTone;
  updatedAt: string;
};

export const sampleCases: CaseRow[] = [
  { id: "1405-128", personnel: "علی رضایی", plan: "طرح حمایتی کارکنان", charkhooneh: "فعال", charkhoonehTone: "success", bank: "تأیید بانک", bankTone: "success", payment: "پرداخت‌شده", paymentTone: "success", updatedAt: "۱۴۰۵/۰۶/۰۸" },
  { id: "1405-127", personnel: "مریم محمدی", plan: "طرح حمایتی کارکنان", charkhooneh: "در بررسی چارخونه", charkhoonehTone: "muted", bank: "—", payment: "—", paymentTone: "muted", updatedAt: "۱۴۰۵/۰۶/۰۸" },
  { id: "1405-126", personnel: "رضا کریمی", plan: "طرح حمایتی کارکنان", charkhooneh: "ارسال‌شده به بانک", charkhoonehTone: "muted", bank: "در انتظار بررسی", payment: "—", paymentTone: "muted", updatedAt: "۱۴۰۵/۰۶/۰۷" },
  { id: "1405-125", personnel: "امیر حسینی", plan: "طرح حمایتی کارکنان", charkhooneh: "نیازمند تکمیل", charkhoonehTone: "warning", bank: "—", payment: "—", paymentTone: "muted", updatedAt: "۱۴۰۵/۰۶/۰۷" },
  { id: "1405-124", personnel: "نگار موسوی", plan: "طرح حمایتی کارکنان", charkhooneh: "تأیید بانک", charkhoonehTone: "success", bank: "تأییدشده", bankTone: "success", payment: "آماده پرداخت", paymentTone: "muted", updatedAt: "۱۴۰۵/۰۶/۰۶" },
  { id: "1405-123", personnel: "حسین جعفری", plan: "طرح حمایتی کارکنان", charkhooneh: "فعال", charkhoonehTone: "success", bank: "تأیید بانک", bankTone: "success", payment: "پرداخت‌شده", paymentTone: "success", updatedAt: "۱۴۰۵/۰۶/۰۵" },
  { id: "1405-122", personnel: "سارا احمدی", plan: "طرح مسکن کارکنان", charkhooneh: "در انتظار اقدام سازمان", charkhoonehTone: "warning", bank: "—", payment: "نیازمند پرداخت", paymentTone: "warning", updatedAt: "۱۴۰۵/۰۶/۰۵" },
  { id: "1405-121", personnel: "زهرا یوسفی", plan: "طرح کارکنان سازمانی", charkhooneh: "ردشده", charkhoonehTone: "danger", bank: "رد بانک", bankTone: "danger", payment: "—", paymentTone: "muted", updatedAt: "۱۴۰۵/۰۶/۰۴" },
  { id: "1405-120", personnel: "محمد نادری", plan: "طرح مسکن کارکنان", charkhooneh: "در بررسی چارخونه", charkhoonehTone: "muted", bank: "—", payment: "—", paymentTone: "muted", updatedAt: "۱۴۰۵/۰۶/۰۴" },
  { id: "1405-119", personnel: "نرگس اکبری", plan: "طرح حمایتی کارکنان", charkhooneh: "ارسال‌شده به بانک", charkhoonehTone: "muted", bank: "در حال بررسی", payment: "—", paymentTone: "muted", updatedAt: "۱۴۰۵/۰۶/۰۳" },
];
