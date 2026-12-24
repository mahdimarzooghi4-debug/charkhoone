import {test} from 'node:test';
import assert from 'node:assert/strict';
import {parseFinancingEstimate,rialFromToman,formatToman} from '../src/lib/financingEstimate.ts';
const expected={cashDepositRial:'5000000000',monthlyRentRial:'200000000',creditSubGrade:'C3',annualInterestPercent:'23'};
const result={...expected,estimateOnly:true,termMonths:12,conversionRatio:'0.03',gradeRatio:'0.40',ownerFeeRate:'0.005',rentEquivalentRial:'6666666666',fullDepositRial:'11666666666',estimatedLoanRial:'4666666666',minimumGradeLoanRial:'3499999999',maximumGradeLoanRial:'6416666666',tenantContributionRial:'7000000000',monthlyInterestRial:'89444444',twelveMonthInterestRial:'1073333328',monthlyDifferenceRial:'110555556',ownerGrossRial:'349999999',ownerFeeRial:'1749999',ownerNetRial:'348250000'};
test('exact rial arithmetic, Persian formatting and estimate-only boundary',()=>{
 assert.equal(rialFromToman('۵۰۰٬۰۰۰٬۰۰۰'),'5000000000');assert.equal(rialFromToman('۱٫۵'),null);
 assert.equal(formatToman('11666666666'),'۱٬۱۶۶٬۶۶۶٬۶۶۶٫۶ تومان');
 assert.deepEqual(parseFinancingEstimate(result,expected),result);
 for(const tamper of [{estimateOnly:false},{creditSubGrade:'A1'},{annualInterestPercent:'24'},{fullDepositRial:'11666666667'},{tenantContributionRial:'7000000001'},{ownerNetRial:'348250001'},{monthlyDifferenceRial:'110555557'},{twelveMonthInterestRial:'1073333329'},{termMonths:24}])assert.equal(parseFinancingEstimate({...result,...tamper},expected),null);
});
