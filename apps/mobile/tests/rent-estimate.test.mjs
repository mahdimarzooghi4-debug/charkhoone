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
