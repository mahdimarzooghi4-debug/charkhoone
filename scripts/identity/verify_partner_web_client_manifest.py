#!/usr/bin/env python3
"""Static check only; never contacts or changes an issuer."""
import json
from pathlib import Path
p=Path(__file__).resolve().parents[2]/'deploy/keycloak/partner-web/clients.candidate.json'
m=json.loads(p.read_text());assert m['realm']=='charkhoone' and m['status']=='disabled-review-candidate'
expected={'bank':'bank-staff','brokerage':'brokerage-staff-manager','organization':'organization-staff'}
assert set(x['kind'] for x in m['clients'])==set(expected) and len(m['clients'])==3
for x in m['clients']:
    kind=x['kind'];c=x['client'];cid='charkhoone-'+kind+'-web'
    assert c['clientId']==cid and c['redirectUris']==['https://char-khoone.ir/'+kind+'-auth/callback']
    assert c['enabled'] is False and c['publicClient'] is False and c['standardFlowEnabled'] is True
    assert all(c[k] is False for k in ('directAccessGrantsEnabled','implicitFlowEnabled','serviceAccountsEnabled','fullScopeAllowed'))
    assert c['attributes']=={'pkce.code.challenge.method':'S256'} and c['webOrigins']==[] and c['optionalClientScopes']==[] and 'secret' not in c
    assert x['requiredScopeRole']=={'client':'charkhoone-api','role':expected[kind]}
    maps={mp['name']:mp for mp in c['protocolMappers']};assert len(maps)==5
    assert maps['charkhoone-api audience']['config']['included.custom.audience']=='charkhoone-api'
    assert maps['portal audience']['config']['included.client.audience']==cid
    assert {maps[n]['config']['claim.name'] for n in ('charkhoone application roles','scoped proxy role')}=={'charkhoone_roles','resource_access.charkhoone-api.roles'}
    assert maps['registry verified staff phone']['protocolMapper']=='charkhoone-staff-verified-phone'
    assert all(mp['config'].get('access.token.claim')=='true' and mp['config'].get('id.token.claim')=='false' for mp in maps.values())
    ingress=(p.parents[2]/('compose.'+kind+'-web-ingress.yaml')).read_text();assert '--client-id='+cid in ingress and '--allowed-role=charkhoone-api:'+expected[kind] in ingress and '--code-challenge-method=S256' in ingress
print('PARTNER_WEB_CLIENT_MANIFEST_DISABLED_OK')
