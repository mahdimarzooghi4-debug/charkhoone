import { adminUserDigits } from "@/lib/adminUserDisplay";
import { notFound } from "next/navigation";
import Link from "next/link";
import { getPilotPayment, pilotApiRequest, isAdminPreviewMode, PilotApiError, type PilotPaymentQueueItem } from "@/lib/pilotOperations";
import { formatPaymentKind, formatPaymentStatus, paymentStatusTone } from "@/lib/adminPaymentLabels";
import { dashboardRial } from "@/lib/adminDashboardValues";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import {parseStaffPaymentDetail,type StaffPaymentDetail} from "@/lib/staffPaymentDetail";
import {isPaymentDetailPath} from "@/lib/adminRoutePolicy";

type PaymentTone = "success" | "warning" | "neutral" | "danger";

type PaymentDetail = {
  routeId: string;
  paymentId: string;
  user: string;
  role: string;
  caseId: string;
  type: string;
  amount: string;
  status: string;
  statusTone: PaymentTone;
  time: string;
  partner: string;
};

const payments: Record<string, PaymentDetail> = {
  "payment-1182": {
    routeId: "payment-1182",
    paymentId: "PAY-1405-8421",
    user: "علی رضایی",
    role: "مستأجر",
    caseId: "CS-1405-1182",
    type: "تسویه مالک",
    amount: "۲۴٬۰۰۰٬۰۰۰ تومان",
    status: "موفق",
    statusTone: "success",
    time: "امروز ۱۴:۳۲",
    partner: "بانک نمونه",
  },
  "payment-1181": { routeId: "payment-1181", paymentId: "—", user: "مریم احمدی", role: "مستأجر", caseId: "CS-1405-1181", type: "پرداخت مستأجر", amount: "۱۸٬۰۰۰٬۰۰۰ تومان", status: "در انتظار", statusTone: "warning", time: "امروز ۱۳:۰۵", partner: "بانک نمونه" },
  "payment-1178": { routeId: "payment-1178", paymentId: "—", user: "رضا کاظمی", role: "کاربر", caseId: "CS-1405-1178", type: "تأمین مالی", amount: "۳۵٬۰۰۰٬۰۰۰ تومان", status: "موفق", statusTone: "success", time: "امروز ۱۲:۴۰", partner: "بانک نمونه" },
  "payment-1176": { routeId: "payment-1176", paymentId: "—", user: "سارا محمدی", role: "کاربر", caseId: "CS-1405-1176", type: "تسویه مالک", amount: "۲۲٬۰۰۰٬۰۰۰ تومان", status: "ناموفق", statusTone: "danger", time: "امروز ۱۱:۲۲", partner: "بانک نمونه" },
  "payment-1170": { routeId: "payment-1170", paymentId: "—", user: "نگار کریمی", role: "مستأجر", caseId: "CS-1405-1170", type: "پرداخت مستأجر", amount: "۱۶٬۰۰۰٬۰۰۰ تومان", status: "موفق", statusTone: "success", time: "امروز ۱۰:۴۸", partner: "بانک نمونه" },
  "payment-1168": { routeId: "payment-1168", paymentId: "—", user: "حسین جعفری", role: "کاربر", caseId: "CS-1405-1168", type: "تسویه مالک", amount: "۲۱٬۰۰۰٬۰۰۰ تومان", status: "موفق", statusTone: "success", time: "دیروز", partner: "بانک نمونه" },
  "payment-1163": { routeId: "payment-1163", paymentId: "—", user: "محمد مرادی", role: "کاربر", caseId: "CS-1405-1163", type: "تطبیق مالی", amount: "۴۵٬۰۰۰٬۰۰۰ تومان", status: "نیازمند بررسی", statusTone: "warning", time: "دیروز", partner: "بانک نمونه" },
  "payment-1159": { routeId: "payment-1159", paymentId: "—", user: "زهرا یوسفی", role: "مستأجر", caseId: "CS-1405-1159", type: "پرداخت مستأجر", amount: "۱۹٬۰۰۰٬۰۰۰ تومان", status: "موفق", statusTone: "success", time: "۲ روز پیش", partner: "بانک نمونه" },
  "payment-1156": { routeId: "payment-1156", paymentId: "—", user: "الهام یوسفی", role: "کاربر", caseId: "CS-1405-1156", type: "تسویه مالک", amount: "۲۰٬۰۰۰٬۰۰۰ تومان", status: "در انتظار", statusTone: "warning", time: "۲ روز پیش", partner: "بانک نمونه" },
  "payment-1150": { routeId: "payment-1150", paymentId: "—", user: "نرگس اکبری", role: "مستأجر", caseId: "CS-1405-1150", type: "پرداخت مستأجر", amount: "۲۳٬۰۰۰٬۰۰۰ تومان", status: "موفق", statusTone: "success", time: "۳ روز پیش", partner: "بانک نمونه" },
};

