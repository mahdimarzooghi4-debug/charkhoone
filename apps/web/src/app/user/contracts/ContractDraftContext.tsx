"use client";

import { createContext, useContext, useState, type ReactNode } from "react";
import type { ContractDraft } from "./register/khodnevis-fields";

export type ContractRole = "owner" | "tenant";
type Context = {
  draft: ContractDraft | null;
  confirmedRole: ContractRole | null;
  replaceDraft: (value: ContractDraft | null) => void;
  confirmDraft: (value: ContractDraft, role: ContractRole) => void;
};
const DraftContext = createContext<Context | null>(null);

export function ContractDraftProvider({ children }: { children: ReactNode }) {
  const [draft, setDraft] = useState<ContractDraft | null>(null);
  const [confirmedRole, setConfirmedRole] = useState<ContractRole | null>(null);
  return <DraftContext.Provider value={{
    draft, confirmedRole,
    replaceDraft(value) { setDraft(value); setConfirmedRole(null); },
    confirmDraft(value, role) { setDraft(value); setConfirmedRole(role); },
  }}>{children}</DraftContext.Provider>;
}

export function useContractDraft() {
  const context = useContext(DraftContext);
  if (!context) throw new Error("ContractDraftProvider is missing");
  return context;
}
