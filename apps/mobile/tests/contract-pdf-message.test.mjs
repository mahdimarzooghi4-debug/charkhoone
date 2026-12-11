import test from "node:test";
import assert from "node:assert/strict";
import { acceptContractPdfMessage } from "../src/pdf/contractPdfTypes.ts";

test("the offline PDF bridge transfers only recognized editable fields and page provenance", () => {
  const draft = acceptContractPdfMessage(JSON.stringify({
    kind: "contract-pdf-draft", fields: {
      rentRial: { value: "0", page: 2 },
      tenant: { value: "شرکت آزمایشی", page: 1 },
      ignoredNationalId: { value: "not kept", page: 1 },
    },
  }));
  assert.deepEqual(draft, { tenant: { value: "شرکت آزمایشی", page: 1 }, rentRial: { value: "0", page: 2 } });
});
test("rejects malformed, oversized or non-PDF bridge messages", () => {
  for (const raw of ["null", "{", "x".repeat(8001), '{"kind":"other","fields":{}}',
    '{"kind":"contract-pdf-draft","fields":{"rentRial":{"value":15,"page":2}}}',
    '{"kind":"contract-pdf-draft","fields":{"tenant":{"value":"name","page":4}}}']) {
    assert.equal(acceptContractPdfMessage(raw), null);
  }
});
