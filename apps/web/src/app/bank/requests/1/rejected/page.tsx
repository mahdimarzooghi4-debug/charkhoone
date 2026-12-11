import { BankRequestResultDetail } from "../request-detail-state";

const assets = {
  avatar: "/brand/bank-mark.svg",
  logo: "/brand/dashboard-logo.png",
  dot: "/brand/bank-preview-dot.svg",
  check: "/brand/bank-preview-check.svg",
  home: "/brand/bank-preview-home.svg",
  requests: "/brand/bank-preview-requests.svg",
  plans: "/brand/bank-preview-plans.svg",
  payments: "/brand/bank-preview-payments.svg",
  settings: "/brand/bank-preview-settings.svg",
  logout: "/brand/bank-preview-logout.svg",
} as const;

export default function BankRequestRejectedPage() {
  return <BankRequestResultDetail variant="rejected" assets={assets} nodeId="309:208" />;
}
