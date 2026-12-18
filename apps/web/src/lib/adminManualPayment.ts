import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";

export type ManualEvidence = { id: string; paymentType: string; targetKind: string; targetId: string; issuerBankId: string;
  issuerName: string; bankReference: string; amountRial: string; paidAtUtc: string; method: string; reason: string; status: string; createdAtUtc: string };
export type ManualEvidencePage = { page: number; hasMore: boolean; items: ManualEvidence[] };

export async function listManualEvidence(page: number): Promise<ManualEvidencePage> {
  if (isAdminPreviewMode()) throw new Error("Preview only");
  return pilotApiRequest<ManualEvidencePage>(`/api/v1/pilot/manual-payments?page=${page}`);
}
