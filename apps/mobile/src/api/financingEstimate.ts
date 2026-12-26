// Mobile consumes exactly the same validation/formatting contract as the live
// web calculator; the real API performs all financial calculations.
import {
  grades, normalizePersian, rialFromToman, parseFinancingEstimate, formatToman as sharedFormatToman,
  type Grade, type EstimateInputs, type FinancingEstimate,
} from "../../../web/src/lib/financingEstimate.ts";
import type { RentPolicy } from "./rentEstimate";

export { grades, formatTomanInput, type Grade, type FinancingEstimate } from "../../../web/src/lib/financingEstimate.ts";

// Keep the authoritative value and grouping; mobile uses a dot as the decimal mark.
export function formatToman(amount: string) { return sharedFormatToman(amount).replace("٫", "."); }

type Request = <T>(path: string, init?: RequestInit) => Promise<T>;

export function buildFinancingInputs(
  policy: RentPolicy, cashToman: string, rentToman: string, grade: string, annualRate: string,
): EstimateInputs | null {
  const cash = rialFromToman(cashToman);
  const rent = rialFromToman(rentToman);
  const rate = normalizePersian(annualRate);
  if (cash === null || rent === null ||
      Number(cash) < policy.minDepositRial || Number(cash) > policy.maxDepositRial ||
      Number(rent) < policy.minRentRial || Number(rent) > policy.maxRentRial ||
      !grades.includes(grade as Grade) || !/^\d{1,3}(\.\d{1,4})?$/.test(rate) || Number(rate) > 100) {
    return null;
  }
  return {
    cashDepositRial: cash, monthlyRentRial: rent,
    creditSubGrade: grade as Grade, annualInterestPercent: rate,
  };
}

export async function getFinancingQuote(
  request: Request, policy: RentPolicy, cash: string, rent: string, grade: string, rate: string, signal?: AbortSignal,
): Promise<FinancingEstimate> {
  const expected = buildFinancingInputs(policy, cash, rent, grade, rate);
  if (!expected) throw Error("financing_estimate_input_invalid");
  const params = new URLSearchParams(expected);
  const data = await request<unknown>(`/api/v1/public/calculator/financing?${params}`, {
    cache: "no-store", signal,
  });
  const estimate = parseFinancingEstimate(data, expected);
  if (estimate === null) throw Error("financing_estimate_invalid");
  return estimate;
}
