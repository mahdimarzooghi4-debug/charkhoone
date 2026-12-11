export type TextPiece = { text: string; x: number; y: number; width: number };
export type ContractField = "owner" | "tenant" | "depositRial" | "rentRial" | "start" | "end" | "address" | "postalCode" | "plate" | "unit";
export type ContractDraft = Partial<Record<ContractField | "trackingCode", { value: string; page: number }>>;

export const fieldLabels: Record<ContractField, string> = {
  owner: "موجر", tenant: "مستأجر", depositRial: "قرض‌الحسنه (ریال)", rentRial: "اجاره ماهانه (ریال)",
  start: "تاریخ شروع", end: "تاریخ پایان", address: "نشانی ملک", postalCode: "کد پستی",
  plate: "پلاک", unit: "واحد",
};

export function plainContractText(value: string) {
  return value.normalize("NFKC").replace(/[\u200b-\u200f\u202a-\u202e\u2066-\u2069]/gu, "")
    .replace(/[يى]/gu, "ی").replace(/ك/gu, "ک")
    .replace(/[۰-۹٠-٩]/gu, digit => String(digit.charCodeAt(0) - (digit < "۰" ? 1632 : 1776)));
}

const numeric = /^[0-9/,.٬:]+$/u;

export function readKhodnevisLine(pieces: TextPiece[], gap = 1.8) {
  const visual = pieces.slice().sort((a, b) => b.x - a.x);
  let result = "";
  let numbers: string[] = [];
  let previous: TextPiece | undefined;
  function flush() {
    result += numbers.reverse().join("");
    numbers = [];
  }
  for (const piece of visual) {
    const value = plainContractText(piece.text);
    if (!value.trim()) continue;
    if (previous && previous.x - piece.x - piece.width > gap) {
      flush();
      result += " ";
    }
    if (numeric.test(value)) numbers.push(value);
    else {
      flush();
      result += value;
    }
    previous = piece;
  }
  flush();
  return result.replace(/\s+/gu, " ").trim();
}

function groupLines(pieces: TextPiece[]) {
  const rows: { y: number; items: TextPiece[] }[] = [];
  for (const item of pieces) {
    if (!item.text.trim()) continue;
    const row = rows.find(row => Math.abs(row.y - item.y) < 3);
    if (row) row.items.push(item);
    else rows.push({ y: item.y, items: [item] });
  }
  return rows.sort((a, b) => b.y - a.y).map(row => ({ ...row, text: readKhodnevisLine(row.items) }));
}

function rightmostCells(items: TextPiece[]) {
  const groups: TextPiece[][] = [];
  let previous: TextPiece | undefined;
  for (const item of items.slice().sort((a, b) => b.x - a.x)) {
    if (!item.text.trim()) continue;
    if (!previous || previous.x - item.x - item.width > 13) groups.push([]);
    groups[groups.length - 1].push(item);
    previous = item;
  }
  return groups;
}

