"use client";

import { useState } from "react";

/** Filters only the hardcoded preview rows already shown on this page. */
export function usePreviewRows<Row>(
  rows: readonly Row[],
  statusFor: (row: Row) => string,
  searchFor: (row: Row) => string,
) {
  const [status, setStatus] = useState("همه");
  const [search, setSearch] = useState("");
  const normalizedQuery = normalize(search);
  return {
    status, setStatus, search, setSearch,
    visibleRows: rows.filter((row) =>
      (status === "همه" || statusFor(row) === status) &&
      normalize(searchFor(row)).includes(normalizedQuery)),
  };
}

function normalize(value: string) {
  return value.trim().toLocaleLowerCase("fa")
    .replace(/[\u200c\u200d]/g, "")
    .replace(/ي/g, "ی").replace(/ك/g, "ک")
    .replace(/[۰-۹٠-٩]/g, (digit) => String(digit.charCodeAt(0) - (digit < "۰" ? 1632 : 1776)));
}
