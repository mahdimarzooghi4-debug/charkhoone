"use client";

import { useState, type FormEvent } from "react";
import { useRouter } from "next/navigation";
import Link from "next/link";
import styles from "./page.module.css";
import { UserPanelSidebar } from "@/components/user/UserPanelSidebar";
import { useContractDraft, type ContractRole } from "../../ContractDraftContext";
import { fieldLabels, plainContractText, type ContractDraft, type ContractField } from "../khodnevis-fields";

const contractFields: ContractField[] = ["start", "end", "depositRial", "rentRial"];
const propertyFields: ContractField[] = ["address", "postalCode", "plate", "unit"];
const partyFields: ContractField[] = ["owner", "tenant"];

function DetailCard({ title, fields, draft }: { title: string; fields: ContractField[]; draft: ContractDraft }) {
  return <section className={styles.detailCard}>
    <h2>{title}</h2>
    <div className={styles.detailList}>{fields.map(field => {
      const current = draft[field];
      const optional = ["plate", "postalCode", "unit"].includes(field);
      return <div key={field} className={styles.detailRow}>
        <input id={field} name={field} defaultValue={current?.value ?? ""} required={!optional}
          className={styles.contractField} autoComplete="off" maxLength={field === "address" ? 280 : 100} />
        <label htmlFor={field} className={styles.detailLabel}>
          {fieldLabels[field]}{current?.page ? ` · صفحه ${current.page.toLocaleString("fa-IR")}` : " · تکمیل دستی"}
        </label>
      </div>;
    })}</div>
  </section>;
}

export default function ContractLookupResultPage() {
  const router = useRouter();
  const { draft, confirmDraft } = useContractDraft();
  const [selectedRole, setSelectedRole] = useState<ContractRole | null>(null);
  const [problem, setProblem] = useState("");
  const nextHref = selectedRole === "owner"
    ? "/user/contracts/123456789012/owner/connected?source=pdf"
    : "/user/contracts/register/plans";

  function confirm(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!selectedRole || !draft) return;
    const form = new FormData(event.currentTarget);
    const reviewed: ContractDraft = {};
    for (const field of [...contractFields, ...propertyFields, ...partyFields]) {
      const raw = String(form.get(field) ?? "").trim();
      const normalized = plainContractText(raw);
      const value = field === "depositRial" || field === "rentRial" ? normalized.replace(/[,٬]/gu, "")
        : ["start", "end", "postalCode"].includes(field) ? normalized : raw;
      if (!value) {
        if (["plate", "postalCode", "unit"].includes(field)) continue;
        setProblem("همهٔ فیلدهای ضروری را تکمیل کنید."); return;
      }
      if (((field === "depositRial" || field === "rentRial") && !/^\d{1,18}$/u.test(value))
        || (field === "postalCode" && !/^\d{10}$/u.test(value))
        || ((field === "start" || field === "end") && !/^1[34]\d{2}\/(?:0?[1-9]|1[0-2])\/(?:0?[1-9]|[12]\d|3[01])$/u.test(value))) {
        setProblem(`قالب فیلد «${fieldLabels[field]}» را بررسی کنید.`); return;
      }
      reviewed[field] = { value, page: value === draft[field]?.value ? draft[field]!.page : 0 };
    }
    const compareDate = (value: string) => value.split("/").map(part => part.padStart(2, "0")).join("");
    if (compareDate(reviewed.start!.value) >= compareDate(reviewed.end!.value)) {
      setProblem("تاریخ پایان باید بعد از تاریخ شروع باشد."); return;
    }
    confirmDraft(reviewed, selectedRole);
    router.push(nextHref);
  }

  return (
    <main className={styles.page} data-node-id="150:761">
      <section className={styles.mainContent}>
        <header className={styles.headerBar}>
          <Link href="/user/contracts/register" className={styles.backButton} aria-label="بازگشت">‹</Link>
          <div className={styles.headerRight}><h1>بازبینی اطلاعات قرارداد</h1></div>
        </header>
        <section className={styles.pageHeader}>
          <p>قراردادها / ثبت قرارداد</p><h2>{draft ? "اطلاعات خوانده‌شده از PDF" : "فایل قرارداد انتخاب نشده"}</h2>
          {draft && <p>فیلدها را با قرارداد تطبیق دهید، موارد خالی را تکمیل کنید و نقش‌تان را انتخاب کنید.</p>}
        </section>
        {!draft ? <Link href="/user/contracts/register" className={styles.primaryAction}>انتخاب PDF</Link> : (
          <form onSubmit={confirm} className={styles.columns}>
            <div className={styles.mainColumn}>
              <DetailCard title="طرفین قرارداد" fields={partyFields} draft={draft} />
              <DetailCard title="اطلاعات قرارداد" fields={contractFields} draft={draft} />
              <DetailCard title="اطلاعات ملک" fields={propertyFields} draft={draft} />
              <div className={styles.officialNotice} role="note"><span className={styles.noticeIcon} aria-hidden="true">ⓘ</span><span className={styles.noticeText}>اطلاعات از فایل استخراج شده است؛ اصالت یا ثبت قرارداد در خودنویس استعلام نشده است.</span></div>
            </div>
            <aside className={styles.roleCard}>
              <div className={styles.roleHeader}><h2>نقش خود را انتخاب کنید</h2></div>
              <div className={styles.roleStack} role="radiogroup" aria-label="نقش شما در قرارداد">
                {(["owner", "tenant"] as const).map(role => <label key={role} className={`${styles.roleOption} ${selectedRole === role ? styles.roleSelected : ""}`}>
                  <span className={styles.roleOptionTop}><input type="radio" name="contract-role" required
                    value={role} checked={selectedRole === role} onChange={() => setSelectedRole(role)} />
                    <strong>{role === "owner" ? "مالک (موجر)" : "مستأجر"}</strong></span>
                </label>)}
              </div>
              <label className={styles.nextNotice}><input type="checkbox" required /> اطلاعات را بررسی و تأیید می‌کنم.</label>
              <p className={styles.nextNotice}>مرحله بعد، پیش‌نمایش مسیر چارخونه است. ثبت نهایی انجام نمی‌شود.</p>
              {problem && <p role="alert">{problem}</p>}
              <div className={styles.actions}><button type="submit" className={styles.primaryAction}>
                تأیید و ادامه
              </button><Link href="/user/contracts/register" className={styles.secondaryAction}>انتخاب فایل دیگر</Link></div>
            </aside>
          </form>
        )}
      </section>
      <UserPanelSidebar nodeId="142:1843" />
    </main>
  );
}
