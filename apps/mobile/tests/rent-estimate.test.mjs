import test from "node:test";
import assert from "node:assert/strict";
import { allowed,formatEstimateRial,getRentPolicy,getRentQuote,normalizeRial,parsePolicy,parseQuote } from "../src/api/rentEstimate.ts";
const policy={minDepositRial:100,maxDepositRial:1000,minRentRial:10,maxRentRial:100,conversionRatio:0.05};
test("configured policy has exact limits, Persian numeric input and no local fallback",async()=>{
  assert.deepEqual(parsePolicy({revision:2,value:policy}),policy);
  assert.throws(()=>parsePolicy({revision:2,value:{...policy,conversionRatio:0}}));
  assert.throws(()=>parsePolicy({revision:2,value:{...policy,minDepositRial:1001}}));
  assert.throws(()=>parsePolicy({revision:2,value:{...policy,minRentRial:1.5}}));
  assert.equal(normalizeRial("۱٬۰۰۰"),"1000");
  assert.equal(normalizeRial("١٠"),"10");
  assert.equal(normalizeRial("-1"),null);
  assert.equal(normalizeRial("1.5"),null);
  assert.equal(normalizeRial("1000000000000001"),null);
  assert.equal(allowed(policy,"۱۰۰","۱۰"),true);
  assert.equal(allowed(policy,"۹۹","۱۰"),false);
  assert.equal(allowed(policy,"۱۰۰۰","۱۰۱"),false);
  await assert.rejects(getRentPolicy(async()=>{throw Error("unavailable");}));
});
test("request uses server result verbatim, not a local conversion",async()=>{
  const seen=[];
  const request=async(path,init)=>{seen.push([path,init.cache]);return path.endsWith("policy")?{revision:2,value:policy}:{fullDepositRial:"9007199254740993000",conversionRatio:"0.05"};};
  await getRentPolicy(request);
  assert.deepEqual(await getRentQuote(request,"۱۰۰","۱۰"),{fullDepositRial:"9007199254740993000",conversionRatio:"0.05"});
  assert.deepEqual(seen,[["/api/v1/public/calculator-policy","no-store"],["/api/v1/public/calculator?cashDepositRial=100&monthlyRentRial=10","no-store"]]);
  assert.equal(formatEstimateRial("9007199254740993000"),"۹٬۰۰۷٬۱۹۹٬۲۵۴٬۷۴۰٬۹۹۳٬۰۰۰ ریال");
  assert.throws(()=>parseQuote({fullDepositRial:300,conversionRatio:"0.05"}));
  assert.throws(()=>parseQuote({fullDepositRial:"300",conversionRatio:"0"}));
});

import { buildFinancingInputs, getFinancingQuote, grades, formatToman, formatTomanInput } from "../src/api/financingEstimate.ts";

const fullPolicy = {minDepositRial:0,maxDepositRial:10_000_000_000,minRentRial:0,maxRentRial:500_000_000,conversionRatio:.03};
const exactInputs = {cashDepositRial:"5000000000",monthlyRentRial:"200000000",creditSubGrade:"C3",annualInterestPercent:"23"};
// Same authoritative response contract as the web calculator; not calculated
// or fabricated by the native client if the server cannot be reached.
const fullResult = {...exactInputs,estimateOnly:true,termMonths:12,conversionRatio:"0.03",gradeRatio:"0.40",ownerFeeRate:"0.005",
  rentEquivalentRial:"6666666666",fullDepositRial:"11666666666",estimatedLoanRial:"4666666666",
  minimumGradeLoanRial:"3499999999",maximumGradeLoanRial:"6416666666",tenantContributionRial:"7000000000",
  monthlyInterestRial:"89444444",twelveMonthInterestRial:"1073333328",monthlyDifferenceRial:"110555556",
  ownerGrossRial:"349999999",ownerFeeRial:"1749999",ownerNetRial:"348250000"};

test("native financing form accepts Persian Toman and rate, every authoritative grade, and enforces policy limits", () => {
  assert.deepEqual(grades, ["A1","A2","A3","B1","B2","B3","C1","C2","C3","D1","D2","D3","E1","E2","E3"]);
  assert.deepEqual(buildFinancingInputs(fullPolicy,"۵۰۰٬۰۰۰٬۰۰۰","۲۰٬۰۰۰٬۰۰۰","C3","٢٣"), exactInputs);
  assert.equal(buildFinancingInputs(fullPolicy,"100","10","A1","۲۳٫۱۲۵")?.annualInterestPercent,"23.125");
  for (const grade of grades) assert.equal(buildFinancingInputs(fullPolicy,"100","10",grade,"0")?.creditSubGrade,grade);
  for (const [cash,rent,grade,rate] of [
    ["1000000001","10","A1","23"], ["100","50000001","A1","23"],
    ["1.5","10","A1","23"], ["100","1.5","A1","23"], ["100","10","Z3","23"],
    ["100","10","A1","101"], ["100","10","A1","-1"], ["100","10","A1","23.00001"],
  ]) assert.equal(buildFinancingInputs(fullPolicy,cash,rent,grade,rate),null);
  assert.equal(buildFinancingInputs({...fullPolicy,minDepositRial:1000,minRentRial:100},"99","10","A1","23"),null);
});

