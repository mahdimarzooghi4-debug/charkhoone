import { useEffect, useRef } from "react";
import { acceptContractPdfMessage, type ContractDraft } from "./contractPdfTypes";

const localPage = (require("./generated/contractPdfPage") as string).replace(
  "window.ReactNativeWebView?.postMessage(JSON.stringify(value))",
  'window.parent.postMessage(JSON.stringify(value), "*")',
);

export function ContractPdfPicker({ onRead }: { onRead: (draft: ContractDraft) => void }) {
  const iframe = useRef<HTMLIFrameElement>(null);
  useEffect(() => {
    const receive = (event: MessageEvent) => {
      if (event.source !== iframe.current?.contentWindow || event.origin !== "null" ||
          typeof event.data !== "string") return;
      const draft = acceptContractPdfMessage(event.data);
      if (draft) onRead(draft);
    };
    window.addEventListener("message", receive);
    return () => window.removeEventListener("message", receive);
  }, [onRead]);
  return <iframe ref={iframe} title="خواندن محلی فایل PDF قرارداد" sandbox="allow-scripts"
    srcDoc={localPage} style={{ border: 0, width: "100%", height: 224 }} />;
}
