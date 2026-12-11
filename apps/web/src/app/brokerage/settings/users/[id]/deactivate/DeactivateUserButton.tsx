"use client";
import { useState } from "react";

export function DeactivateUserButton() {
  const [notice, setNotice] = useState(false);
  return <>
    <button className="brokerage-deactivate-user__button brokerage-deactivate-user__button--danger"
      type="button" onClick={() => setNotice(true)}>پیش‌نمایش غیرفعال‌سازی</button>
    {notice && <p role="status">هیچ کاربری غیرفعال نشد؛ این فقط پیش‌نمایش است.</p>}
  </>;
}
