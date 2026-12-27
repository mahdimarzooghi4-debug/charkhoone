"use client";

import { useActionState, useState } from "react";
import { faCount, planChoice, type CustomerLoanPlan } from "@/lib/customerPanelData";
import { selectCustomerLoanPlan } from "./actions";
import styles from "@/app/user/contracts/register/plans/page.module.css";
import cards from "@/app/user/contracts/page.module.css";

const persian = (v: string) => v.replace(/[0-9]/g, d => "۰۱۲۳۴۵۶۷۸۹"[Number(d)]);
export function LoanPlanDetails({ plan }: { plan: CustomerLoanPlan }) {
  return <>
    <h3>{plan.title}</h3>
    <p>شناسه بانک: <bdi>{plan.bankId}</bdi></p>
    <p>نسخه طرح: <bdi>{plan.version}</bdi> · مدت: {faCount(plan.termMonths)} ماه</p>
    <p>شرایط سود: {persian(plan.interestTerms)}</p>
    {plan.structuredPublicTerms && <>
      <p>کارگزاری: {plan.structuredPublicTerms.brokerageName}</p>
      <p>نرخ سالانه: {persian(plan.structuredPublicTerms.annualRatePercent)}٪</p>
      <p>حداقل تا سقف تأمین مالی: {persian(plan.structuredPublicTerms.minFinanceToman)} تا {persian(plan.structuredPublicTerms.maxFinanceToman)} تومان</p>
      <p>کل منابع طرح: {persian(plan.structuredPublicTerms.totalResourcesToman)} تومان</p>
      <p>تاریخ پذیرش (میلادی): <bdi>{plan.structuredPublicTerms.startsOn} – {plan.structuredPublicTerms.endsOn}</bdi></p>
      <p>رتبه‌های مجاز: <bdi>{plan.structuredPublicTerms.grades.join("، ")}</bdi></p>
      <p>انتخاب مشروط است؛ قبل از بررسی اعتبار و قرارداد، مبلغی تأیید نشده است.</p>
    </>}
  </>;
}

export function LoanPlanSelectionForm({ plans, applicationId }: { plans: CustomerLoanPlan[]; applicationId: string }) {
  const [selected, setSelected] = useState("");
  const [confirmed, setConfirmed] = useState(false);
  const [state, action, pending] = useActionState(selectCustomerLoanPlan, { message: "", ok: false });
  return <form action={action} className={cards.contractList}>
    <input type="hidden" name="applicationId" value={applicationId} />
    <fieldset disabled={pending || state.ok} className={cards.contractList}>
      <legend>طرح مورد نظر را انتخاب کنید</legend>
      {plans.map(plan => {
        const value = planChoice(plan);
        return <label key={value} className={`${styles.planCard} ${selected === value ? styles.planCardSelected : ""}`}>
          <input type="radio" name="plan" value={value} required checked={selected === value}
            onChange={() => { setSelected(value); setConfirmed(false); }} className={styles.planRadio} />
          <LoanPlanDetails plan={plan} />
          {selected === value && <span className={styles.selectedMark} aria-hidden="true">✓</span>}
        </label>;
      })}
      <label><input type="checkbox" name="confirmPlan" value="yes" checked={confirmed} required
        onChange={event => setConfirmed(event.target.checked)} /> شرایط و نسخه این طرح را بررسی کرده‌ام و انتخاب آن را تأیید می‌کنم.</label>
      <p>با انتخاب طرح، هنوز استعلام اعتباری یا درخواست پرداخت بانکی ارسال نمی‌شود.</p>
      <button type="submit" className={cards.trackingButton} disabled={!selected || !confirmed || pending || state.ok}>
        {pending ? "در حال ثبت انتخاب…" : "ثبت انتخاب طرح"}
      </button>
    </fieldset>
    {state.message && <p role={state.ok ? "status" : "alert"}>{state.message}</p>}
  </form>;
}
