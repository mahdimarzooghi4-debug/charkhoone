import { BankPreviewNotice } from "@/components/partners/BankPreviewNotice";

export default function BankLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return <><BankPreviewNotice />{children}</>;
}
