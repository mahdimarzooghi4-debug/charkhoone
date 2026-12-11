import type { ReactNode } from "react";
import { ContractDraftProvider } from "./ContractDraftContext";

export default function ContractsLayout({ children }: { children: ReactNode }) {
  return <ContractDraftProvider>{children}</ContractDraftProvider>;
}
