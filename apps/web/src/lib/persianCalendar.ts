// UTC conversion avoids the browser's local timezone changing an agreement date.
const formatter = new Intl.DateTimeFormat("en-US-u-ca-persian", {
  year: "numeric", month: "numeric", day: "numeric", timeZone: "UTC", numberingSystem: "latn"
});
const dayMs = 86400000;
function parts(ms: number): number[] {
  const values = formatter.formatToParts(new Date(ms));
  return ["year", "month", "day"].map(type => Number(values.find(p => p.type === type)?.value));
}
export function persianToIso(year: number, month: number, day: number): string {
  if (![year, month, day].every(Number.isInteger) || year < 1200 || year > 1699 ||
      month < 1 || month > 12 || day < 1 || day > 31) return "";
  const target = year * 10000 + month * 100 + day;
  let low = Math.floor(Date.UTC(year + 621, 2, 18) / dayMs);
  let high = Math.floor(Date.UTC(year + 622, 2, 24) / dayMs);
  while (low <= high) {
    const mid = Math.floor((low + high) / 2);
    const [y, m, d] = parts(mid * dayMs);
    const actual = y * 10000 + m * 100 + d;
    if (actual === target) return new Date(mid * dayMs).toISOString().slice(0, 10);
    if (actual < target) low = mid + 1; else high = mid - 1;
  }
  return "";
}
export function persianMonthDays(year: number, month: number): number {
  return month >= 1 && month <= 6 ? 31 : month >= 7 && month <= 11 ? 30 :
    month === 12 ? (persianToIso(year, 12, 30) ? 30 : 29) : 0;
}
