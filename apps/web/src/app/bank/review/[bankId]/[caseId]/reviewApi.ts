import "server-only";
import { headers } from "next/headers";

type ReviewStatus = "pending" | "valid" | "returned_for_correction" | "unavailable";

export type AssignedReview = {
  trackingCode: string;
  status: ReviewStatus;
  reason: string | null;
  independentBindingReady: boolean;
  reviewRevision: number;
};

export function validReviewRoute(bankId: string, caseId: string) {
  return /^[\w.-]{1,128}$/u.test(bankId) && bankId !== "." && bankId !== ".." &&
    /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/iu.test(caseId);
}

export async function reviewRequest(bankId: string, caseId: string, payload?: object): Promise<AssignedReview | null> {
  if (process.env.CHARKHOONE_BANK_REVIEW_WEB_ENABLED !== "true" || !validReviewRoute(bankId, caseId)) return null;
  const authorization = (await headers()).get("authorization");
  if (!authorization || !/^Bearer [\w.-]+$/iu.test(authorization)) return null;
  const configuredOrigin = process.env.CHARKHOONE_API_BASE_URL;
  if (!configuredOrigin) return null;
  let origin: URL;
  try {
    origin = new URL(configuredOrigin);
  } catch {
    return null;
  }
  if (origin.username || origin.password || origin.search || origin.hash || origin.pathname !== "/" ||
      (origin.protocol !== "https:" &&
        !(process.env.NODE_ENV === "development" && origin.protocol === "http:" &&
          ["localhost", "127.0.0.1"].includes(origin.hostname)))) return null;
  const api = new URL(`/api/v1/banks/${encodeURIComponent(bankId)}/credit-applications/${caseId}/khodnevis-review`, origin);
  try {
    // Every read and update is checked by the API JWT + bank-scope + assignment policy.
    const response = await fetch(api, {
      method: payload ? "POST" : "GET",
      headers: { authorization, accept: "application/json", ...(payload ? { "content-type": "application/json" } : {}) },
      body: payload ? JSON.stringify(payload) : undefined,
      cache: "no-store",
      redirect: "error",
      signal: AbortSignal.timeout(8000),
    });
    if (!response.ok) return null;
    const data = await response.json() as AssignedReview;
    if (!/^[0-9]{13}$/u.test(data.trackingCode) || typeof data.independentBindingReady !== "boolean" ||
        !Number.isSafeInteger(data.reviewRevision) || data.reviewRevision < 1 ||
        !["pending", "valid", "returned_for_correction", "unavailable"].includes(data.status)) return null;
    return data;
  } catch {
    return null;
  }
}
