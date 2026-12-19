"use client";

import { useState } from "react";

type Item = {id:string;label:string};
const normalize = (value:string) => value.toLocaleLowerCase("fa-IR").replace(/ي/g,"ی").replace(/ك/g,"ک").replace(/[۰-۹]/g,c=>String("۰۱۲۳۴۵۶۷۸۹".indexOf(c))).replace(/[٠-٩]/g,c=>String("٠١٢٣٤٥٦٧٨٩".indexOf(c))).trim();

export default function SearchableChoice({name,label,items}: {name:string;label:string;items:Item[]}) {
  const [search,setSearch] = useState("");
  const [selected,setSelected] = useState("");
  const filtered = items.filter(item => normalize(item.label).includes(normalize(search)));
  return <div className="admin-manual-payment__choice">
    <label><span>{label}</span><input type="search" aria-label={"جستجو در صفحه فعلی: "+label} placeholder="جستجو در فهرست این صفحه" value={search} onChange={e=>{setSearch(e.target.value);setSelected("");}}/></label>
    <select aria-label={label} name={name} required value={selected} onChange={e=>setSelected(e.target.value)}>
      <option value="" disabled>{filtered.length ? "انتخاب" : "موردی یافت نشد"}</option>
      {filtered.map(item => <option key={item.id} value={item.id}>{item.label}</option>)}
    </select>
  </div>;
}
