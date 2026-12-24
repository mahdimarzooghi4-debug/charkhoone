"use client";
import { useActionState } from "react";
import { useCustomerMembership } from "./actions";
import styles from "@/app/user/contracts/register/page.module.css";
import { toman } from "@/lib/customerPanelData";

export function MembershipUseForm({ purchaseId, applicationId, purchasePage, approvedLoanRial }: {
  purchaseId: string; applicationId: string; purchasePage: number; approvedLoanRial: string;
}) {
  const [state, action, pending] = useActionState(useCustomerMembership, { ok: false, message: "" });
  return <form action={action} className={styles.previewForm}>
    <input type="hidden" name="purchaseId" value={purchaseId} />
    <input type="hidden" name="applicationId" value={applicationId} />
    <input type="hidden" name="purchasePage" value={purchasePage} />
    <label><input type="checkbox" name="confirmUse" value="yes" required disabled={pending || state.ok} />
      ثبت یک نوبت استفاده برای پرونده تأییدشده با مبلغ تسهیلات {toman(approvedLoanRial)} را تأیید می‌کنم.</label>
    <button className={styles.primaryAction} type="submit" disabled={pending || state.ok}>{pending ? "در حال ثبت…" : "ثبت استفاده از عضویت"}</button>
    {state.message && <p role={state.ok ? "status" : "alert"}>{state.message}</p>}
  </form>;
}
