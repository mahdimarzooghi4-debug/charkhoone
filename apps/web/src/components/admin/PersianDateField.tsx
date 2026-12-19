"use client";

import { useState } from "react";
import { persianMonthDays, persianToIso } from "@/lib/persianCalendar";

const months = ["فروردین","اردیبهشت","خرداد","تیر","مرداد","شهریور","مهر","آبان","آذر","دی","بهمن","اسفند"];
const currentYear = Number(new Intl.DateTimeFormat("en-US-u-ca-persian",{year:"numeric",timeZone:"UTC",numberingSystem:"latn"}).formatToParts(new Date()).find(part=>part.type==="year")?.value);
const safeYear = Number.isInteger(currentYear)&&currentYear>=1200&&currentYear<=1699 ? currentYear : 1405;
const years = [...Array.from({ length: Math.max(0,safeYear-1199) },(_,i)=>safeYear-i), ...Array.from({length:Math.max(0,1699-safeYear)},(_,i)=>safeYear+i+1)];
const fa = (n: number) => n.toLocaleString("fa-IR", { useGrouping: false });

export default function PersianDateField({ name, label, required = false, withTime = false }: {
  name: string; label: string; required?: boolean; withTime?: boolean;
}) {
  const [year, setYear] = useState("");
  const [month, setMonth] = useState("");
  const [day, setDay] = useState("");
  const [time, setTime] = useState("");
  const active = required || !!(year || month || day || time);
  const maxDay = year && month ? persianMonthDays(Number(year), Number(month)) : 31;
  const iso = persianToIso(Number(year), Number(month), Number(day));
  const value = iso && (!withTime || time) ? iso + (withTime ? "T" + time : "") : "";
  function clear() { setYear(""); setMonth(""); setDay(""); setTime(""); }
  return <div className="admin-persian-date" role="group" aria-label={label}>
    <span className="admin-persian-date__label">{label}</span>
    <div className="admin-persian-date__parts">
      <select aria-label={label + " ـ سال"} value={year} required={active} onChange={e => { setYear(e.target.value); setDay(""); }}>
        <option value="">سال</option>{years.map(n => <option key={n} value={n}>{fa(n)}</option>)}
      </select>
      <select aria-label={label + " ـ ماه"} value={month} required={active} onChange={e => { setMonth(e.target.value); setDay(""); }}>
        <option value="">ماه</option>{months.map((m,i) => <option key={m} value={i+1}>{m}</option>)}
      </select>
      <select aria-label={label + " ـ روز"} value={day} required={active} onChange={e => setDay(e.target.value)}>
        <option value="">روز</option>{Array.from({ length:maxDay },(_,i)=>i+1).map(n => <option key={n} value={n}>{fa(n)}</option>)}
      </select>
    </div>
    {withTime && <input aria-label="ساعت پرداخت به وقت تهران" type="time" value={time} onChange={e=>setTime(e.target.value)} required={active}/>}
    <input type="hidden" name={name} value={value}/>
    {!required && (year || month || day || time) && <button className="admin-persian-date__clear" type="button" onClick={clear}>پاک کردن تاریخ</button>}
  </div>;
}
