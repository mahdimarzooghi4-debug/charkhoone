"use client";

import { useActionState, useState, type FormEvent, type ReactNode } from "react";
import { readContractPdf } from "@/app/user/contracts/register/khodnevis-pdf";
import { fieldLabels, type ContractDraft, type ContractField } from "@/app/user/contracts/register/khodnevis-fields";
import { faDate, type RegistrationApplication } from "@/lib/customerPanelData";
import { registrationStatusLabel, type ContractRegistration } from "@/lib/contractRegistrationData";
import { saveConfirmedCustomerIntake, confirmCustomerBankSummary } from "./actions";
import { completeSummary,type ConfirmedIntake,type IntakeBankSummary } from "@/lib/customerIntakeData";
import styles from "@/app/user/contracts/register/page.module.css";
import cards from "@/app/user/contracts/page.module.css";
import ui from "./LivePanel.module.css";

const fields = Object.keys(fieldLabels) as ContractField[];
const digits = (value: string) => value.replace(/[0-9]/g, d => "۰۱۲۳۴۵۶۷۸۹"[Number(d)]);
const labels: Record<string, string> = {
  Draft: "پیش‌نویس", IdentityPending: "در انتظار احراز هویت", OrganizationCheckPending: "در انتظار بررسی سازمان",
  PlanSelectionPending: "در انتظار انتخاب طرح", PropertyContractPending: "در انتظار استعلام قرارداد",
  ExternalChecksPending: "در انتظار بررسی تکمیلی", ExternalCheckIndeterminate: "نتیجه بررسی نامشخص",
  NeedsDocuments: "نیازمند مدارک", DecisionReady: "آماده بررسی تصمیم", BankApprovalPending: "در انتظار تأیید بانک",
  FundingPending: "در انتظار تأمین مالی", ApprovedFunded: "تأمین مالی شده", Rejected: "رد شده",
  Withdrawn: "انصراف داده شده", Expired: "منقضی شده",
};

function DetailsTable({label,rows}:{label:string;rows:{label:string;value:ReactNode}[]}) {
  return <div className={ui.detailsTableWrap}>
    <table className={ui.detailsTable} dir="rtl" aria-label={label}>
      <thead><tr><th scope="col">عنوان</th><th scope="col">مقدار</th></tr></thead>
      <tbody>{rows.map(row=><tr key={row.label}><th scope="row">{row.label}</th><td>{row.value}</td></tr>)}</tbody>
    </table>
  </div>;
}

