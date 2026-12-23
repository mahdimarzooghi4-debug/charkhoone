import assert from "node:assert/strict";
import test from "node:test";
import { validateMobileAuthorizationCallback } from "../src/auth/authorizationCodeGuard.ts";

const request = { state: "fresh-state", codeVerifier: "fresh-pkce-verifier" };

test("accepts bound state and code with PKCE verifier", () => {
  assert.equal(validateMobileAuthorizationCallback(
    { state: "fresh-state", code: "authorization-code" }, request), null);
});

test("rejects foreign or missing state before exchanging any code", () => {
  for (const state of ["other-state", "", undefined]) {
    assert.equal(validateMobileAuthorizationCallback(
      { state, code: "authorization-code" }, request), "mobile_oidc_state_mismatch");
  }
  assert.equal(validateMobileAuthorizationCallback(
    { state: "fresh-state", code: "authorization-code" },
    { state: "", codeVerifier: "fresh-pkce-verifier" }), "mobile_oidc_state_mismatch");
});

test("rejects missing code or PKCE verifier", () => {
  assert.equal(validateMobileAuthorizationCallback(
    { state: "fresh-state" }, request), "mobile_oidc_code_exchange_invalid");
  assert.equal(validateMobileAuthorizationCallback(
    { state: "fresh-state", code: "authorization-code" },
    { state: "fresh-state" }), "mobile_oidc_code_exchange_invalid");
});
