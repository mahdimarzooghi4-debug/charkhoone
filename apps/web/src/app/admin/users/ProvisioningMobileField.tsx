"use client";

import { useState } from "react";
import { adminUserDigits, adminUserAsciiDigits } from "@/lib/adminUserDisplay";

export default function ProvisioningMobileField() {
  const [mobile, setMobile] = useState("");
  return <label>شماره موبایل شخص
    <input type="tel" inputMode="tel" dir="ltr" required minLength={11} maxLength={11}
      placeholder="۰۹…" autoComplete="off" value={adminUserDigits(mobile)}
      onChange={event => setMobile(adminUserAsciiDigits(event.currentTarget.value))}/>
    <input type="hidden" name="mobile" value={mobile}/>
  </label>;
}
