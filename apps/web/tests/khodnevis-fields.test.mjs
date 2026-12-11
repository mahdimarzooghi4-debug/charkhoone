import test from "node:test";
import assert from "node:assert/strict";
import { extractKhodnevisFields, readKhodnevisLine } from "../src/app/user/contracts/register/khodnevis-fields.ts";

const p = (text, x, y, width = 30) => ({ text, x, y, width });
const first = [
  p("ماده ۱: طرفین قرارداد", 430, 680, 130),
  p("نام و نام خانوادگی تلفن همراه کد ملی نام پدر سهم", 290, 611, 210),
  p("مالک نمونه", 510, 578), p("00000000000", 410, 578),
  p("0000000000", 305, 578), p("نمونه", 207, 578), p("۱", 70, 578),
  p("اطلاعات هویتی مستأجر", 465, 526, 93),
  p("نام شرکت نوع شرکت شناسه ملی شرکت نام مدیرعامل سهم", 290, 498, 215),
  p("شرکت نمونه", 510, 465), p("نمونه", 410, 465),
  p("00000000000", 305, 465), p("مدیر نمونه", 207, 465), p("۱", 70, 465),
  p("ماده ۲: موضوع قرارداد و مشخصات مورد اجاره", 340, 422, 226),
  p("1111111111 نشانی شهر نمونه پلاک ۲۴ واحد ۳", 288, 352, 255),
  p("ماده ۳: مدت اجاره", 470, 119, 90),
  p("مدت اجاره از تاریخ ۱۴۰۵/۰۱/۰۲ تا تاریخ ۱۴۰۶/۰۱/۰۲", 270, 74, 300),
];
const second = [
  p("ماده ۴: اجاره‌بها و نحوه پرداخت", 382, 732, 170),
  p("میزان قرض‌الحسنه مبلغ ۹۰٬۰۰۰ ریال", 285, 686, 215),
  p("میزان اجاره‌بها از قرار ماهیانه مبلغ ۰ ریال", 290, 647, 270),
  p("مبلغ ۱۰۰۰ ریال جریمه است", 340, 525, 140),
];

test("extracts labelled fields with source pages, preserves zero rent and separates the parties", () => {
  const draft = extractKhodnevisFields([first, second]);
  assert.deepEqual(draft.owner, { value: "مالک نمونه", page: 1 });
  assert.deepEqual(draft.tenant, { value: "شرکت نمونه", page: 1 });
  assert.deepEqual(draft.depositRial, { value: "90000", page: 2 });
  assert.deepEqual(draft.rentRial, { value: "0", page: 2 });
  assert.deepEqual(draft.start, { value: "1405/01/02", page: 1 });
  assert.deepEqual(draft.end, { value: "1406/01/02", page: 1 });
  assert.equal(draft.postalCode?.value, "1111111111");
  assert.equal(draft.unit?.value, "3");
  assert.equal(draft.plate?.value, "24");
  assert.equal("trackingCode" in draft, false);
});

test("rejects a blank scan and keeps an absent amount blank instead of borrowing another amount", () => {
  assert.throws(() => extractKhodnevisFields([[], []]), /template/u);
  const draft = extractKhodnevisFields([first, second.filter(row => row.y !== 647)]);
  assert.equal(draft.rentRial, undefined);
});

test("reassembles fragmented numbers without reversing the digits", () => {
  const parts = "۱۴۰۵/۰۱/۰۲".split("").map((c, i) => p(c, 140 + i * 5, 70, 5));
  assert.equal(readKhodnevisLine(parts), "1405/01/02");
});

test("web review reads an exact labelled tracking code and a dash-separated civic plaque", () => {
  const withHeaders = [
    p("کد رهگیری: ۱۲۳۴۵۶۷۸۹۰۱۲۳", 290, 760, 150),
    p("کد رهگیری: 1234567890123", 290, 740, 150),
    ...first.filter(row => row.y !== 352),
    p("1111111111 نشانی: شهر نمونه پلاک -۶ طبقه ۲ واحد ۳ پلاک ثبتی فرعی به شماره ۳۷", 288, 352, 255),
  ];
  const draft = extractKhodnevisFields([withHeaders, second], { webReview: true });
  assert.deepEqual(draft.trackingCode, { value: "1234567890123", page: 1 });
  assert.deepEqual(draft.plate, { value: "6", page: 1 });
  assert.equal(extractKhodnevisFields([withHeaders, second]).trackingCode, undefined);
});

test("web review never borrows a cadastral number, unlabeled number or malformed/conflicting tracking codes", () => {
  const withAddress = [
    ...first.filter(row => row.y !== 352),
    p("نشانی: شهر نمونه پلاک ثبتی فرعی به شماره ۳۷", 288, 352, 255),
    p("شناسه 1234567890123", 290, 790, 150),
    p("کد رهگیری: 123456789012", 290, 770, 150),
    p("کد رهگیری: 12345678901234", 290, 750, 150),
    p("کد رهگیری: 1234567890123 4", 290, 730, 150),
  ];
  const draft = extractKhodnevisFields([withAddress, second], { webReview: true });
  assert.equal(draft.trackingCode, undefined);
  assert.equal(draft.plate, undefined);
  const conflict = [
    p("کد رهگیری: 1234567890123", 290, 820, 150),
    p("کد رهگیری: 1234567890124", 290, 810, 150),
    ...withAddress,
  ];
  assert.equal(extractKhodnevisFields([conflict, second], { webReview: true }).trackingCode, undefined);
});
