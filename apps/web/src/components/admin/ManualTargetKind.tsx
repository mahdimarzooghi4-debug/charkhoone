"use client";
import { useRouter } from "next/navigation";

export default function ManualTargetKind({value,labels,baseUrl}: {value:string;labels:Record<string,string>;baseUrl:string}) {
  const router = useRouter();
  return <label><span>نوع مقصد</span><select name="targetKind" value={value} onChange={e=>{
    const url = new URL(baseUrl,window.location.origin);
    url.searchParams.set("targetKind",e.target.value);
    url.searchParams.set("targetPage","1");
    router.replace(url.pathname+url.search,{scroll:false});
  }}>{Object.entries(labels).map(([kind,label])=><option key={kind} value={kind}>{label}</option>)}</select></label>;
}
