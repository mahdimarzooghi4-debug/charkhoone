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

# Employee ingress is an independently selected replacement, not a change to
# the manager-only overlay, and exact role names are scoped per client.
employee=json.loads((p.parent/'employee-roles.candidate.json').read_text())
assert employee['realm']=='charkhoone' and employee['status']=='disabled-review-candidate' and employee['applicationClient']=='charkhoone-api'
employee_roles={'bank':'bank-staff-employee','organization':'organization-staff-employee','brokerage':'brokerage-staff'}
assert set(x['kind'] for x in employee['roles'])==set(employee_roles) and len(employee['roles'])==3
stage=json.loads((p.parent.parent/'charkhoone-stage-realm.json').read_text())
stage_roles={r['name']:r for r in stage['roles']['client']['charkhoone-api']}
for x in employee['roles']:
    kind=x['kind'];role=employee_roles[kind];manager=expected[kind]
    assert x=={'kind':kind,'role':role,'existing':kind=='brokerage','composite':False,
        'portalClient':'charkhoone-'+kind+'-web','managerRole':manager,'ingressReplacement':'compose.'+kind+'-employee-web-ingress.yaml'}
    assert role in stage_roles and role!=manager and stage_roles[role].get('composite',False) is False
    original=(p.parents[2]/('compose.'+kind+'-web-ingress.yaml')).read_text()
    replacement=(p.parents[2]/x['ingressReplacement']).read_text()
    assert original.count('--allowed-role=')==1 and role not in original.replace(manager,'')
    assert replacement.count('--allowed-role=')==2
    assert replacement.splitlines()[2:]==original.replace('      - --allowed-role=charkhoone-api:'+manager,
        '      - --allowed-role=charkhoone-api:'+manager+'\n      - --allowed-role=charkhoone-api:'+role).splitlines()
print('PARTNER_EMPLOYEE_ROLE_AND_INGRESS_CANDIDATES_DISABLED_OK')