export function extractKhodnevisFields(pages: TextPiece[][], options?: { webReview: boolean }): ContractDraft {
  if (pages.length < 2) throw new Error("template");
  const first = groupLines(pages[0]);
  const second = groupLines(pages[1]);
  const firstText = first.map(row => row.text).join("\n");
  if (!/طرفین قرارداد/u.test(firstText) || !/مشخصات مورد اجاره/u.test(firstText) ||
      !first.some(row => /از\s*تاریخ.*تا\s*تاریخ/u.test(row.text)) ||
      !second.some(row => /اجاره\s*بها و نحوه پرداخت/u.test(row.text))) {
    throw new Error("template");
  }
  const draft: ContractDraft = {};
  const put = (field: ContractField | "trackingCode", value: string | undefined, page: number) => {
    if (value && value.length <= 280) draft[field] = { value: value.trim(), page };
  };
  if (options?.webReview) {
    // The original may repeat its code in two header rows. Never guess when they disagree.
    const codes = new Set(first.flatMap(({ text }) =>
      [...text.matchAll(/(?:^|\s)کد\s*ره\s*گیری\s*[:：]?\s*(\d{13})(?![\d/.,٬])/gu)]
        .filter(match => !/^\s+-?\s*\d/u.test(text.slice(match.index + match[0].length)))
        .map(match => match[1])));
    if (codes.size === 1) put("trackingCode", [...codes][0], 1);
  }
  const tenantHeading = first.findIndex(row => /هویتی.*مست[اأ]جر/u.test(row.text));
  const propertyHeading = first.findIndex(row => /مشخصات مورد اجاره/u.test(row.text));
  const ownerHeader = first.findIndex(row => /نام و نام خانوادگی.*کد ملی/u.test(row.text));
  const tenantHeader = first.findIndex((row, i) => i > tenantHeading && i < propertyHeading &&
    /نام (?:شرکت|و نام خانوادگی)/u.test(row.text) && /(?:شناسه|کد) ملی/u.test(row.text));
  function soleName(header: number, stop: number) {
    if (header < 0 || stop <= header) return;
    const names = first.slice(header + 1, stop).flatMap(row => {
      const cells = rightmostCells(row.items);
      if (cells.length < 4 || !cells.some(cell => /^\d{10,11}$/u.test(readKhodnevisLine(cell)))) return [];
      const value = readKhodnevisLine(cells[0]);
      return /[\p{Script=Arabic}]/u.test(value) && !/\d/u.test(value) ? [value] : [];
    });
    if (names.length === 1) return names[0];
  }
  put("owner", soleName(ownerHeader, tenantHeading), 1);
  put("tenant", soleName(tenantHeader, propertyHeading), 1);
  const date = "(1[34]\\d{2}/(?:0?[1-9]|1[0-2])/(?:0?[1-9]|[12]\\d|3[01]))";
  const dates = firstText.match(new RegExp("از\\s*تاریخ\\s*" + date + "\\s*تا\\s*تاریخ\\s*" + date, "u"));
  put("start", dates?.[1], 1);
  put("end", dates?.[2], 1);
  const property = first.slice(propertyHeading + 1, first.findIndex((row, i) => i > propertyHeading && /ماده.*مدت اجاره/u.test(row.text)));
  const street = property.find(row => /نشانی|آدرس/u.test(row.text))?.text;
  if (street) {
    put("address", street.match(/(?:نشانی|آدرس)\s*[:：]?\s*(.+?)(?=\s+به شماره\s+|$)/u)?.[1], 1);
    put("postalCode", street.match(/(?:^|\s)(\d{10})(?=\s|$)/u)?.[1], 1);
    if (options?.webReview) {
      // Ignore cadastral numbers after the civic address.
      const civicAddress = street.match(/(?:نشانی|آدرس)\s*[:：]?\s*(.*)/u)?.[1]
        ?.split(/پلاک\s*ثبتی/u, 1)[0];
      put("plate", civicAddress?.match(/(?:^|\s|[،,؛()])پلاک\s*[:：\-–—]?\s*(\d{1,8})(?=\s|[،,؛()]|$)/u)?.[1], 1);
    } else {
      put("plate", street.match(/پلاک\s*[:：]?\s*(\d{1,8})(?=\s|$)/u)?.[1], 1);
    }
    put("unit", street.match(/واحد\s*[:：]?\s*(\d{1,4})(?=\s|$)/u)?.[1] ??
      street.match(/(?:^|\s)(\d{1,4})\s+واحد/u)?.[1], 1);
  }
  const rialPattern = /مبلغ\s+([0-9,٬]{1,23})\s*ریال/u;
  for (const [field, label] of [["depositRial", /میزان\s*(?:قرض\s*الحسنه|ودیعه)/u], ["rentRial", /میزان\s*اجاره\s*بها/u]] as const) {
    const row = second.find(line => label.test(line.text));
    const amount = row?.text.match(rialPattern)?.[1]?.replace(/[,٬]/gu, "");
    if (amount && /^\d{1,18}$/u.test(amount)) put(field, amount, 2);
  }
  return draft;
}
