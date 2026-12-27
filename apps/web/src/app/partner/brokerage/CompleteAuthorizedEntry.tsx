"use client";
import { useEffect, useRef } from "react";
// Automatic same-origin POST after a signed session and an exact, centrally approved
// pending appointment have been identified. No mutation in the parent GET render.
export function CompleteAuthorizedEntry({complete}:{complete:()=>Promise<void>}) {
  const submitted=useRef(false);
  const form=useRef<HTMLFormElement>(null);
  useEffect(()=>{
    if(!submitted.current&&form.current){submitted.current=true;form.current.requestSubmit();}
  },[]);
  return <section className="brokerage-live-card" aria-live="polite">
    <p>در حال ورود به کارگزاری…</p>
    <form ref={form} action={complete}>
      <noscript><button className="brokerage-live-action" type="submit">ورود به کارگزاری</button></noscript>
    </form>
  </section>;
}
