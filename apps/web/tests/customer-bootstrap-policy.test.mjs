import { test } from "node:test";
import assert from "node:assert/strict";
import { createServer } from "node:http";
import { requestCustomerApi, bootstrapState, bootstrapDiagnostic } from "../src/lib/customerBootstrapPolicy.ts";

const input = { enabled: true, forwardedToken: "fixture.only.synthetic", baseUrl: "https://api.example.test",
  path: "/api/v1/mobile/bootstrap" };
test("strict gateway header, no missing/invalid credential or invalid base fetch", async () => {
  const never = async () => { throw new Error("should not be called"); };
  for (const [changes, kind] of [
    [{ enabled: false }, "disabled"],
    [{ forwardedToken: null }, "missing_token"],
    [{ forwardedToken: "one,two" }, "malformed_token"],
    [{ baseUrl: "https://user:pass@api.example.test" }, "invalid_base"],
    [{ path: "/api/v1/../../health" }, "invalid_base"],
  ]) assert.equal((await requestCustomerApi({...input,...changes},never)).kind,kind);
});
test("actual HTTP round trip sends exactly the gateway credential and captures status safely", async () => {
  const server = createServer((request,response) => {
    assert.equal(request.headers.authorization, "Bearer fixture.only.synthetic");
    response.setHeader("x-trace-id","a".repeat(32));
    response.writeHead(401);
    response.end("private-fixture-response");
  });
  await new Promise(resolve=>server.listen(0,"127.0.0.1",resolve));
  try {
    const result = await requestCustomerApi({...input,baseUrl:`http://127.0.0.1:${server.address().port}`});
    assert.equal(result.kind,"http");
    const state=bootstrapState(result,null,false);
    assert.equal(state,"unauthorized");
    const diag=bootstrapDiagnostic(result,state);
    assert.deepEqual(diag,{event:"customer-bootstrap",result:"unauthorized",forwarded:true,attempted:true,status:401,trace:"a".repeat(32)});
    assert(!JSON.stringify(diag).includes("fixture"));
  } finally { await new Promise(resolve=>server.close(resolve)); }
});
test("separates valid, activation, forbidden, unavailable and malformed responses",async ()=>{
  for(const [status,payload,valid,expected] of [
    [200,{},true,"ready"],[200,{},false,"invalid_response"],[401,{},false,"unauthorized"],
    [403,{code:"local_user_not_found"},false,"activation_required"],[403,{code:"other"},false,"forbidden"],
    [503,{},false,"unavailable"],
  ]){
    const result=await requestCustomerApi(input,async()=>new Response(JSON.stringify(payload),{status}));
    assert.equal(bootstrapState(result,payload,valid),expected);
  }
  assert.equal((await requestCustomerApi(input,async()=>{throw new Error("private fixture") })).kind,"network_error");
});

// Structured monthly collection scope, status and request-body contract.
import "./structured-collection.test.mjs";
