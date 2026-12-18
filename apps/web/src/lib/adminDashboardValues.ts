// Null/malformed values are not an empty dataset.
export function dashboardCount(value: unknown): string {
  return typeof value === "number" && Number.isSafeInteger(value) && value >= 0
    ? value.toLocaleString("fa-IR") : "نامشخص";
}

export function dashboardRial(value: unknown): string {
  if (typeof value !== "string" || !/^\d+(?:\.\d+)?$/.test(value)) return "نامشخص";
  const [whole, fraction] = value.split(".");
  const display = whole.replace(/\B(?=(\d{3})+(?!\d))/g, "٬") + (fraction ? "٫" + fraction : "");
  return display.replace(/\d/g, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]) + " ریال";
}