export function LiveRegisterContract({ registration, tracking, intake, bankSummary, intakeAvailable }: { registration: { application: RegistrationApplication | null } | null; tracking: ContractRegistration | null; intake:ConfirmedIntake|null; bankSummary:IntakeBankSummary|null; intakeAvailable:boolean }) {
  const [draft, setDraft] = useState<ContractDraft | null>(intake?.summary??null);
  const [busy, setBusy] = useState(false);
  const [fileName, setFileName] = useState("");
  const [error, setError] = useState("");
  const [role, setRole] = useState<"owner" | "tenant" | null>(intake?"tenant":null);
  const [state, action, pending] = useActionState(saveConfirmedCustomerIntake, { message: "", ok: false });

  const [bankState,bankAction,bankPending]=useActionState(confirmCustomerBankSummary,{message:"",ok:false});
  const [confirmed,setConfirmed]=useState(!!intake);
  async function read(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    const input = new FormData(event.currentTarget).get("contractPdf");
    if (!(input instanceof File) || !input.size) return;
    setBusy(true); setDraft(null); setConfirmed(false); setError("");
    try { setDraft(await readContractPdf(input)); }
    catch (e) { setError(e instanceof Error ? e.message : "فایل قابل خواندن نیست."); }
    finally { setBusy(false); }
  }
  const application = registration?.application;
  return <>
    <a className={ui.secondary} href="/user/contracts">بازگشت به قراردادها</a>
    <nav className={ui.filters} aria-label="مراحل درخواست">{["تأیید خلاصه قرارداد","اعتبارسنجی","جمع‌بندی مشتری","ارسال به بانک","پاسخ بانک"].map((item,i)=><span className={ui.filter} key={item}>{digits(String(i+1))}. {item}</span>)}</nav>
    <section className={`${cards.contractCard} ${ui.formCard}`}>
      <h2 className={ui.title}>خواندن قرارداد خودنویس</h2>
      <p>اطلاعات قرارداد را از فایل اصلی بررسی کنید. فایل هنوز برای بررسی بانک ارسال نشده است.</p>
      <form className={ui.uploadForm} onSubmit={event => void read(event)}>
        <span>فایل PDF اصلی قرارداد</span>
        <div className={ui.filePicker}><input id="live-contract-pdf" name="contractPdf" type="file" accept=".pdf,application/pdf" required disabled={busy}
          className={ui.fileInputHidden} onChange={event => { setFileName(event.target.files?.[0]?.name??""); setDraft(null); setConfirmed(false); setError(""); }} />
        <label htmlFor="live-contract-pdf" className={ui.secondary}>انتخاب فایل PDF</label><span className={ui.fileName} aria-live="polite">{fileName||"هنوز فایلی انتخاب نشده است"}</span></div>
        <p className={styles.previewHint}>حداکثر ۵ مگابایت؛ عکس و اسکن پذیرفته نمی‌شود.</p>
        <button type="submit" disabled={busy} className={ui.primary}>{busy ? "در حال خواندن فایل…" : "خواندن فایل"}</button>
        {error && <p role="alert" className={styles.previewError}>{error}</p>}
      </form>
    </section>
    {draft && <section className={cards.contractCard}>
      <h2>اطلاعات استخراج‌شده از قرارداد</h2>
      <DetailsTable label="اطلاعات استخراج‌شده از قرارداد" rows={[
        {label:"کد رهگیری",value:draft.trackingCode ? <bdi dir="ltr">{digits(draft.trackingCode.value)}</bdi> : <span className={ui.missingValue}>در فایل پیدا نشد</span>},
        ...fields.map(field => {
          const extracted=draft[field];
          return {label:fieldLabels[field],value:extracted ? <><bdi>{digits(extracted.value)}</bdi><small className={ui.sourcePage}>صفحه {digits(String(extracted.page))}</small></> : <span className={ui.missingValue}>در فایل پیدا نشد</span>};
        })
      ]}/>
    </section>}
    <section className={`${cards.contractCard} ${ui.formCard}`}>
      <h2 className={ui.title}>ثبت و پیگیری قرارداد</h2>
      <fieldset className={ui.roleField}><legend>نقش شما در قرارداد</legend>
        <label><input type="radio" name="reviewRole" checked={role === "owner"} onChange={() => setRole("owner")} /> مالک</label>
        <label><input type="radio" name="reviewRole" checked={role === "tenant"} onChange={() => setRole("tenant")} /> مستأجر</label>
      </fieldset>
      <p role="note">نقش خود را انتخاب کنید. قرارداد پس از احراز هویت و بررسی کارشناس بانک ثبت می‌شود.</p>
      {role === "owner" && <a className={styles.backLink} href="/user/contracts">مشاهده قراردادهای ثبت‌شده حساب</a>}
      {role === "tenant" && <p>پس از تأیید خلاصه، پیش‌نویس را ذخیره کنید یا ادامه دهید.</p>}

      {tracking ? <>
        <DetailsTable label="وضعیت تطبیق هویت و ثبت قرارداد" rows={[
          {label:"تطبیق شماره موبایل و کد ملی",value:tracking.identityVerified ? "تأیید شده" : "تأیید نشده"},
          {label:"وضعیت ثبت رسمی",value:registrationStatusLabel(tracking.registrationStatus)},
          ...(!tracking.canLookupContract ? [{label:"بررسی رسمی خودنویس",value:"استعلام رسمی خودنویس هنوز در دسترس نیست."}] : [])
        ]}/>
        {tracking.contractId && <a className={styles.backLink} href={`/user/receive-pay?contractId=${encodeURIComponent(tracking.contractId)}`}>مشاهده وضعیت قرارداد ثبت‌شده</a>}
      </> : <p role="status">وضعیت استعلام در دسترس نیست.</p>}
      <h2 className={ui.title}>آخرین درخواست تأمین مالی</h2>
      <div className={ui.actions}><a className={ui.secondary} href="/user/contracts/register/plans">مشاهده طرح‌های تأمین مالی بانک‌ها</a>
      <a className={ui.secondary} href="/user/contracts/register/plans/membership">طرح‌ها و عضویت‌های من</a></div>
      {!registration ? <p role="status">وضعیت درخواست در دسترس نیست.</p> : application ? <>
        <DetailsTable label="آخرین درخواست تأمین مالی" rows={[
          {label:"شناسه درخواست",value:<bdi dir="ltr">{application.creditApplicationId}</bdi>},
          {label:"وضعیت",value:Object.hasOwn(labels, application.status) ? labels[application.status] : "وضعیت نامشخص"},
          {label:"آخرین تغییر",value:faDate(application.updatedAtUtc)}
        ]}/>
        {(application.status === "ExternalChecksPending" || application.status === "ExternalCheckIndeterminate") && <a className={styles.backLink} href="/user/contracts/register/credit-verification">اعتبارسنجی و کد تأیید شرکت</a>}
      </> : <p>درخواستی برای این حساب ثبت نشده است.</p>}
      {intakeAvailable&&registration&&role==="tenant"&&draft&&(!application||application.status==="Draft")&&<form action={action} className={styles.previewForm}>
        <input type="hidden" name="summary" value={JSON.stringify(draft)}/>
        <label className={ui.draftConsent}><input type="checkbox" name="confirmSummary" value="yes" checked={confirmed} onChange={e=>setConfirmed(e.target.checked)} required/><span>خلاصه با اصل قرارداد مطابقت دارد.</span></label>
        {!tracking?.identityVerified&&<label className={ui.draftConsent}><input type="checkbox" name="confirmIdentity" value="yes"/><span>با تطبیق هویت موافقم. هزینه استعلام با چارخونه است.</span></label>}
        {!completeSummary(draft)&&<p role="alert">اطلاعات ضروری قرارداد کامل نیست.</p>}
        <div className={ui.actions}><button type="submit" name="intent" value="next" className={styles.primaryAction} disabled={pending||!confirmed||!completeSummary(draft)}>بعدی</button>
        <button type="submit" name="intent" value="draft" className={ui.secondary} disabled={pending||!confirmed||!completeSummary(draft)}>ذخیره پیش‌نویس</button></div>
      </form>}
      {application?.status==="DecisionReady"&&bankSummary&&<section className={cards.contractCard}><h2>جمع‌بندی درخواست</h2>
        <DetailsTable label="شرایط درخواست" rows={[{label:"رتبه اعتباری",value:bankSummary.grade},{label:"طرح",value:bankSummary.planTitle},{label:"سقف قابل درخواست (ریال)",value:digits(bankSummary.maximumEligibleLoanRial)},{label:"رهن کامل معادل (ریال)",value:digits(bankSummary.fullDepositRial)},{label:"آورده برآوردی (ریال)",value:digits(bankSummary.estimatedContributionRial)},{label:"مدت",value:digits(String(bankSummary.termMonths))+" ماه"},{label:"شرایط سود",value:bankSummary.interestTerms}]}/>
        <form action={bankAction}><input type="hidden" name="applicationId" value={bankSummary.applicationId}/><input type="hidden" name="revision" value={bankSummary.revision}/><label className={ui.draftConsent}><input type="checkbox" name="confirmBank" value="yes" required disabled={!bankSummary.canSend||bankPending}/><span>شرایط را خواندم و ارسال به بانک را تأیید می‌کنم.</span></label><button className={ui.primary} disabled={!bankSummary.canSend||bankPending}>ارسال به بانک</button></form>
        {!bankSummary.canSend&&<p>ارسال به بانک هنوز در دسترس نیست.</p>}{bankState.message&&<p role="status">{bankState.message}</p>}
      </section>}
      {application?.status==="ApprovedFunded"&&<a className={ui.primary} href="/user/contracts/register/plans/membership">تهیه یا استفاده از عضویت چارخونه</a>}
      {state.message && <p role={state.ok ? "status" : "alert"}>{state.message}</p>}
      <p className={ui.notice} role="note">ثبت قطعی پس از تطبیق شماره موبایل و کد ملی و بررسی رسمی خودنویس توسط کارشناس بانک انجام می‌شود. ارسال به بانک پس از اعتبارسنجی و تأیید جمع‌بندی انجام می‌شود.</p>
    </section>
  </>;
}