type PageProps = {
  params: Promise<{ id: string }>;
};

function Badge({ children, tone = "neutral" }: { children: React.ReactNode; tone?: PaymentTone }) {
  return <span className={`admin-payment-detail__badge admin-payment-detail__badge--${tone}`}>{children}</span>;
}

async function StaffPaymentDetailPage({id,queueAllowed}:{id:string;queueAllowed:boolean}){
  if(!isPaymentDetailPath("/admin/payments/"+id)||id!==id.toLowerCase())notFound();
  const back=queueAllowed?"/admin/payments":"/admin";
  let data:StaffPaymentDetail|null=null;
  try{data=parseStaffPaymentDetail(await pilotApiRequest<unknown>("/api/v1/internal-staff/operations/payments/"+id),id);}
  catch(error){if(error instanceof PilotApiError&&error.status===404)notFound();}
  if(!data)return <section className="admin-payment-detail"><header className="admin-payment-detail__header"><Link href={back}>بازگشت</Link><h1>جزئیات پرداخت</h1></header><p role="alert">اطلاعات این پرداخت در دسترس نیست.</p></section>;
  const formatDate=(v:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(v));
  const evidence=[["ذی‌نفع",data.hasRecordedBeneficiary],["تراکنش خارجی",data.hasExternalTransaction],["مرجع پیگیری",data.hasExternalReference],["نتیجه بررسی",data.hasReason]] as const;
  return <section className="admin-payment-detail" dir="rtl">
    <header className="admin-payment-detail__header"><Link className="admin-payment-detail__back" href={back}>{queueAllowed?"بازگشت به پرداخت‌ها":"بازگشت به داشبورد"}</Link><div className="admin-payment-detail__heading"><h1>جزئیات پرداخت</h1><p>مشاهده در محدوده دسترسی کارمند چارخونه</p></div></header>
    <section className="admin-payment-detail__panel admin-payment-detail__summary"><h2>خلاصه پرداخت</h2><div className="admin-payment-detail__summary-grid">
      <article><span>وضعیت دستور پرداخت</span><strong><Badge tone={paymentStatusTone(data.paymentStatus)}>{formatPaymentStatus(data.paymentStatus)}</Badge></strong><small>{formatDate(data.updatedAtUtc)}</small></article>
      <article><span>مبلغ دستور پرداخت</span><strong>{dashboardRial(data.amountRial)}</strong><small>مقدار ثبت‌شده</small></article>
      <article><span>نوع پرداخت</span><strong>{formatPaymentKind(data.kind)}</strong><small>ماه {data.contractMonthNumber.toLocaleString("fa-IR")} قرارداد</small></article>
      <article><span>نتیجه تراکنش خارجی</span><strong>{data.externalTransactionStatus ? formatPaymentStatus(data.externalTransactionStatus) : "ثبت نشده"}</strong></article>
    </div></section>
    <section className="admin-payment-detail__panel admin-payment-detail__detail-panel"><h2>وضعیت شواهد</h2><div className="admin-payment-detail__detail-list">
      {evidence.map(([label,exists])=><div key={label} className="admin-payment-detail__detail-row"><div><span>{label}</span><strong>{exists?"ثبت‌شده":"ثبت نشده"}</strong></div></div>)}
      <div className="admin-payment-detail__detail-row"><div><span>سررسید</span><strong>{formatDate(data.dueAtUtc)}</strong></div></div>
    </div></section>
    <p>این اطلاعات فقط برای مشاهده است و امکان تغییر وضعیت یا انتقال وجه را فراهم نمی‌کند.</p>
  </section>;
}

