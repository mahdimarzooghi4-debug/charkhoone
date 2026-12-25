import type { ReactNode } from "react";

// Inline reader HTML uses a reserved, non-resolving HTTPS origin. Android's
// modern WebView bridge reports the origin; the legacy bridge reports the URL.
export const contractPdfReaderOrigin = "https://contract-pdf.charkhoone.invalid";
export const contractPdfReaderUrl = contractPdfReaderOrigin + "/";

export function isContractPdfReaderUrl(url: unknown): boolean {
  return url === contractPdfReaderOrigin || url === contractPdfReaderUrl;
}

export type ContractField = "owner" | "tenant" | "depositRial" | "rentRial" | "start" | "end" | "address" | "postalCode" | "plate" | "unit" | "trackingCode";
export type ContractDraft = Partial<Record<ContractField, { value: string; page: number }>>;

export const contractLabels: Record<ContractField, string> = {
  owner: "موجر", tenant: "مستأجر", depositRial: "قرض‌الحسنه (ریال)", rentRial: "اجاره ماهانه (ریال)",
  start: "تاریخ شروع", end: "تاریخ پایان", address: "نشانی ملک", postalCode: "کد پستی", plate: "پلاک", unit: "واحد", trackingCode: "کد رهگیری قرارداد",
};

export function toPersianContractText(value: string): string {
  return value.replace(/[0-9٠-٩]/gu, digit => {
    const code = digit.charCodeAt(0);
    return String.fromCharCode(1776 + (code >= 1632 ? code - 1632 : code - 48));
  });
}

// Rendering boundary shared by native screens. Keep React elements (including
// nested text), null, booleans and keys untouched; only text/number children
// and arrays of them are formatted. Never normalize business data here.
export function localizeDisplayText(children: ReactNode): ReactNode {
  if (typeof children === "string" || typeof children === "number" || typeof children === "bigint") {
    return toPersianContractText(String(children));
  }
  return Array.isArray(children) ? children.map(localizeDisplayText) : children;
}

export function acceptContractPdfMessage(raw: string): ContractDraft | null {
  if (raw.length > 8000) return null;
  try {
    const value = JSON.parse(raw) as { kind?: string; fields?: Record<string, unknown> };
    if (value?.kind !== "contract-pdf-draft" || !value.fields || Array.isArray(value.fields) ||
        typeof value.fields !== "object") return null;
    const draft: ContractDraft = {};
    for (const field of Object.keys(contractLabels) as ContractField[]) {
      const fieldValue = value.fields[field];
      if (fieldValue === undefined) continue;
      if (!fieldValue || typeof fieldValue !== "object") return null;
      const { value: text, page } = fieldValue as { value?: string; page?: number };
      if (typeof text !== "string" || text.length > 280 || (page !== 1 && page !== 2)) return null;
      // Never display an ambiguous identifier. Unlike other fields it cannot be edited.
      if (field === "trackingCode" && (page !== 1 || !/^\d{13}$/u.test(text))) continue;
      draft[field] = { value: text, page };
    }
    return draft;
  } catch { return null; }
}
