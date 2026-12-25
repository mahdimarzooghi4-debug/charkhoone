// Display labels for the operations dashboard. The source audit event and
// identifier remain unchanged; an unfamiliar event must not imply success.
const actionNames: Record<string, string> = {
  partner_revenue_agreement_recorded: "ثبت توافق درآمدی همکار",
  paid_credit_inquiry_consent_v1: "ثبت رضایت اعتبارسنجی",
  manual_payment_evidence_recorded: "ثبت مستند پرداخت دستی",
  brokerage_manager_revoked: "لغو اختیار مدیر کارگزاری",
  brokerage_registered: "ثبت کارگزاری",
  brokerage_suspended: "تعلیق کارگزاری",
  contract_terms_schedule_captured: "ثبت شرایط و برنامه قرارداد",
  contract_party_final_confirmation_v1: "ثبت تأیید نهایی یکی از طرفین",
  contract_entered_normal_settlement_pending: "قرارداد در انتظار تسویه",
  bank_loan_plan_selected: "انتخاب طرح بانکی",
  credit_application_submitted: "ثبت درخواست تأمین مالی",
  credit_eligibility_evaluated: "بررسی شرایط اعتباری",
  credit_eligibility_indeterminate: "نتیجه نامشخص اعتبارسنجی",
  identity_verification_indeterminate: "نتیجه نامشخص احراز هویت",
  phone_national_match_verified_v1: "تأیید تطبیق شماره موبایل و کد ملی",
  internal_staff_account_create_admitted: "پذیرش درخواست ایجاد حساب",
  internal_staff_account_create_result: "ثبت نتیجه درخواست ایجاد حساب",
  membership_usage_recorded: "ثبت استفاده از عضویت",
  monthly_schedule_provisioned: "ثبت برنامه ماهانه قرارداد",
  monthly_schedule_provisioning_conflict: "مغایرت در برنامه ماهانه قرارداد",
  pilot_operator_reconcile_requested: "ثبت درخواست پیگیری",
  partner_directory_deleted: "حذف همکار از فهرست",
  internal_staff_operation_granted: "اعطای اختیار عملیاتی",
  internal_staff_operation_revoked: "لغو اختیار عملیاتی",
};

const sectionNames: Record<string, string> = {
  AdminCatalog: "طرح‌ها",
  PartnerRevenueAgreement: "قرارداد شرکا",
  CreditApplication: "پرونده تأمین مالی",
  ManualPaymentEvidence: "پرداخت دستی",
  BrokerageStaff: "کارکنان کارگزاری",
  BrokeragePartner: "کارگزاری",
  LeaseContract: "قرارداد اجاره",
  PaymentInstruction: "پرداخت",
  User: "کاربر",
  CentralAccountProvisioning: "مدیریت حساب",
  InternalStaffAccountCreate: "مدیریت حساب",
  InternalStaffOperationPermission: "اختیارات کارکنان",
  InternalStaffDirectoryPermission: "اختیارات کارکنان",
  PlatformSettings: "تنظیمات",
};

export function activityActionLabel(value: string) {
  return Object.hasOwn(actionNames, value) ? actionNames[value] : "رویداد نیازمند بررسی";
}

export function activitySectionLabel(value: string) {
  return Object.hasOwn(sectionNames, value) ? sectionNames[value] : "بخش نامشخص";
}
