// Display exact whole amounts. If conversion to تومان would lose precision,
// retain the original whole ریال. Canonical input/export stays in ریال.
export function displayMoneyRial(value:string):string{
  const rial=BigInt(value);
  return rial%10n===0n?(rial/10n).toLocaleString("fa-IR")+" تومان":rial.toLocaleString("fa-IR")+" ریال";
}
