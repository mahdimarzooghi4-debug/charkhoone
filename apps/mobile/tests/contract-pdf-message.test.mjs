import test from "node:test";
import assert from "node:assert/strict";
import { acceptContractPdfMessage, contractPdfReaderOrigin, contractPdfReaderUrl, isContractPdfReaderUrl, toPersianContractText } from "../src/pdf/contractPdfTypes.ts";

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

test("allows only the inline reader's exact Android origin or legacy URL", () => {
  assert.equal(contractPdfReaderUrl, contractPdfReaderOrigin + "/");
  assert.equal(isContractPdfReaderUrl(contractPdfReaderOrigin), true);
  assert.equal(isContractPdfReaderUrl(contractPdfReaderUrl), true);
  for (const url of [null, undefined, "null", "about:blank", "data:text/html,test",
    contractPdfReaderUrl + "?redirect=yes", contractPdfReaderUrl + "#fragment",
    contractPdfReaderUrl + "another", contractPdfReaderOrigin + ".example.org/",
    "http://contract-pdf.charkhoone.invalid/", "https://example.org/"]) {
    assert.equal(isContractPdfReaderUrl(url), false);
  }
});

test("tracking is optional and exactly 13 digits; the civic plaque keeps its hyphen", () => {
  const valid = {value: "0100000000007", page: 1};
  const plate = {value: "21-3", page: 1};
  const bridge = trackingCode => acceptContractPdfMessage(JSON.stringify({
    kind: "contract-pdf-draft", fields: {trackingCode, plate}
  }));
  assert.deepEqual(bridge(valid), {trackingCode: valid, plate});
  for (const invalid of [{...valid, value: "000012345678"}, {...valid, value: "01000000000070"}, {...valid, page: 2}]) {
    assert.deepEqual(bridge(invalid), {plate});
  }
  assert.equal(toPersianContractText(valid.value), "۰۱۰۰۰۰۰۰۰۰۰۰۷");
  assert.equal(toPersianContractText("پلاک 21-٣ / 1405/01/02"), "پلاک ۲۱-۳ / ۱۴۰۵/۰۱/۰۲");
});