test("full native financing request uses live API and displays authoritative tenant and owner amounts exactly", async () => {
  const signal = new AbortController().signal;
  const seen = [];
  const result = await getFinancingQuote(async(path,init) => {
    seen.push([path,init]);
    return fullResult;
  }, fullPolicy,"۵۰۰٬۰۰۰٬۰۰۰","۲۰٬۰۰۰٬۰۰۰","C3","۲۳", signal);
  assert.deepEqual(seen,[["/api/v1/public/calculator/financing?cashDepositRial=5000000000&monthlyRentRial=200000000&creditSubGrade=C3&annualInterestPercent=23",{cache:"no-store",signal}]]);
  assert.deepEqual(result,fullResult);
  assert.equal(formatToman(result.fullDepositRial),"۱٬۱۶۶٬۶۶۶٬۶۶۶.۶ تومان");
  assert.equal(formatToman(result.ownerNetRial),"۳۴٬۸۲۵٬۰۰۰ تومان");
});

test("native financing fails closed on unavailable provider, unapproved/mismatched or malformed results", async () => {
  let calls = 0;
  await assert.rejects(getFinancingQuote(async()=>{calls++;return fullResult;},fullPolicy,"1010000000","10","A1","23"));
  assert.equal(calls,0);
  await assert.rejects(getFinancingQuote(async()=>{throw Error("unavailable");},fullPolicy,"500000000","20000000","C3","23"));
  for (const tamper of [
    {estimateOnly:false},{creditSubGrade:"D3"},{annualInterestPercent:"24"},
    {cashDepositRial:"5000000010"},{fullDepositRial:"11666666667"},{ownerNetRial:"348250001"},
    {tenantContributionRial:"7000000001"},{twelveMonthInterestRial:"1073333329"},
    {monthlyDifferenceRial:"110555557"},{termMonths:24},{conversionRatio:"0"},{ownerFeeRate:"0.01"},
  ]) await assert.rejects(getFinancingQuote(async()=>({...fullResult,...tamper}),fullPolicy,"500000000","20000000","C3","23"));
});

test("negative monthly difference survives the real response as a cost increase and never becomes savings", async () => {
  const result = {
    cashDepositRial:"1000",monthlyRentRial:"0",creditSubGrade:"A1",annualInterestPercent:"23",
    estimateOnly:true,termMonths:12,conversionRatio:"0.03",gradeRatio:"0.55",ownerFeeRate:"0.005",
    rentEquivalentRial:"0",fullDepositRial:"1000",estimatedLoanRial:"550",minimumGradeLoanRial:"300",
    maximumGradeLoanRial:"550",tenantContributionRial:"450",monthlyInterestRial:"10",twelveMonthInterestRial:"120",
    monthlyDifferenceRial:"-10",ownerGrossRial:"30",ownerFeeRial:"0",ownerNetRial:"30",
  };
  const quote = await getFinancingQuote(async()=>result,fullPolicy,"100","0","A1","23");
  assert.equal(quote.monthlyDifferenceRial,"-10");
  assert.equal(formatToman(quote.monthlyDifferenceRial),"−۱ تومان");
});

test("Persian grouping does not rely on Android BigInt localization",()=>{
 const old=BigInt.prototype.toLocaleString;try{BigInt.prototype.toLocaleString=function(){return this.toString()};assert.equal(formatToman("9007199254740993001"),"۹۰۰٬۷۱۹٬۹۲۵٬۴۷۴٬۰۹۹٬۳۰۰.۱ تومان");assert.equal(formatTomanInput("۱۲۳۴۵۶۷۸۹"),"۱۲۳٬۴۵۶٬۷۸۹");assert.equal(formatTomanInput(""),"");assert.equal(formatTomanInput("0"),"۰");assert.equal(buildFinancingInputs(fullPolicy,"۱٫۵","۱۰","A1","23"),null);}finally{BigInt.prototype.toLocaleString=old;}
});
