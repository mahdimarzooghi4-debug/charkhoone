import { redirect } from "next/navigation";
import { OrganizationCaseConsentForm } from "./OrganizationCaseConsentForm";
import { readCustomerLoanPlans,readCustomerCaseConsent } from "@/lib/customerPanelApi";
import type { CustomerLoanPlan, RegistrationApplication } from "@/lib/customerPanelData";
import { LoanPlanSelectionForm, LoanPlanDetails } from "./LoanPlanSelectionForm";
import styles from "@/app/user/contracts/page.module.css";
import ui from "./LivePanel.module.css";

export async function LiveLoanPlans({ registration, selectedPlan }: {
  registration: { application: RegistrationApplication | null } | null; selectedPlan: CustomerLoanPlan | null;
}) {
  const application = registration?.application;
  const selectableId = application?.status === "PlanSelectionPending" && !selectedPlan ? application.creditApplicationId : undefined;
  const [result,organizationConsent]=await Promise.all([selectedPlan?null:readCustomerLoanPlans(selectableId),application?readCustomerCaseConsent(application.creditApplicationId):null]);
  if (result?.unauthorized) redirect("/login");
  return <>
    <div className={ui.actions}><a className={ui.secondary} href="/user/contracts/register">بازگشت به ثبت قرارداد</a>
    <a className={ui.secondary} href="/user/contracts/register/plans/membership">مشاهده طرح‌های عضویت</a></div>
    {organizationConsent&&<OrganizationCaseConsentForm data={organizationConsent} allowCanonicalSelection={process.env.CHARKHOONE_ORGANIZATION_CANONICAL_SELECTION_WEB_ENABLED==="true"}/> }
    {organizationConsent?.current?null:selectedPlan ? <section className={styles.contractCard}>
      <h2>طرح ثبت‌شده در درخواست شما</h2>
      <LoanPlanDetails plan={selectedPlan} />
      <p>این انتخاب، تأیید وام یا پرداخت بانک نیست. وضعیت درخواست را در بخش ثبت قرارداد بررسی کنید.</p>
    </section> : <>
      {!selectableId && <p className={ui.notice} role="note">طرح‌های عمومی منتشرشده را می‌توانید بررسی کنید. انتخاب و ثبت طرح پس از احراز هویت و رسیدن درخواست به مرحله انتخاب طرح امکان‌پذیر است.</p>}
      <p>حداکثر ۱۰۰ طرح عمومی؛ مبلغ وام، آورده مستأجر و سود ماهانه پس از بررسی معتبر پرونده مشخص می‌شوند.</p>
      {!result?.plans ? <p role="status">فهرست طرح‌ها در دسترس نیست. لطفاً دوباره تلاش کنید.</p> :
        result.plans.length === 0 ? <article className={ui.empty}><img src="/brand/dashboard-quick-file.svg" alt=""/><div className={ui.emptyBody}><strong>طرح عمومی منتشرشده‌ای در فهرست موجود نیست.</strong><p>طرح‌های بانکی پس از انتشار در این بخش قرار می‌گیرند.</p></div></article> :
        selectableId ? <LoanPlanSelectionForm plans={result.plans} applicationId={selectableId} /> :
        <section className={styles.contractList}>{result.plans.map(plan => <article key={JSON.stringify([plan.planId, plan.version])} className={styles.contractCard}>
          <LoanPlanDetails plan={plan} />
        </article>)}</section>}
    </>}
  </>;
}
