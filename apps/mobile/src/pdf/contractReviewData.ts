import type { ContractDraft, ContractField } from "./contractPdfTypes";

// Review derives exclusively from the local reader; unavailable fields remain
// missing rather than guessed. Never turn the tracking identifier into a number.
const fieldOrder: readonly ContractField[] = [
  "trackingCode", "owner", "tenant", "start", "end", "depositRial", "rentRial", "address", "postalCode", "plate", "unit",
];

export type ContractReviewRow = { field: ContractField; value: string; page: number | null };

export function contractReviewRows(draft: ContractDraft): ContractReviewRow[] {
  return fieldOrder.map(field => {
    const item = draft[field];
    if (!item || !item.value.trim() || (item.page !== 1 && item.page !== 2) ||
        (field === "trackingCode" && (item.page !== 1 || !/^\d{13}$/u.test(item.value)))) {
      return {field, value: "", page: null};
    }
    const grouped = (field === "depositRial" || field === "rentRial") && /^\d+$/u.test(item.value)
      ? item.value.replace(/\B(?=(\d{3})+(?!\d))/gu, "٬") : item.value;
    return {field, value: grouped, page: item.page};
  });
}
