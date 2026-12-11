"use client";

import { useState, type FormEvent } from "react";
import { useRouter } from "next/navigation";
import { useContractDraft } from "../ContractDraftContext";
import { readContractPdf } from "./khodnevis-pdf";
import styles from "./page.module.css";

export function ContractPdfForm() {
  const router = useRouter();
  const { replaceDraft } = useContractDraft();
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    const input = new FormData(event.currentTarget).get("contractPdf");
    if (!(input instanceof File) || !input.size) return;
    setBusy(true);
    setMessage("");
    replaceDraft(null);
    try {
      replaceDraft(await readContractPdf(input));
      router.push("/user/contracts/register/result");
    } catch (error) {
      setMessage(error instanceof Error ? error.message : "فایل قابل خواندن نیست.");
    } finally {
      setBusy(false);
    }
  }

  return <form className={styles.previewForm} onSubmit={(event) => void submit(event)}>
    <label htmlFor="contract-pdf">فایل PDF اصلی قرارداد</label>
    <input id="contract-pdf" name="contractPdf" type="file" accept=".pdf,application/pdf" required
      disabled={busy} className={styles.trackingInput} aria-describedby="pdf-hint" />
    <p id="pdf-hint" className={styles.previewHint}>فقط PDF اصلی خودنویس تا ۵ مگابایت؛ عکس و اسکن پذیرفته نمی‌شود.</p>
    {message && <p role="alert" className={styles.previewError}>{message}</p>}
    <button className={styles.primaryAction} type="submit" disabled={busy}>
      {busy ? "در حال خواندن فایل…" : "خواندن فایل و ادامه"}
    </button>
  </form>;
}
