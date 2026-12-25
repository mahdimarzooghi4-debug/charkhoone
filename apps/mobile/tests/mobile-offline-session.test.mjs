import {test} from 'node:test';
import assert from 'node:assert/strict';
import {pendingMobileRevocation,isSignedOutRecord,revokeMobileRefreshToken,isTerminalRefreshError} from '../src/auth/offlineSession.ts';
const issuer='https://issuer.example/realms/charkhoone', client='charkhoone-mobile', endpoint=issuer+'/protocol/openid-connect/revoke';
const record=pendingMobileRevocation(issuer,client,'synthetic-refresh-token');
test('logout tombstone is not an active token and revocation sends only the exact mobile refresh token',async()=>{
 assert.equal(isSignedOutRecord(JSON.parse(JSON.stringify(record))),true);
 assert.equal('accessToken' in record,false);
 let calls=0;
 assert.equal(await revokeMobileRefreshToken(record,issuer,client,endpoint,async(url,options)=>{
  calls++; assert.equal(url,endpoint); assert.equal(options.method,'POST'); assert.equal(options.redirect,'error');
  assert.deepEqual(Object.fromEntries(new URLSearchParams(options.body)),{client_id:client,token:'synthetic-refresh-token',token_type_hint:'refresh_token'}); return {ok:true};
 }),true); assert.equal(calls,1);
});
test('wrong issuer/client/endpoint never receives a token; offline and non-success remain pending',async()=>{
 for(const a of [[issuer,'foreign',endpoint],['https://evil.example',client,endpoint],[issuer,client,'https://evil.example/revoke']]) assert.equal(await revokeMobileRefreshToken(record,...a,async()=>assert.fail()),false);
 assert.equal(await revokeMobileRefreshToken(record,issuer,client,endpoint,async()=>{throw Error('offline')}),false);
 assert.equal(await revokeMobileRefreshToken(record,issuer,client,endpoint,async()=>({ok:false})),false);
});
test('only authoritative token invalidity ends a stored session, not temporary connection errors',()=>{
 assert.equal(isTerminalRefreshError({code:'invalid_grant'}),true); assert.equal(isTerminalRefreshError({code:'invalid_token'}),true);
 for(const x of [new TypeError('Network request failed'),{code:'temporarily_unavailable'},{code:'invalid_client'},null]) assert.equal(isTerminalRefreshError(x),false);
});
