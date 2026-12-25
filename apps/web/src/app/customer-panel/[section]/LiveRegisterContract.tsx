"use client";

import { useActionState, useState, type FormEvent, type ReactNode } from "react";
import { readContractPdf } from "@/app/user/contracts/register/khodnevis-pdf";
import { fieldLabels, type ContractDraft, type ContractField } from "@/app/user/contracts/register/khodnevis-fields";
import { faDate, type RegistrationApplication } from "@/lib/customerPanelData";
import { registrationStatusLabel, type ContractRegistration } from "@/lib/contractRegistrationData";
import { createCustomerDraft } from "./actions";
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

export function LiveRegisterContract({ registration, tracking }: { registration: { application: RegistrationApplication | null } | null; tracking: ContractRegistration | null }) {
  const [draft, setDraft] = useState<ContractDraft | null>(null);
  const [busy, setBusy] = useState(false);
  const [fileName, setFileName] = useState("");
  const [error, setError] = useState("");
  const [role, setRole] = useState<"owner" | "tenant" | null>(null);
  const [state, action, pending] = useActionState(createCustomerDraft, { message: "", ok: false });

  async function read(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    const input = new FormData(event.currentTarget).get("contractPdf");
    if (!(input instanceof File) || !input.size) return;
    setBusy(true); setDraft(null); setRole(null); setError("");
    try { setDraft(await readContractPdf(input)); }
    catch (e) { setError(e instanceof Error ? e.message : "فایل قابل خواندن نیست."); }
    finally { setBusy(false); }
  }
  const application = registration?.application;
  return <>
    <a className={ui.secondary} href="/user/contracts">بازگشت به قراردادها</a>
    <section className={`${cards.contractCard} ${ui.formCard}`}>
      <h2 className={ui.title}>خواندن قرارداد خودنویس</h2>
      <p>در این مرحله فایل فقط در مرورگر شما خوانده می‌شود و هنوز برای بررسی بانک ارسال نشده است. استخراج متن به معنای تأیید اصالت یا ثبت قرارداد نیست.</p>
      <form className={ui.uploadForm} onSubmit={event => void read(event)}>
        <span>فایل PDF اصلی قرارداد</span>
        <div className={ui.filePicker}><input id="live-contract-pdf" name="contractPdf" type="file" accept=".pdf,application/pdf" required disabled={busy}
          className={ui.fileInputHidden} onChange={event => { setFileName(event.target.files?.[0]?.name??""); setDraft(null); setRole(null); setError(""); }} />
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
      <p role="note">نقش و اطلاعات این فایل صرفاً برای بررسی شماست؛ اتصال قرارداد به حساب نیازمند تطبیق هویت و بررسی رسمی در مرحله بررسی پرونده توسط کارشناس بانک است.</p>
      {role === "owner" && <a className={styles.backLink} href="/user/contracts">مشاهده قراردادهای ثبت‌شده حساب</a>}
      {role === "tenant" && <p>در صورت تمایل می‌توانید پیش‌نویس جداگانه درخواست تأمین مالی ایجاد کنید؛ PDF به آن متصل نمی‌شود.</p>}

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
          {label:"وضعیت",value:Object.hasOwn(labels, application.status) ? labels[application.status] : "وضعیت ثبت‌شده: " + application.status},
          {label:"آخرین تغییر",value:faDate(application.updatedAtUtc)}
        ]}/>
        {(application.status === "ExternalChecksPending" || application.status === "ExternalCheckIndeterminate") && <a className={styles.backLink} href="/user/contracts/register/credit-verification">اعتبارسنجی و کد تأیید شرکت</a>}
      </> : <p>درخواستی برای این حساب ثبت نشده است.</p>}
      {registration && tracking?.canCreateDraft && !application && role === "tenant" && !state.ok && <form action={action} className={styles.previewForm}>
        <label className={ui.draftConsent}><input type="checkbox" name="confirmDraft" value="yes" required /><span>ایجاد پیش‌نویس بدون تعهد مالی را می‌پذیرم.</span></label>
        <button type="submit" className={styles.primaryAction} disabled={pending}>{pending ? "در حال ثبت…" : "ایجاد پیش‌نویس درخواست تأمین مالی"}</button>
      </form>}
      {state.message && <p role={state.ok ? "status" : "alert"}>{state.message}</p>}
      <p className={ui.notice} role="note">بررسی رسمی خودنویس توسط کارشناس بانک در مرحله بررسی پرونده انجام می‌شود. ثبت قطعی قرارداد نیازمند بررسی رسمی و تطبیق معتبر شماره موبایل و کد ملی است. در این مرحله هیچ استعلام یا درخواست نهایی ارسال نمی‌شود.</p>
    </section>
  </>;
}