export default async function AdminPaymentDetailPage({ params }: PageProps) {
  const access=await readAdminPanelAccess();
  if(access.mode==="staff"){
    if(access.operations.canReadPaymentDetail!==true||isAdminPreviewMode())return <p role="alert">دسترسی تأیید نشد.</p>;
    const {id}=await params;return <StaffPaymentDetailPage id={id} queueAllowed={access.operations.canReadPaymentQueue}/>;
  }
  if (access.mode !== "admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  if (!isAdminPreviewMode()) {
    const {id} = await params;
    let data: PilotPaymentQueueItem;
    try { data = await getPilotPayment(id); }
    catch (error) {
      if (error instanceof PilotApiError && error.status===404) notFound();
      return <section className="admin-payment-detail"><header className="admin-payment-detail__header"><Link href="/admin/payments">بازگشت به پرداخت‌ها</Link><h1>جزئیات پرداخت</h1></header><section className="admin-payment-detail__panel" role="alert">اطلاعات تراکنش در دسترس نیست؛ دوباره تلاش کنید.</section></section>;
    }
    const rows = [
      ["دستور پرداخت",data.paymentInstructionId ? "ثبت‌شده" : null], ["تعهد ماهانه",data.monthlyObligationId ? "ثبت‌شده" : null],
      ["قرارداد",data.contractId ? "ثبت‌شده" : null], ["ذی‌نفع ثبت‌شده",data.beneficiaryId ? "ثبت‌شده" : null],
      ["ارائه‌دهنده",data.provider], ["تراکنش بانکی",data.externalTransactionId ? "ثبت‌شده" : null],
      ["شناسه پیگیری خارجی",data.externalReference], ["نتیجه بررسی",data.reasonCode ? "ثبت‌شده" : null],
    ];
    const formatDate = (value:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(value));
    return <section className="admin-payment-detail" data-name="Admin / Payment Detail">
      <header className="admin-payment-detail__header"><Link className="admin-payment-detail__back" href="/admin/payments">بازگشت به پرداخت‌ها</Link><div className="admin-payment-detail__heading"><h1>جزئیات پرداخت</h1><p>مشاهده اطلاعات ثبت‌شده دستور پرداخت و نتیجه بررسی تراکنش</p></div></header>
      <section className="admin-payment-detail__panel admin-payment-detail__summary">
        <h2>خلاصه پرداخت</h2><div className="admin-payment-detail__summary-grid">
          <article><span>وضعیت دستور پرداخت</span><strong><Badge tone={paymentStatusTone(data.paymentStatus)}>{formatPaymentStatus(data.paymentStatus)}</Badge></strong><small>{formatDate(data.updatedAtUtc)}</small></article>
          <article><span>مبلغ دستور پرداخت</span><strong>{dashboardRial(data.amountRial)}</strong><small>مقدار ثبت‌شده</small></article>
          <article><span>نوع پرداخت</span><strong>{formatPaymentKind(data.kind)}</strong><small>ماه {data.contractMonthNumber.toLocaleString("fa-IR")} قرارداد</small></article>
          <article><span>نتیجه بررسی تراکنش خارجی</span><strong>{data.externalTransactionStatus ? formatPaymentStatus(data.externalTransactionStatus) : "ثبت نشده"}</strong><small>مستقل از وضعیت دستور پرداخت</small></article>
        </div></section>
      <section className="admin-payment-detail__panel admin-payment-detail__detail-panel"><h2>اطلاعات و شواهد ثبت‌شده</h2><div className="admin-payment-detail__detail-list">
        {rows.map(([label,value])=><div key={label} className="admin-payment-detail__detail-row"><div><span>{label}</span><strong><bdi>{value ? /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value) ? "ثبت‌شده" : adminUserDigits(value) : "ثبت نشده"}</bdi></strong></div></div>)}
        <div className="admin-payment-detail__detail-row"><div><span>سررسید</span><strong>{formatDate(data.dueAtUtc)}</strong></div></div>
      </div></section>
      <section className="admin-payment-detail__management"><div className="admin-payment-detail__actions">
        {data.creditApplicationId ? <Link className="admin-payment-detail__action" href={`/admin/cases/${data.creditApplicationId}`}>مشاهده پرونده</Link>:null}
        <Link className="admin-payment-detail__action" href="/admin/payments/reconciliation">کارتابل بررسی مغایرت‌ها</Link>
        <Link className="admin-payment-detail__action" href="/admin/payments/settlements">مشاهده تسویه‌ها</Link>
      </div><div className="admin-payment-detail__management-copy"><h2>پیگیری مالی</h2><p>اطلاعات این صفحه صرفاً خواندنی است. نتیجه بررسی بیرونی به‌تنهایی مجوز تغییر وضعیت یا تسویه نیست.</p></div></section>
    </section>;
  }
  const { id } = await params;
  if (!Object.hasOwn(payments, id)) notFound();
  const item = payments[id];
  const isReferencePayment = item.routeId === "payment-1182";
  const displayPaymentId = item.paymentId === "—" ? item.routeId : item.paymentId;

  return (
    <section className="admin-payment-detail" data-node-id="712:12" data-name="Admin / Payment Detail">
      <header className="admin-payment-detail__header">
        <Link className="admin-payment-detail__back" href="/admin/payments">بازگشت به پرداخت‌ها</Link>
        <div className="admin-payment-detail__heading">
          <h1>جزئیات پرداخت — پیش‌نمایش آزمایشی</h1>
          <p>اطلاعات نمونه؛ بدون تراکنش واقعی. {displayPaymentId} — {item.user}</p>
        </div>
      </header>

      <section className="admin-payment-detail__panel admin-payment-detail__summary">
        <div className="admin-payment-detail__section-heading">
          <h2>خلاصه پرداخت</h2>
          <p>نمای مدیریتی تراکنش، وضعیت تسویه، تطبیق مالی و ارتباط آن با پرونده و کاربر در چارخونه.</p>
        </div>
        <div className="admin-payment-detail__summary-grid">
          <article><span>وضعیت</span><strong>{item.status}</strong><small>{item.time}</small></article>
          <article><span>مبلغ پرداخت</span><strong>{item.amount}</strong><small>تراکنش ثبت‌شده</small></article>
          <article><span>نوع پرداخت</span><strong>{item.type}</strong><small>{item.type === "تسویه مالک" ? "واریز به مالک" : "تراکنش مالی"}</small></article>
          <article><span>کاربر</span><strong>{item.user}</strong><small>{item.role} • پرونده فعال</small></article>
        </div>
      </section>

      <div className="admin-payment-detail__columns">
        <section className="admin-payment-detail__panel admin-payment-detail__detail-panel">
          <div className="admin-payment-detail__section-heading">
            <h2>جزئیات تراکنش و تسویه</h2>
            <p>مشخصات عملیاتی تراکنش و اطلاعات لازم برای پیگیری تسویه و تطبیق مالی.</p>
          </div>
          <div className="admin-payment-detail__detail-list">
            <div className="admin-payment-detail__detail-row">
              <Badge tone="success">مبدأ</Badge>
              <div><span>مبدأ تراکنش</span><strong>چارخونه</strong></div>
            </div>
            <div className="admin-payment-detail__detail-row">
              <Badge tone="success">شبا</Badge>
              <div><span>روش تسویه</span><strong>{item.type === "تسویه مالک" ? "انتقال به شماره شبا" : "انتقال بانکی"}</strong></div>
            </div>
            <div className="admin-payment-detail__detail-row">
              <Badge tone="neutral">بانکی</Badge>
              <div><span>شناسه پیگیری بانکی</span><strong>{isReferencePayment ? "••••۸۴۲۱" : "—"}</strong></div>
            </div>
          </div>
        </section>

        <section className="admin-payment-detail__panel admin-payment-detail__detail-panel">
          <div className="admin-payment-detail__section-heading">
            <h2>وضعیت، تطبیق و کنترل پرداخت</h2>
            <p>آخرین وضعیت پرداخت، نتیجه تطبیق مالی و وضعیت تسویه این تراکنش.</p>
          </div>
          <div className="admin-payment-detail__detail-list">
            <div className="admin-payment-detail__detail-row">
              <Badge tone={item.statusTone}>{item.status}</Badge>
              <div><span>وضعیت پرداخت</span><strong>{item.status === "موفق" ? "موفق و تأیید‌شده" : item.status}</strong></div>
            </div>
            <div className="admin-payment-detail__detail-row">
              <Badge tone={item.status === "ناموفق" || item.status === "نیازمند بررسی" ? "warning" : "success"}>تطبیق</Badge>
              <div><span>تطبیق مالی</span><strong>{item.status === "موفق" ? "تطبیق‌شده • بدون مغایرت" : "نیازمند بررسی"}</strong></div>
            </div>
            <div className="admin-payment-detail__detail-row">
              <Badge tone="neutral">تسویه</Badge>
              <div><span>وضعیت تسویه</span><strong>{item.status === "موفق" ? "تسویه‌شده" : item.status === "در انتظار" ? "در انتظار تسویه" : "نیازمند بررسی"}</strong></div>
            </div>
          </div>
        </section>
      </div>

      <div className="admin-payment-detail__columns admin-payment-detail__columns--lower">
        <section className="admin-payment-detail__panel">
          <div className="admin-payment-detail__section-heading">
            <h2>اطلاعات مرتبط</h2>
            <p>شناسه‌ها و اطلاعات مرتبط برای پیگیری مدیریتی این تراکنش.</p>
          </div>
          <dl className="admin-payment-detail__facts">
            <div><dt>شماره پرونده</dt><dd><span>{item.caseId} (نمونه)</span></dd></div>
            <div><dt>کاربر</dt><dd>{item.user} — {item.role}</dd></div>
            <div><dt>شریک مالی</dt><dd>{item.partner}</dd></div>
            <div><dt>شناسه پرداخت</dt><dd>{displayPaymentId}</dd></div>
          </dl>
        </section>

        <section className="admin-payment-detail__panel">
          <div className="admin-payment-detail__section-heading">
            <h2>آخرین رویدادها</h2>
            <p>رویدادهای عملیاتی و مالی این تراکنش به ترتیب جدیدترین مورد.</p>
          </div>
          {isReferencePayment ? (
            <div className="admin-payment-detail__timeline">
              <div><span>تسویه</span><p><strong>پرونده آماده ورود به جریان پرداخت شد</strong><time>امروز ۱۴:۲۶</time></p></div>
              <div><span>شبکه پرداخت</span><p><strong>تسویه مالک به شبکه پرداخت ارسال شد</strong><time>امروز ۱۴:۳۰</time></p></div>
              <div><span>تراکنش</span><p><strong>تراکنش با موفقیت ثبت و تأیید شد</strong><time>امروز ۱۴:۳۲</time></p></div>
              <div><span>تطبیق مالی</span><p><strong>تراکنش با گزارش شبکه پرداخت تطبیق شد</strong><time>امروز ۱۴:۳۴</time></p></div>
            </div>
          ) : (
            <div className="admin-payment-detail__timeline admin-payment-detail__timeline--empty">
              <p>جزئیات رویدادهای این تراکنش در محیط آزمایشی در دسترس نیست.</p>
            </div>
          )}
        </section>
      </div>

      <section className="admin-payment-detail__management" aria-label="مدیریت پرداخت">
        <div className="admin-payment-detail__actions">
          <button className="admin-payment-detail__action" type="button" disabled>ثبت یادداشت</button>
          <Link className="admin-payment-detail__action" href="/admin/payments/settlements">مدیریت تسویه</Link>
          <Link className="admin-payment-detail__action admin-payment-detail__action--warning" href="/admin/payments/reconciliation">تطبیق مالی</Link>
          <button className="admin-payment-detail__action admin-payment-detail__action--primary" type="button" disabled>اصلاح وضعیت</button>
        </div>
        <div className="admin-payment-detail__management-copy">
          <h2>مدیریت پرداخت</h2>
          <p>اصلاح وضعیت، تطبیق مالی و تغییرات تسویه با دلیل و زمان در تاریخچه تراکنش ثبت می‌شوند.</p>
        </div>
      </section>
    </section>
  );
}
