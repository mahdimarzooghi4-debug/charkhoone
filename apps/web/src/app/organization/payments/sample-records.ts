type PaymentTone = "success" | "warning" | "muted";
export type PaymentRow = { id:string; personnel:string; plan:string; type:string; amount:string; status:string; tone:PaymentTone; dueAt:string; action:"پرداخت"|"مشاهده" };

export const samplePayments: PaymentRow[] = [
  { id:"1405-06-18", personnel:"علی رضایی", plan:"طرح حمایتی کارکنان", type:"پرداخت ماهانه", amount:"۲۴٬۰۰۰٬۰۰۰ تومان", status:"نیازمند پرداخت", tone:"warning", dueAt:"۱۴۰۵/۰۶/۱۸", action:"پرداخت" },
  { id:"1405-06-08", personnel:"مریم محمدی", plan:"طرح حمایتی کارکنان", type:"پرداخت ماهانه", amount:"۱۸٬۰۰۰٬۰۰۰ تومان", status:"پرداخت‌شده", tone:"success", dueAt:"۱۴۰۵/۰۶/۰۸", action:"مشاهده" },
  { id:"1405-06-07", personnel:"رضا کریمی", plan:"طرح حمایتی کارکنان", type:"سهم اولیه سازمان", amount:"۳۵٬۰۰۰٬۰۰۰ تومان", status:"پرداخت‌شده", tone:"success", dueAt:"۱۴۰۵/۰۶/۰۷", action:"مشاهده" },
  { id:"1405-06-20", personnel:"امیر حسینی", plan:"طرح حمایتی کارکنان", type:"پرداخت ماهانه", amount:"۲۲٬۰۰۰٬۰۰۰ تومان", status:"پیش‌رو", tone:"muted", dueAt:"۱۴۰۵/۰۶/۲۰", action:"مشاهده" },
  { id:"1405-06-18-2", personnel:"نگار موسوی", plan:"طرح حمایتی کارکنان", type:"پرداخت ماهانه", amount:"۱۶٬۰۰۰٬۰۰۰ تومان", status:"نیازمند پرداخت", tone:"warning", dueAt:"۱۴۰۵/۰۶/۱۸", action:"پرداخت" },
  { id:"1405-06-05", personnel:"حسین جعفری", plan:"طرح حمایتی کارکنان", type:"پرداخت ماهانه", amount:"۲۱٬۰۰۰٬۰۰۰ تومان", status:"پرداخت‌شده", tone:"success", dueAt:"۱۴۰۵/۰۶/۰۵", action:"مشاهده" },
  { id:"1405-06-19", personnel:"سارا احمدی", plan:"طرح مسکن کارکنان", type:"سهم اولیه سازمان", amount:"۴۵٬۰۰۰٬۰۰۰ تومان", status:"نیازمند پرداخت", tone:"warning", dueAt:"۱۴۰۵/۰۶/۱۹", action:"پرداخت" },
  { id:"1405-06-22", personnel:"زهرا یوسفی", plan:"طرح کارکنان سازمانی", type:"پرداخت ماهانه", amount:"۱۹٬۰۰۰٬۰۰۰ تومان", status:"پیش‌رو", tone:"muted", dueAt:"۱۴۰۵/۰۶/۲۲", action:"مشاهده" },
  { id:"1405-06-04", personnel:"محمد نادری", plan:"طرح مسکن کارکنان", type:"پرداخت ماهانه", amount:"۲۰٬۰۰۰٬۰۰۰ تومان", status:"پرداخت‌شده", tone:"success", dueAt:"۱۴۰۵/۰۶/۰۴", action:"مشاهده" },
  { id:"1405-06-18-3", personnel:"نرگس اکبری", plan:"طرح حمایتی کارکنان", type:"پرداخت ماهانه", amount:"۲۳٬۰۰۰٬۰۰۰ تومان", status:"نیازمند پرداخت", tone:"warning", dueAt:"۱۴۰۵/۰۶/۱۸", action:"پرداخت" },
];
