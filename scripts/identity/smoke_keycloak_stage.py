#!/usr/bin/env python3
"""Exercise the actual stage realm in a disposable local Keycloak (no SMS)."""
import base64
import hashlib
import http.cookiejar
import json
import os
from pathlib import Path
import re
import secrets
import uuid
import shutil
import socket
import ssl
import subprocess
import sys
import tempfile
import time
from html import unescape
from urllib.error import HTTPError, URLError
from urllib.parse import parse_qs, urlencode, urlsplit, urljoin
from urllib.request import (HTTPSHandler, HTTPRedirectHandler, HTTPCookieProcessor,
                            ProxyHandler, Request, build_opener)

REALM = 'charkhoone-stage'
API = 'charkhoone-api'
# Exercise the exact production mobile client ID in the disposable OTP lane.
# The separate baseline stage smoke retains its original stage identifier.
MOBILE = 'charkhoone-mobile' if '--otp-session-rehearsal' in sys.argv else 'charkhoone-mobile-stage'
CUSTOMER_WEB = 'charkhoone-customer-web'
CALLBACK = 'charkhoone://auth/callback'
OTP_SERVICE = 'charkhoone-otp-issuer-rehearsal'
OTP_AUDIENCE = 'charkhoone-otp-bridge-rehearsal'
EVIDENCE_CLIENT = 'charkhoone-otp-evidence-caller-rehearsal'
EVIDENCE_AUDIENCE = 'charkhoone-otp-evidence-resource-rehearsal'
ROOT = Path(__file__).resolve().parents[2]


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def rehearsal(home: Path, work: Path, otp_session_rehearsal=False) -> None:
    instance = work / 'keycloak'
    shutil.copytree(home, instance, ignore=shutil.ignore_patterns('data'))
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        port = sock.getsockname()[1]
    cert, key = work / 'tls.pem', work / 'tls.key'
    subprocess.run(['openssl', 'req', '-x509', '-newkey', 'rsa:2048', '-nodes',
                    '-keyout', str(key), '-out', str(cert), '-days', '1',
                    '-subj', '/CN=localhost',
                    '-addext', 'subjectAltName=DNS:localhost'],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    realm_json = ROOT / 'deploy/keycloak/charkhoone-stage-realm.json'
    imported = instance / 'data/import'
    imported.mkdir(parents=True)
    if otp_session_rehearsal:
        fixture_realm = json.loads(realm_json.read_text())
        for client in fixture_realm['clients']:
            if client['clientId'] == 'charkhoone-mobile-stage':
                client['clientId'] = MOBILE
        (imported / realm_json.name).write_text(json.dumps(fixture_realm))
    else:
        shutil.copy2(realm_json, imported / realm_json.name)
    base = f'https://localhost:{port}'
    issuer = f'{base}/realms/{REALM}'
    admin_name, admin_password = 'temporary-bootstrap', secrets.token_urlsafe(27)
    tls = ssl.create_default_context(cafile=str(cert))

    def opener():
        return build_opener(ProxyHandler({}), HTTPSHandler(context=tls),
                            HTTPCookieProcessor(http.cookiejar.CookieJar()), NoRedirect())

    api_http = opener()
    observed_roles = set()
    bridge_proc = None
    bridge_log = None

    def call(url, *, form=None, body=None, token=None, method=None, browser=api_http):
        headers = {}
        data = None
        if form is not None:
            data = urlencode(form).encode()
            headers['Content-Type'] = 'application/x-www-form-urlencoded'
        if body is not None:
            data = json.dumps(body).encode()
            headers['Content-Type'] = 'application/json'
        if token:
            headers['Authorization'] = f'Bearer {token}'
        return browser.open(Request(url, data=data, headers=headers, method=method), timeout=12)

    def decode(response):
        return json.load(response)

    auto_send_script_checked = False
    customer_code_message = 'کد تأیید را وارد کنید. اگر پیامک دریافت نکردید، ارسال مجدد را انتخاب کنید.'

    def assert_auto_send(page, browser, expected=True):
        """The second POST crosses the real issuer's transaction boundary;
        it is automatically initiated by the local script, never a GET or
        direct API call. The HTTP rehearsal follows the same form action."""
        nonlocal auto_send_script_checked
        marker = 'data-otp-auto-send="true"'
        asset = re.search(r'<script defer src="([^"]+/charkhoone-otp/auto-send\.js)"></script>', page)
        assert (marker in page) == expected, 'Unexpected auto-send phase'
        assert bool(asset) == expected, 'Unexpected auto-send script'
        if not expected:
            return
        assert re.search(r'<form method="post" action="[^"]+" data-otp-auto-send="true">', page)
        assert re.search(r'<button type="submit" name="operation" value="send" data-otp-send-button>', page)
        asset_url = urljoin(base, unescape(asset[1]))
        assert asset_url.startswith(base + '/')
        with call(asset_url, browser=browser) as response:
            assert response.status == 200
            body = response.read()
        assert body == (ROOT / 'deploy/keycloak/otp-spi/src/main/resources/theme-resources/resources/charkhoone-otp/auto-send.js').read_bytes()
        if not auto_send_script_checked:
            # Execute the actual served script against a minimal form boundary.
            # Verify fresh navigation, preserved submitter, duplicate guards,
            # reload/history and unrelated forms. No credentials are involved.
            subprocess.run(['node', str(ROOT/'scripts/identity/test-auto-send.js')], input=body, check=True)
            auto_send_script_checked = True

    def login(name, password, client=MOBILE, callback=CALLBACK, client_secret=None, evidence_token=None,
              wrong_token=None, otp_code_file=None, mobile=None, change_password=None,
              expect_password_rejection=False, token_capture=None):
        location = None
        browser = opener()
        verifier = secrets.token_urlsafe(55)
        challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b'=').decode()
        state = secrets.token_urlsafe(18)
        params = dict(client_id=client, response_type='code', scope='openid', state=state,
                      redirect_uri=callback, code_challenge=challenge, code_challenge_method='S256')
        if otp_code_file is not None and client == MOBILE:
            params['scope'] = 'openid profile offline_access'
        if change_password is not None:
            # Native Keycloak application-initiated action, requiring fresh authentication.
            params.update(kc_action='UPDATE_PASSWORD', prompt='login')
        url = f'{issuer}/protocol/openid-connect/auth?{urlencode(params)}'
        with call(url, browser=browser) as response:
            html = response.read().decode()
        form = re.search(r'<form\b[^>]*\baction="([^"]+)"', html)
        assert form, 'Keycloak login form missing'
        form_url = unescape(form[1])
        assert form_url.startswith(issuer + '/login-actions/')
        def submit_password_action(action, fields):
            # Keycloak may redirect to its required-action page before presenting
            # UPDATE_PASSWORD. Follow only the same issuer's required-action GET;
            # keep the final OAuth redirect for the existing state/PKCE assertions.
            try:
                return call(action, form=fields, browser=browser)
            except HTTPError as err:
                target = err.headers.get('Location', '')
                for _ in range(3):
                    if err.code != 302 or not target.startswith(issuer + '/login-actions/required-action?'):
                        raise err
                    try:
                        return call(target, browser=browser)
                    except HTTPError as next_err:
                        err = next_err
                        target = err.headers.get('Location', '')
                raise err

        try:
            credentials = dict(username=name, password=password, credentialId='')
            if mobile is not None:
                assert 'otp-mobile' in html
                assert_auto_send(html, browser, False)
                if otp_code_file is not None:
                    assert not otp_code_file.exists()
                credentials = dict(operation='identify', mobile=mobile)
            response = (submit_password_action(form_url, credentials) if change_password is not None
                        else call(form_url, form=credentials, browser=browser))
            with response:
                if expect_password_rejection:
                    rejected = response.read().decode()
                    assert 'password-new' not in rejected and 'name="password"' in rejected
                    return None
                if change_password is not None:
                    page = response.read().decode()
                    assert 'password-new' in page and 'password-confirm' in page
                    action = re.search(r'<form\b[^>]*\baction="([^"]+)"', page)
                    assert action and unescape(action[1]).startswith(issuer + '/login-actions/')
                    # No administrator API or application password storage. Disposable fixture only.
                    with submit_password_action(unescape(action[1]), {'password-new': change_password,
                              'password-confirm': change_password}):
                        raise AssertionError('Expected OAuth redirect after Keycloak password update')
                if otp_code_file is not None:
                    def otp_action(page):
                        match = re.search(r'<form\b[^>]*\baction="([^"]+)"', page)
                        assert match, 'OTP form missing'
                        action = unescape(match[1])
                        assert action.startswith(issuer + '/login-actions/')
                        return action

                    start_page = response.read().decode()
                    auto_customer = mobile is not None and client in (MOBILE, CUSTOMER_WEB)
                    assert_auto_send(start_page, browser, auto_customer)
                    if not auto_customer:
                        assert 'ارسال کد ورود' in start_page
                    assert not otp_code_file.exists(), 'No SMS until committed session-bound POST'
                    with call(otp_action(start_page), form={'operation': 'send'}, browser=browser) as r:
                        code_page = r.read().decode()
                    assert 'otp-code' in code_page and otp_code_file.exists()
                    assert_auto_send(code_page, browser, False)
                    if mobile is not None:
                        assert (customer_code_message if auto_customer else 'در صورت امکان، کد ورود ارسال می‌شود.') in code_page
                    code = otp_code_file.read_text()
                    otp_code_file.unlink()
                    assert re.fullmatch(r'[0-9]{6}', code)
                    # Immediate resend must be denied by the real shared budget.
                    with call(otp_action(code_page), form={'operation': 'resend'}, browser=browser) as r:
                        code_page = r.read().decode()
                    assert 'otp-code' in code_page and not otp_code_file.exists()
                    assert_auto_send(code_page, browser, False)
                    if mobile is not None:
                        assert (customer_code_message if auto_customer else 'در صورت امکان، کد ورود ارسال می‌شود.') in code_page
                    wrong = ('1' if code[0] == '0' else '0') + code[1:]
                    with call(otp_action(code_page), form={'operation': 'verify', 'code': wrong}, browser=browser) as r:
                        code_page = r.read().decode()
                    assert 'کد واردشده معتبر نیست.' in code_page
                    with call(otp_action(code_page), form={'operation': 'verify', 'code': code}, browser=browser):
                        raise AssertionError('Expected OAuth redirect only after valid OTP')
                assert evidence_token is not None, 'Unexpected additional authentication challenge'
                probe = decode(response)
                assert probe['action'].startswith(issuer + '/login-actions/')
                evidence_url = issuer + '/charkhoone-otp-evidence/resolve'
                requested = dict(realm=REALM, clientId=client, sessionId=probe['handle'], purpose='Login')
                for bad_token in (None, wrong_token):
                    try:
                        with call(evidence_url, body=requested, token=bad_token):
                            raise AssertionError('Unauthorized evidence access')
                    except HTTPError as err:
                        assert err.code in (401, 403)
                evidence = decode(call(evidence_url, body=requested, token=evidence_token))
                assert evidence['realm'] == REALM and evidence['clientId'] == client
                assert evidence['sessionId'] == probe['handle'] and evidence['purpose'] == 'Login'
                assert evidence['subject'] and evidence['roleIds']
                assert evidence['customerRoleId'] in evidence['roleIds']
                observed_roles.update(evidence['roleIds'])
                for invalid in (dict(requested, sessionId=probe['handle'] + 'x'),
                                dict(requested, purpose='PasswordRecovery'),
                                dict(requested, clientId='foreign')):
                    try:
                        with call(evidence_url, body=invalid, token=evidence_token):
                            raise AssertionError('Unexpected foreign session evidence')
                    except HTTPError as err:
                        assert err.code == 403
                with call(probe['action'], form={'continue': '1'}, browser=browser):
                    raise AssertionError('Expected OAuth redirect after probe')
        except HTTPError as e:
            assert not expect_password_rejection, 'Rejected password unexpectedly redirected'
            assert e.code == 302, f'Unexpected sign-in response {e.code}'
            location = e.headers['Location']
        assert location.startswith(callback + '?'), ('Unexpected login redirect', urlsplit(location).path,
                                                      sorted(parse_qs(urlsplit(location).query)))
        query = parse_qs(urlsplit(location).query)
        if change_password is not None:
            assert query.get('kc_action_status', ['success']) == ['success']
        assert query['state'] == [state]
        form = dict(client_id=client, grant_type='authorization_code', redirect_uri=callback,
                    code=query['code'][0], code_verifier=verifier)
        if client_secret is not None:
            form['client_secret'] = client_secret
        result = decode(call(f'{issuer}/protocol/openid-connect/token', form=form))
        if token_capture is not None:
            token_capture.update(result)
        jwt = result['access_token'].split('.')[1]
        claims = json.loads(base64.urlsafe_b64decode(jwt + '=' * (-len(jwt) % 4)))
        aud = claims['aud']
        assert claims['iss'] == issuer and API in ([aud] if isinstance(aud, str) else aud)
        assert claims['azp'] == client
        assert OTP_AUDIENCE not in ([aud] if isinstance(aud, str) else aud)
        try:
            with call(f'{base}/admin/realms/{REALM}/users', token=result['access_token']):
                raise AssertionError('An application account must not administer Keycloak')
        except HTTPError as err:
            assert err.code in (401, 403), f'Unexpected access rejection: {err.code}'
        roles = claims.get('charkhoone_roles', [])
        assert isinstance(roles, list) and all(isinstance(role, str) for role in roles)
        assert len(roles) == len(set(roles)), 'Duplicate application role claims'
        return claims['sub'], set(roles)

    def register(client, callback, secret, mobile, code_file, forged_password_flag=False, token_capture=None):
        browser = opener()
        verifier = secrets.token_urlsafe(55)
        challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b'=').decode()
        state = secrets.token_urlsafe(18)
        params = dict(client_id=client, response_type='code', scope='openid', state=state,
                      redirect_uri=callback, code_challenge=challenge, code_challenge_method='S256')

        if client == MOBILE:
            params['scope'] = 'openid profile offline_access'

        def action(page):
            match = re.search(r'<form\b[^>]*\baction="([^"]+)"', page)
            assert match, 'Registration form missing'
            url = unescape(match[1])
            assert url.startswith(issuer + '/login-actions/')
            return url

        def finish(page):
            try:
                return call(action(page), form=dict(operation='finish'), browser=browser)
            except HTTPError as err:
                location = err.headers.get('Location', '')
                if err.code != 302 or not location.startswith(issuer + '/login-actions/'):
                    raise
                return call(location, browser=browser)

        try:
            page = call(f'{issuer}/protocol/openid-connect/auth?{urlencode(params)}', browser=browser).read().decode()
            for asset in ('customer.css', 'wordmark.png'):
                match = re.search(r'(?:href|src)="([^"]+/charkhoone-otp/' + re.escape(asset) + r'(?:\?[^"]*)?)"', page)
                assert match, 'Customer design asset missing'
                asset_url = unescape(match[1])
                if asset_url.startswith('/'):
                    asset_url = base + asset_url
                with call(asset_url, browser=browser) as response:
                    body = response.read()
                    assert response.status == 200 and body
                    if asset.endswith('.png'):
                        assert body == (ROOT / 'deploy/keycloak/otp-spi/src/main/resources/theme-resources/resources/charkhoone-otp/wordmark.png').read_bytes()
                    else:
                        assert b'#0d3b36' in body and b'#ff8a00' in body and b'440px' in body
                        assert b'@font-face' in body and b'./Vazirmatn.woff2' in body
                        with call(urljoin(asset_url, 'Vazirmatn.woff2'), browser=browser) as font:
                            assert font.status == 200
                            assert font.read() == (ROOT / 'deploy/keycloak/otp-spi/src/main/resources/theme-resources/resources/charkhoone-otp/Vazirmatn.woff2').read_bytes()
            assert 'lang="fa"' in page and 'ck-card' in page
            page = call(action(page), form=dict(operation='register'), browser=browser).read().decode()
            assert 'registration-mobile' in page
            page = call(action(page), form=dict(operation='identify', mobile=mobile), browser=browser).read().decode()
            assert_auto_send(page, browser)
            assert not code_file.exists(), 'No registration SMS until committed session-bound POST'
            page = call(action(page), form=dict(operation='send'), browser=browser).read().decode()
            assert 'registration-code' in page and code_file.exists()
            assert_auto_send(page, browser, False)
            assert customer_code_message in page
            assert 'setPassword' not in page and 'password-new' not in page
            code = code_file.read_text()
            code_file.unlink()
            assert re.fullmatch(r'[0-9]{6}', code)
            wrong = ('1' if code[0] == '0' else '0') + code[1:]
            page = call(action(page), form=dict(operation='verify', code=wrong), browser=browser).read().decode()
            assert 'کد واردشده معتبر نیست.' in page
            fields = dict(operation='verify', code=code)
            if forged_password_flag:
                fields['setPassword'] = 'true'
            page = call(action(page), form=fields, browser=browser).read().decode()
            assert 'operation' in page and 'finish' in page
            with finish(page) as response:
                raise AssertionError('Registration must redirect directly without a password action')
        except HTTPError as err:
            assert err.code == 302, f'Registration failed with {err.code}'
            location = err.headers['Location']
        assert location.startswith(callback + '?'), (
            'Unexpected registration redirect', urlsplit(location).path,
            sorted(parse_qs(urlsplit(location).query)))
        query = parse_qs(urlsplit(location).query)
        assert query['state'] == [state]
        form = dict(client_id=client, grant_type='authorization_code', redirect_uri=callback,
                    code=query['code'][0], code_verifier=verifier)
        if secret:
            form['client_secret'] = secret
        token_result = decode(call(f'{issuer}/protocol/openid-connect/token', form=form))
        token = token_result['access_token']
        if token_capture is not None:
            token_capture.update(token_result)
        payload = token.split('.')[1]
        claims = json.loads(base64.urlsafe_b64decode(payload + '=' * (-len(payload) % 4)))
        assert claims['iss'] == issuer and claims['azp'] == client
        assert claims.get('charkhoone_roles', []) == []
        return claims['sub']

    settings = dict(os.environ, KC_BOOTSTRAP_ADMIN_USERNAME=admin_name,
                    KC_BOOTSTRAP_ADMIN_PASSWORD=admin_password,
                    CHARKHOONE_OTP_EVIDENCE_REALM=REALM,
                    CHARKHOONE_OTP_EVIDENCE_CLIENT=EVIDENCE_CLIENT,
                    CHARKHOONE_OTP_EVIDENCE_AUDIENCE=EVIDENCE_AUDIENCE,
                    CHARKHOONE_OTP_EVIDENCE_APP_CLIENT=API,
                    CHARKHOONE_OTP_EVIDENCE_ALLOWED_CLIENTS=MOBILE + ',charkhoone-partner-web-rehearsal,' + CUSTOMER_WEB)
    with (work / 'server.log').open('w+') as log:
        proc = subprocess.Popen([str(instance / 'bin/kc.sh'), 'start-dev',
                                 '--import-realm', '--http-port=0', '--http-host=127.0.0.1',
                                 f'--https-port={port}', f'--https-certificate-file={cert}',
                                 f'--https-certificate-key-file={key}', f'--hostname={base}'],
                                env=settings, stdout=log, stderr=subprocess.STDOUT)
        try:
            deadline = time.monotonic() + 120
            while time.monotonic() < deadline:
                if proc.poll() is not None:
                    raise RuntimeError(f'Temporary Keycloak exited: {proc.returncode}')
                try:
                    discovery = decode(call(f'{issuer}/.well-known/openid-configuration'))
                    assert discovery['issuer'] == issuer
                    break
                except (URLError, TimeoutError):
                    time.sleep(1)
            else:
                raise RuntimeError('Temporary Keycloak did not become ready')
            token = decode(call(base + '/realms/master/protocol/openid-connect/token',
                                form=dict(client_id='admin-cli', grant_type='password',
                                          username=admin_name, password=admin_password)))['access_token']
            admin = f'{base}/admin/realms/{REALM}'
            clients = decode(call(f'{admin}/clients?clientId={API}', token=token))
            assert len(clients) == 1
            client_id = clients[0]['id']
            # Create an isolated confidential web client at runtime; no production URL or secret.
            mobile_template = next(c for c in json.loads((imported / realm_json.name).read_text())['clients']
                                   if c['clientId'] == MOBILE)
            web_client = 'charkhoone-partner-web-rehearsal'
            web_callback = base + '/fixture-web-callback'
            web_secret = secrets.token_urlsafe(32)
            web = dict(mobile_template, clientId=web_client, publicClient=False,
                       secret=web_secret, redirectUris=[web_callback], webOrigins=[],
                       protocolMappers=[*mobile_template['protocolMappers'], dict(name='Verified internal staff phone',
                           protocol='openid-connect', protocolMapper='charkhoone-staff-verified-phone',
                           config={'access.token.claim': 'true', 'id.token.claim': 'false'})])
            assert call(f'{admin}/clients', token=token, body=web).status == 201
            # Separate confidential admin client, only in the disposable issuer.
            admin_web_client = 'charkhoone-admin-web'
            admin_web_callback = base + '/fixture-admin-callback'
            admin_web_secret = secrets.token_urlsafe(32)
            admin_web = dict(web, clientId=admin_web_client, secret=admin_web_secret,
                             redirectUris=[admin_web_callback],
                             protocolMappers=[*web['protocolMappers'],
                                 dict(name='Scoped admin ingress role', protocol='openid-connect',
                                      protocolMapper='oidc-usermodel-client-role-mapper',
                                      config={'usermodel.clientRoleMapping.clientId': API,
                                              'claim.name': f'resource_access.{API}.roles',
                                              'jsonType.label': 'String', 'multivalued': 'true',
                                              'access.token.claim': 'true', 'id.token.claim': 'true'})])
            assert call(f'{admin}/clients', token=token, body=admin_web).status == 201
            customer_callback = base + '/fixture-customer-callback'
            customer_secret = secrets.token_urlsafe(32)
            customer = dict(mobile_template, clientId=CUSTOMER_WEB, publicClient=False,
                            secret=customer_secret, redirectUris=[customer_callback], webOrigins=[])
            # Reproduce the observed missing API audience only for the isolated
            # customer web client; mobile and staff keep their original mappers.
            if otp_session_rehearsal:
                customer['protocolMappers'] = [m for m in customer['protocolMappers']
                    if not (m.get('protocolMapper')=='oidc-audience-mapper' and
                            m.get('config',{}).get('included.custom.audience')==API)]
            assert call(f'{admin}/clients', token=token, body=customer).status == 201
            # Disposable dedicated OTP service identity: no browser or password grants,
            # no full scope, no application or admin roles, one explicit audience.
            # Keycloak >= 26.6.2 requires the introspecting client to be in aud.
            # The resource client may introspect but must not issue its own tokens.
            resource_secret = secrets.token_urlsafe(32)
            otp_resource = dict(clientId=OTP_AUDIENCE, protocol='openid-connect', enabled=True,
                                publicClient=False, bearerOnly=False, clientAuthenticatorType='client-secret',
                                secret=resource_secret, standardFlowEnabled=False,
                                directAccessGrantsEnabled=False, implicitFlowEnabled=False,
                                serviceAccountsEnabled=False, fullScopeAllowed=False,
                                defaultClientScopes=[], optionalClientScopes=[])
            assert call(f'{admin}/clients', token=token, body=otp_resource).status == 201
            otp_secret = secrets.token_urlsafe(32)
            otp_service = dict(clientId=OTP_SERVICE, protocol='openid-connect', enabled=True,
                               publicClient=False, bearerOnly=False, clientAuthenticatorType='client-secret',
                               secret=otp_secret, standardFlowEnabled=False,
                               directAccessGrantsEnabled=False, implicitFlowEnabled=False,
                               serviceAccountsEnabled=True, fullScopeAllowed=False,
                               defaultClientScopes=['basic'], optionalClientScopes=[],
                               protocolMappers=[dict(name='OTP bridge dedicated audience',
                                   protocol='openid-connect', protocolMapper='oidc-audience-mapper',
                                   config={'included.custom.audience': OTP_AUDIENCE,
                                           'access.token.claim': 'true', 'id.token.claim': 'false'})])
            assert call(f'{admin}/clients', token=token, body=otp_service).status == 201
            otp_clients = decode(call(f'{admin}/clients?clientId={OTP_SERVICE}', token=token))
            assert len(otp_clients) == 1
            otp_id = otp_clients[0]['id']
            service_user = decode(call(f'{admin}/clients/{otp_id}/service-account-user', token=token))
            # The client-scoped service-account-user endpoint supplies the authoritative
            # account ID. UserRepresentation need not serialize serviceAccountClientId.
            # Bind the actual token sub to this ID and azp to this exact client below.
            assert service_user['enabled'] is True
            assert isinstance(service_user['id'], str) and service_user['id'].strip()
            if 'serviceAccountClientId' in service_user:
                assert service_user['serviceAccountClientId'] == OTP_SERVICE
            endpoint = f'{issuer}/protocol/openid-connect/token'
            service_grant = dict(client_id=OTP_SERVICE, client_secret=otp_secret, grant_type='client_credentials')
            issued = decode(call(endpoint, form=service_grant))
            assert 'refresh_token' not in issued
            access = issued['access_token']
            jwt = access.split('.')[1]
            claims = json.loads(base64.urlsafe_b64decode(jwt + '=' * (-len(jwt) % 4)))
            header = access.split('.')[0]
            header = json.loads(base64.urlsafe_b64decode(header + '=' * (-len(header) % 4)))
            assert header['alg'] == 'RS256'
            assert claims['iss'] == issuer and claims['azp'] == OTP_SERVICE
            assert claims['sub'] == service_user['id'] and claims['typ'] == 'Bearer'
            aud = claims['aud']
            assert ([aud] if isinstance(aud, str) else aud) == [OTP_AUDIENCE]
            assert claims['exp'] > time.time()
            assert not claims.get('charkhoone_roles')
            assert API not in claims.get('resource_access', {})
            assert 'realm-management' not in claims.get('resource_access', {})
            # The issuing client is deliberately absent from aud; introspection must deny it.
            introspection_endpoint = f'{issuer}/protocol/openid-connect/token/introspect'
            denied = decode(call(introspection_endpoint,
                                 form=dict(client_id=OTP_SERVICE, client_secret=otp_secret, token=access)))
            assert denied['active'] is False
            # Only the dedicated resource audience may introspect the actual token.
            introspected = decode(call(introspection_endpoint,
                                       form=dict(client_id=OTP_AUDIENCE, client_secret=resource_secret, token=access)))
            assert introspected['active'] is True and introspected['sub'] == service_user['id']
            try:
                with call(endpoint, form=dict(client_id=OTP_AUDIENCE, client_secret=resource_secret,
                                               grant_type='client_credentials')):
                    raise AssertionError('Introspection-only resource must not issue service tokens')
            except HTTPError as err:
                assert err.code in (400, 401, 403)
            for route in ('users', 'clients', 'roles'):
                try:
                    with call(f'{admin}/{route}', token=access):
                        raise AssertionError('OTP service must not administer Keycloak')
                except HTTPError as err:
                    assert err.code in (401, 403)
            try:
                with call(endpoint, form=dict(service_grant, client_secret=secrets.token_urlsafe(32))):
                    raise AssertionError('Unexpected OTP service token with wrong secret')
            except HTTPError as err:
                assert err.code in (400, 401)
            # Service client is not an end-user sign-in path.
            for field in ('standardFlowEnabled', 'directAccessGrantsEnabled', 'implicitFlowEnabled', 'fullScopeAllowed'):
                assert otp_clients[0][field] is False

            role_root = f'{admin}/clients/{client_id}/roles'
            assert call(role_root, token=token, body={'name':'internal-staff',
                'description':'Disposable scoped ingress role, no admin powers'}).status == 201
            roles = {r['name']: r for r in decode(call(role_root, token=token))}
            assert {'customer', 'platform-admin', 'bank-staff', 'brokerage-staff', 'brokerage-staff-manager', 'organization-staff', 'bank-staff-employee', 'organization-staff-employee'} <= roles.keys()

            def make_user(name, role_names):
                password = secrets.token_urlsafe(25)
                response = call(f'{admin}/users', token=token, body=dict(
                    username=name, enabled=True, firstName='Stage', lastName='Test',
                    email=f'{name}@example.invalid', credentials=[
                        dict(type='password', value=password, temporary=False)]))
                assert response.status == 201
                user_id = response.headers['Location'].rsplit('/', 1)[1]
                mapping = f'{admin}/users/{user_id}/role-mappings/clients/{client_id}'
                if role_names:
                    assert call(mapping, token=token, body=[roles[x] for x in role_names]).status == 204
                return user_id, password, mapping

            user_id, password, mapping = make_user('multi-role', ['platform-admin', 'organization-staff'])
            assert login('multi-role', password) == (user_id, {'platform-admin', 'organization-staff'})
            assert call(mapping, token=token, method='DELETE', body=[roles['organization-staff']]).status == 204
            assert login('multi-role', password) == (user_id, {'platform-admin'})
            plain_id, plain_password, _ = make_user('ordinary', ['customer'])
            assert login('ordinary', plain_password) == (plain_id, {'customer'})
            try:
                with call(endpoint, form=dict(client_id=OTP_SERVICE, client_secret=otp_secret,
                          grant_type='password', username='ordinary', password=plain_password)):
                    raise AssertionError('OTP service must not accept user password grants')
            except HTTPError as err:
                assert err.code in (400, 401, 403)
            print('PASS: real Keycloak isolated OTP service token, exact dedicated audience and subject, no admin access, no password grant')
            manager_id, manager_password, manager_mapping = make_user(
                'brokerage-manager', ['brokerage-staff', 'brokerage-staff-manager'])
            assert login('brokerage-manager', manager_password) == (
                manager_id, {'brokerage-staff', 'brokerage-staff-manager'})
            assert login('brokerage-manager', manager_password, web_client, web_callback, web_secret) == (
                manager_id, {'brokerage-staff', 'brokerage-staff-manager'})
            effective = decode(call(manager_mapping + '/composite', token=token))
            assert any(r['name'] == 'brokerage-staff-manager' and r['clientRole'] is True
                       and r['containerId'] == client_id for r in effective)
            assert call(manager_mapping, token=token, method='DELETE',
                        body=[roles['brokerage-staff-manager']]).status == 204
            assert login('brokerage-manager', manager_password) == (manager_id, {'brokerage-staff'})
            assert login('brokerage-manager', manager_password, web_client, web_callback, web_secret) == (
                manager_id, {'brokerage-staff'})
            effective = decode(call(manager_mapping + '/composite', token=token))
            assert all(r['name'] != 'brokerage-staff-manager' for r in effective)
            if otp_session_rehearsal:
                evidence_secret = secrets.token_urlsafe(32)
                evidence_client = dict(otp_service, clientId=EVIDENCE_CLIENT, secret=evidence_secret,
                    protocolMappers=[dict(name='Session evidence only', protocol='openid-connect',
                        protocolMapper='oidc-audience-mapper', config={'included.custom.audience': EVIDENCE_AUDIENCE,
                        'access.token.claim': 'true', 'id.token.claim': 'false'})])
                assert call(f'{admin}/clients', token=token, body=evidence_client).status == 201
                evidence_token = decode(call(endpoint, form=dict(client_id=EVIDENCE_CLIENT,
                    client_secret=evidence_secret, grant_type='client_credentials')))['access_token']
                # A separate required flow on the disposable clients only. Password
                # verification remains mandatory; the probe cannot replace it.
                alias = 'otp-session-evidence-rehearsal'
                flows = f'{admin}/authentication/flows'
                assert call(flows, token=token, body=dict(alias=alias, providerId='basic-flow',
                            topLevel=True, builtIn=False, description='CI-only session evidence')).status == 201
                flow_id = next(x['id'] for x in decode(call(flows, token=token)) if x['alias'] == alias)
                for provider in ('auth-username-password-form', 'charkhoone-otp-session-rehearsal'):
                    assert call(f'{flows}/{alias}/executions/execution', token=token,
                                body=dict(provider=provider)).status in (201, 204)
                    executions = decode(call(f'{flows}/{alias}/executions', token=token))
                    execution = next(x for x in executions if x.get('providerId') == provider)
                    execution['requirement'] = 'REQUIRED'
                    assert call(f'{flows}/{alias}/executions', method='PUT', token=token, body=execution).status == 204
                for target in (MOBILE, web_client, CUSTOMER_WEB):
                    found = decode(call(f'{admin}/clients?clientId={target}', token=token))
                    assert len(found) == 1
                    config = found[0]
                    config['authenticationFlowBindingOverrides'] = {'browser': flow_id}
                    assert call(f"{admin}/clients/{config['id']}", method='PUT', token=token, body=config).status == 204
                assert login('ordinary', plain_password, evidence_token=evidence_token,
                             wrong_token=access) == (plain_id, {'customer'})
                assert login('ordinary', plain_password, web_client, web_callback, web_secret,
                             evidence_token=evidence_token, wrong_token=access) == (plain_id, {'customer'})
                # The probe writes a non-identifying success marker only after
                # actual root/client/tab/user re-resolution and negative checks.
                log.flush()
                log.seek(0)
                assert log.read().count('CHARKHOONE_OTP_SESSION_REHEARSAL_PASS') >= 2
                print('PASS: real Keycloak SPI active-session binding, mobile and web; wrong tab/client/subject denied')
                # Real independently scoped partner password presentation, without
                # assigning any role via the form or changing the default flow.
                partner_clients = []
                employee_clients = []
                for partner_kind, label, role in [('bank','بانک','bank-staff'),
                        ('organization','سازمان','organization-staff'),
                        ('brokerage','کارگزاری','brokerage-staff-manager')]:
                    pcid = 'charkhoone-' + partner_kind + '-web'
                    pcb = base + '/fixture-' + partner_kind + '-callback'
                    pcs = secrets.token_urlsafe(32)
                    assert call(f'{admin}/clients', token=token, body=dict(web, clientId=pcid,
                        secret=pcs, redirectUris=[pcb], fullScopeAllowed=False)).status == 201
                    cfg = decode(call(f'{admin}/clients?clientId={pcid}', token=token))[0]
                    alias = 'fixture-' + partner_kind + '-password'
                    assert call(flows, token=token, body=dict(alias=alias, providerId='basic-flow',
                        topLevel=True, builtIn=False, description='CI-only partner password')).status == 201
                    partner_flow_id = next(x['id'] for x in decode(call(flows, token=token)) if x['alias'] == alias)
                    provider = 'charkhoone-bank-username-password'
                    assert call(f'{flows}/{alias}/executions/execution', token=token,
                        body=dict(provider=provider)).status in (201, 204)
                    execution = next(x for x in decode(call(f'{flows}/{alias}/executions', token=token)) if x.get('providerId') == provider)
                    execution['requirement'] = 'REQUIRED'
                    assert call(f'{flows}/{alias}/executions', method='PUT', token=token, body=execution).status == 204
                    cfg['authenticationFlowBindingOverrides'] = {'browser': partner_flow_id}
                    assert call(f"{admin}/clients/{cfg['id']}", method='PUT', token=token, body=cfg).status == 204
                    employee_role = {'bank':'bank-staff-employee','organization':'organization-staff-employee','brokerage':'brokerage-staff'}[partner_kind]
                    assert call(f"{admin}/clients/{cfg['id']}/scope-mappings/clients/{client_id}",
                        token=token, body=[roles[role], roles[employee_role]]).status == 204
                    pname = 'fixture-' + partner_kind + '-manager'
                    psid, ppwd, _ = make_user(pname, [role])
                    verifier = secrets.token_urlsafe(55)
                    challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b'=').decode()
                    params = dict(client_id=pcid,response_type='code',scope='openid',
                        state=secrets.token_urlsafe(18),redirect_uri=pcb,code_challenge=challenge,code_challenge_method='S256')
                    with call(f'{issuer}/protocol/openid-connect/auth?{urlencode(params)}', browser=opener()) as response:
                        page = response.read().decode()
                    assert ('ورود به پنل ' + label) in page and 'name="username"' in page and 'name="password"' in page
                    assert 'value="staff-initial-password"' not in page
                    assert login(pname, ppwd, pcid, pcb, pcs) == (psid, {role})
                    assert login('ordinary', plain_password, pcid, pcb, pcs) == (plain_id, set())
                    partner_clients.append((pcid,pcb,label))
                    ename = 'fixture-' + partner_kind + '-employee'
                    esid, epwd, emap = make_user(ename,[employee_role])
                    assert login(ename,epwd,pcid,pcb,pcs) == (esid,{employee_role})
                    employee_clients.append((pcid,pcb,pcs,ename,esid,epwd,emap,employee_role))
                # Real issuer exact client isolation and removal (disposable users only).
                for pcid,pcb,pcs,ename,esid,epwd,emap,employee_role in employee_clients:
                    for other_cid,other_cb,other_secret,*_ in employee_clients:
                        if other_cid != pcid:
                            assert login(ename,epwd,other_cid,other_cb,other_secret) == (esid,set())
                    assert call(emap,token=token,method='DELETE',body=[roles[employee_role]]).status == 204
                    assert login(ename,epwd,pcid,pcb,pcs) == (esid,set())
                print('PASS: real issuer exact bank/organization/brokerage employee roles; cross-client role scope and revoked role denied')
                # Restore isolated exact bank/organization roles for registry-backed mapper evidence below.
                for pcid,pcb,pcs,ename,esid,epwd,emap,employee_role in employee_clients[:2]:
                    assert call(emap,token=token,body=[roles[employee_role]]).status == 204
                print('PASS: three exact partner password forms, scoped role isolation and ordinary account not granted partner role')
            if otp_session_rehearsal:
                # The actual candidate form is the REQUIRED phone-only execution
                # in this disposable flow. Password clients are otherwise unchanged.
                assert observed_roles and roles['customer']['id'] in observed_roles
                second_id, second_password, _ = make_user('ordinary-second', ['customer'])
                alias = 'otp-form-real-bridge-rehearsal'
                assert call(flows, token=token, body=dict(alias=alias, providerId='basic-flow',
                            topLevel=True, builtIn=False, description='CI-only real bridge')).status == 201
                flow_id = next(x['id'] for x in decode(call(flows, token=token)) if x['alias'] == alias)
                for provider in ('charkhoone-otp-login-candidate',):
                    assert call(f'{flows}/{alias}/executions/execution', token=token,
                                body=dict(provider=provider)).status in (201, 204)
                    executions = decode(call(f'{flows}/{alias}/executions', token=token))
                    execution = next(x for x in executions if x.get('providerId') == provider)
                    execution['requirement'] = 'REQUIRED'
                    assert call(f'{flows}/{alias}/executions', method='PUT', token=token, body=execution).status == 204
                for target in (MOBILE, web_client, CUSTOMER_WEB):
                    found = decode(call(f'{admin}/clients?clientId={target}', token=token))
                    assert len(found) == 1
                    config = found[0]
                    config['authenticationFlowBindingOverrides'] = {'browser': flow_id}
                    assert call(f"{admin}/clients/{config['id']}", method='PUT', token=token, body=config).status == 204

                # Reproduce the actual mobile public client's exact offline scope
                # and narrow role mapping. Only the fixture realm/client changes.
                offline_role = decode(call(f'{admin}/roles/offline_access', token=token))
                assert offline_role['name'] == 'offline_access' and not offline_role['clientRole'] and not offline_role['composite']
                mobile_binding = decode(call(f'{admin}/clients?clientId={MOBILE}', token=token))[0]
                mobile_id = mobile_binding['id']
                mobile_binding['fullScopeAllowed'] = False
                assert call(f'{admin}/clients/{mobile_id}', method='PUT', token=token, body=mobile_binding).status == 204
                assert call(f'{admin}/clients/{mobile_id}/scope-mappings/clients/{client_id}', token=token,
                            body=[roles['customer']]).status == 204
                offline_scope = next(x for x in decode(call(f'{admin}/client-scopes', token=token)) if x['name'] == 'offline_access')
                assert call(f'{admin}/clients/{mobile_id}/optional-client-scopes/{offline_scope["id"]}',
                            method='PUT', token=token).status == 204

                # Disposable realm only. Phone-only registration must not require
                # unverified names or email through Keycloak's profile action.
                profile = decode(call(f'{admin}/users/profile', token=token))
                for attribute in profile['attributes']:
                    if attribute['name'] in ('email', 'firstName', 'lastName'):
                        attribute.pop('required', None)
                assert call(f'{admin}/users/profile', method='PUT', token=token, body=profile).status == 200

                # Dedicated management client, ONLY in the disposable realm.
                # Never reuse the narrowly scoped OTP or evidence service token.
                activation_client = 'fixture-central-account-admin'
                activation_secret = secrets.token_urlsafe(32)
                assert call(f'{admin}/clients', token=token, body=dict(clientId=activation_client,
                    protocol='openid-connect', enabled=True, publicClient=False,
                    secret=activation_secret, serviceAccountsEnabled=True, standardFlowEnabled=False,
                    directAccessGrantsEnabled=False, implicitFlowEnabled=False, fullScopeAllowed=True)).status == 201
                activation_id = decode(call(f'{admin}/clients?clientId={activation_client}', token=token))[0]['id']
                activation_user = decode(call(f'{admin}/clients/{activation_id}/service-account-user', token=token))['id']
                management_id = decode(call(f'{admin}/clients?clientId=realm-management', token=token))[0]['id']
                management_role = decode(call(f'{admin}/clients/{management_id}/roles/manage-users', token=token))
                assert call(f'{admin}/users/{activation_user}/role-mappings/clients/{management_id}',
                            token=token, body=[management_role]).status == 204

                # Disabled, credential-free account for the staff proof flow.
                staff_response = call(f'{admin}/users', token=token,
                    body=dict(username='staff-initial-fixture', enabled=False))
                assert staff_response.status == 201
                staff_id = staff_response.headers['Location'].rsplit('/', 1)[1]
                partner_subject, partner_password, partner_mapping = make_user('partner-manager-fixture', ['bank-staff'])
                broker_role_subject, _, broker_role_mapping = make_user('brokerage-role-evidence-fixture', ['brokerage-staff-manager'])
                staff_role_ids = ','.join(sorted(observed_roles - {roles['customer']['id']}))

                # Restart only this temporary issuer with the observed exact
                # ordinary-role IDs and isolated TLS trust, never relax TLS.
                proc.terminate()
                proc.wait(timeout=30)
                trust = work / 'java-trust.p12'
                subprocess.run(['keytool', '-importcert', '-noprompt', '-alias', 'rehearsal',
                                '-file', str(cert), '-keystore', str(trust), '-storetype', 'PKCS12',
                                '-storepass', 'fixture-trust-only'], check=True,
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                with socket.socket() as sock:
                    sock.bind(('127.0.0.1', 0))
                    bridge_port = sock.getsockname()[1]
                bridge_origin = f'https://localhost:{bridge_port}'
                role_ids = ','.join(sorted(observed_roles | {offline_role['id']}))
                settings.update(CHARKHOONE_OTP_LOGIN_ENABLED='true',
                                CHARKHOONE_NATIVE_OTP_ENABLED='true',
                                CHARKHOONE_PASSWORD_REVOKE_OTHER_SESSIONS='true',
                                CHARKHOONE_PASSWORD_POLICY_REALM=REALM,
                                CHARKHOONE_OTP_PHONE_LOGIN_ENABLED='true',
                                CHARKHOONE_OTP_REGISTRATION_ENABLED='true',
                                CHARKHOONE_OTP_PASSWORD_RECOVERY_ENABLED='true',
                                CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_ENABLED='true',
                                CHARKHOONE_OTP_STAFF_PHONE_CLAIMS_ENABLED='true',
                                CHARKHOONE_OTP_INTERNAL_STAFF_ROLE_PHONE_CLAIMS_ENABLED='true',
                                CHARKHOONE_OTP_INTERNAL_STAFF_ROLE_UUID=roles['internal-staff']['id'],
                                CHARKHOONE_OTP_INTERNAL_STAFF_ROLE_CLIENT_UUID=client_id,
                                CHARKHOONE_OTP_PARTNER_PHONE_CLAIMS_ENABLED='true',
                                CHARKHOONE_OTP_BANK_EMPLOYEE_PHONE_CLAIMS_ENABLED='true',
                                CHARKHOONE_OTP_ORGANIZATION_EMPLOYEE_PHONE_CLAIMS_ENABLED='true',
                                CHARKHOONE_OTP_STAFF_LOGIN_ENABLED='true',
                                CHARKHOONE_OTP_STAFF_RECOVERY_ENABLED='true',
                                CHARKHOONE_STAFF_ACTIVATION_ENABLED='true',
                                CHARKHOONE_OTP_BROKERAGE_ROLE_EVIDENCE_ENABLED='true',
                                CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_CLIENTS=web_client + "," + admin_web_client + "," + ",".join(p[0] for p in partner_clients),
                                CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_ROLE_IDS=staff_role_ids,
                                CHARKHOONE_OTP_LOGIN_ISSUER=issuer,
                                CHARKHOONE_OTP_LOGIN_BRIDGE=bridge_origin + '/internal/identity/otp/',
                                CHARKHOONE_OTP_LOGIN_SERVICE_CLIENT=OTP_SERVICE,
                                CHARKHOONE_OTP_LOGIN_SERVICE_SECRET=otp_secret,
                                CHARKHOONE_OTP_LOGIN_ALLOWED_CLIENTS=MOBILE + ',' + web_client + ',' + admin_web_client + ',' + CUSTOMER_WEB,
                                CHARKHOONE_OTP_LOGIN_ALLOWED_ROLE_IDS=role_ids,
                                CHARKHOONE_OTP_CUSTOMER_OFFLINE_ROLE_ID=offline_role['id'],
                                JAVA_OPTS_APPEND=f'-Djavax.net.ssl.trustStore={trust} -Djavax.net.ssl.trustStorePassword=fixture-trust-only')
                log.seek(0, os.SEEK_END)
                proc = subprocess.Popen([str(instance / 'bin/kc.sh'), 'start-dev',
                                         '--http-port=0', '--http-host=127.0.0.1',
                                         f'--https-port={port}', f'--https-certificate-file={cert}',
                                         f'--https-certificate-key-file={key}', f'--hostname={base}'],
                                        env=settings, stdout=log, stderr=subprocess.STDOUT)
                deadline = time.monotonic() + 120
                while time.monotonic() < deadline:
                    assert proc.poll() is None, 'Temporary issuer restart failed'
                    try:
                        assert decode(call(f'{issuer}/.well-known/openid-configuration'))['issuer'] == issuer
                        break
                    except (URLError, TimeoutError):
                        time.sleep(1)
                else:
                    raise RuntimeError('Temporary issuer restart timed out')

                ready, stop, code_file = work / 'bridge-ready', work / 'bridge-stop', work / 'fixture-code'
                age = work / 'fixture-age'
                bridge_env = dict(os.environ, SSL_CERT_FILE=str(cert),
                    CHARKHOONE_OTP_REHEARSAL='true', OTP_FIXTURE_AUTHORITY=issuer,
                    OTP_FIXTURE_PORT=str(bridge_port), OTP_FIXTURE_CERT=str(cert), OTP_FIXTURE_KEY=str(key),
                    OTP_FIXTURE_READY=str(ready), OTP_FIXTURE_STOP=str(stop), OTP_FIXTURE_CODE=str(code_file),
                    OTP_FIXTURE_AGE=str(age),
                    OTP_FIXTURE_SERVICE=OTP_SERVICE, OTP_FIXTURE_SERVICE_SUB=service_user['id'],
                    OTP_FIXTURE_AUDIENCE=OTP_AUDIENCE, OTP_FIXTURE_EVIDENCE_CLIENT=EVIDENCE_CLIENT,
                    OTP_FIXTURE_EVIDENCE_SECRET=evidence_secret, OTP_FIXTURE_CUSTOMER_ROLE=roles['customer']['id'],
                    OTP_FIXTURE_ROLES=role_ids, OTP_FIXTURE_REALM=REALM,
                    OTP_FIXTURE_CUSTOMER_OFFLINE_ROLE=offline_role['id'],
                    OTP_FIXTURE_CLIENTS=MOBILE + ',' + web_client + ',' + admin_web_client + ',' + CUSTOMER_WEB,
                    OTP_FIXTURE_SUBJECTS=plain_id + ',' + second_id,
                    OTP_FIXTURE_STAFF_SUBJECT=staff_id, OTP_FIXTURE_PARTNER_SUBJECT=partner_subject, OTP_FIXTURE_STAFF_CLIENT=web_client,
                    OTP_FIXTURE_INTERNAL_ROLE_CLIENT=admin_web_client,
                    OTP_FIXTURE_STAFF_ROLES=staff_role_ids,
                    OTP_FIXTURE_EMPLOYEE_SUBJECTS=','.join(x[4] for x in employee_clients[:2]),
                    OTP_FIXTURE_EMPLOYEE_REVOKE=str(work / 'fixture-employee-revoke'),
                    OTP_FIXTURE_ACTIVATION_CLIENT=activation_client, OTP_FIXTURE_ACTIVATION_SECRET=activation_secret,
                    OTP_FIXTURE_ACTIVATE=str(work / 'fixture-activate'),
                    OTP_FIXTURE_PERMISSION_TOKEN=str(work / 'fixture-permission-token'),
                    OTP_FIXTURE_CUSTOMER_TOKENS=str(work / 'fixture-customer-tokens'))
                bridge_log = (work / 'bridge.log').open('w+')
                bridge_proc = subprocess.Popen(['dotnet', 'test',
                    str(ROOT / 'tests/Charkhoone.Api.IntegrationTests/Charkhoone.Api.IntegrationTests.csproj'),
                    '--configuration', 'Release', '--no-build',
                    '--filter', 'FullyQualifiedName~OtpCrossProcessRehearsalTests'],
                    env=bridge_env, stdout=bridge_log, stderr=subprocess.STDOUT)
                deadline = time.monotonic() + 120
                while not ready.exists() and time.monotonic() < deadline:
                    assert bridge_proc.poll() is None, 'Real bridge test host exited before readiness'
                    time.sleep(0.5)
                assert ready.exists(), 'Real bridge test host not ready'

                # The new lookup is service-only and scoped to the exact realm/client.
                lookup_url = bridge_origin + '/internal/identity/otp/identify'
                lookup = dict(realm=REALM, clientId=MOBILE, mobile='09120000000')
                lookup_token = decode(call(endpoint, form=service_grant))['access_token']
                fresh_evidence_token = decode(call(endpoint, form=dict(client_id=EVIDENCE_CLIENT,
                    client_secret=evidence_secret, grant_type='client_credentials')))['access_token']
                fresh_admin_token = decode(call(base + '/realms/master/protocol/openid-connect/token',
                    form=dict(client_id='admin-cli', grant_type='password',
                              username=admin_name, password=admin_password)))['access_token']
                for bad_token in (None, fresh_admin_token, fresh_evidence_token):
                    try:
                        with call(lookup_url, body=lookup, token=bad_token):
                            raise AssertionError('Unauthorized mobile lookup')
                    except HTTPError as err:
                        assert err.code in (401, 403)
                for invalid in (dict(lookup, realm='foreign'), dict(lookup, clientId='foreign'),
                                dict(lookup, mobile='invalid')):
                    try:
                        with call(lookup_url, body=invalid, token=lookup_token):
                            raise AssertionError('Invalid mobile lookup accepted')
                    except HTTPError as err:
                        assert err.code == 403
                assert decode(call(lookup_url, body=lookup, token=lookup_token)) == {'subject': plain_id}
                assert decode(call(lookup_url, body=dict(lookup, mobile='09120000009'),
                                   token=lookup_token)) == {'subject': None}
                # Staff proof is a distinct web-only, non-authenticating flow.
                def staff_form(page):
                    match = re.search(r'<form\b[^>]*\baction="([^"]+)"', page)
                    assert match
                    action = unescape(match[1])
                    assert action.startswith(issuer + '/login-actions/')
                    return action

                def staff_start(client=web_client, callback=web_callback):
                    browser = opener()
                    verifier = secrets.token_urlsafe(55)
                    pkce = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b'=').decode()
                    params = dict(client_id=client, response_type='code', scope='openid',
                        state=secrets.token_urlsafe(18), redirect_uri=callback,
                        code_challenge=pkce, code_challenge_method='S256')
                    with call(f'{issuer}/protocol/openid-connect/auth?{urlencode(params)}', browser=browser) as r:
                        return browser, r.read().decode()

                _, mobile_page = staff_start(MOBILE, CALLBACK)
                assert 'value="staff-initial-password"' not in mobile_page
                # Show exact institution setup pages without identifying a user
                # or sending any code; real proof is covered by admission tests.
                for pcid, pcb, label in partner_clients:
                    browser, page = staff_start(pcid, pcb)
                    assert ('ورود به پنل ' + label) in page and 'value="staff-initial-password"' in page
                    setup_actions = re.findall(r'<form\b[^>]*\baction="([^"]+)"', page)
                    assert len(setup_actions) == 2
                    with call(unescape(setup_actions[1]), form=dict(operation='staff-initial-password'), browser=browser) as r:
                        setup_page = r.read().decode()
                    assert ('پنل ' + label) in setup_page and 'staff-username' in setup_page and 'staff-mobile' in setup_page
                    assert not code_file.exists()


                def staff_code_page(username, mobile):
                    browser, page = staff_start()
                    assert 'value="staff-initial-password"' in page
                    with call(staff_form(page), form=dict(operation='staff-initial-password'), browser=browser) as r:
                        page = r.read().decode()
                    assert 'staff-username' in page and 'staff-mobile' in page
                    with call(staff_form(page), form=dict(operation='identify', username=username, mobile=mobile), browser=browser) as r:
                        page = r.read().decode()
                    assert 'ارسال کد تأیید شماره' in page and not code_file.exists()
                    with call(staff_form(page), form=dict(operation='send'), browser=browser) as r:
                        page = r.read().decode()
                    assert 'staff-code' in page
                    return browser, page

                for name, mobile in (('missing-staff', '09120000004'), ('staff-initial-fixture', '09120000005'),
                                     ('ordinary', '09120000000')):
                    browser, page = staff_code_page(name, mobile)
                    assert not code_file.exists()
                    with call(staff_form(page), form=dict(operation='verify', code='123456'), browser=browser) as r:
                        page = r.read().decode()
                    assert 'staff-code' in page and 'staff-proof-verified' not in page
                browser, page = staff_code_page('staff-initial-fixture', '۰۹۱۲۰۰۰۰۰۰۴')
                assert code_file.exists()
                code = code_file.read_text()
                code_file.unlink()
                wrong = ('1' if code[0] == '0' else '0') + code[1:]
                with call(staff_form(page), form=dict(operation='verify', code=wrong), browser=browser) as r:
                    page = r.read().decode()
                assert 'staff-code' in page and 'staff-proof-verified' not in page
                with call(staff_form(page), form=dict(operation='verify', code=code), browser=browser) as r:
                    page = r.read().decode()
                assert 'staff-proof-verified' in page and 'password-new' in page
                account = decode(call(f'{admin}/users/{staff_id}', token=fresh_admin_token))
                assert account['enabled'] is False
                assert decode(call(f'{admin}/users/{staff_id}/credentials', token=fresh_admin_token)) == []
                staff_password = secrets.token_urlsafe(28) + 'Aa1!'
                with call(staff_form(page), form={'operation': 'set-password', 'password-new': staff_password,
                          'password-confirm': staff_password + 'x'}, browser=browser) as r:
                    page = r.read().decode()
                assert 'staff-proof-verified' in page
                assert decode(call(f'{admin}/users/{staff_id}/credentials', token=fresh_admin_token)) == []
                with call(staff_form(page), form={'operation': 'set-password', 'password-new': staff_password,
                          'password-confirm': staff_password}, browser=browser) as r:
                    page = r.read().decode()
                assert 'value="finish-password"' in page and 'staff-password-confirmed' not in page
                with call(staff_form(page), form=dict(operation='finish-password'), browser=browser) as r:
                    page = r.read().decode()
                assert 'staff-password-confirmed' in page and 'name="password-new"' not in page
                account = decode(call(f'{admin}/users/{staff_id}', token=fresh_admin_token))
                assert account['enabled'] is False
                credentials = decode(call(f'{admin}/users/{staff_id}/credentials', token=fresh_admin_token))
                assert len(credentials) == 1 and credentials[0]['type'] == 'password'
                assert decode(call(f'{admin}/users/{staff_id}/sessions', token=fresh_admin_token)) == []
                assert decode(call(lookup_url, body=dict(lookup, mobile='09120000004'), token=lookup_token)) == {'subject': None}
                # Read-only independent preflight for the admin activation path.
                activation_evidence = issuer + '/charkhoone-otp-evidence/staff-activation'
                activation_request = dict(realm=REALM, subject=staff_id)
                evidence_token_now = decode(call(endpoint, form=dict(client_id=EVIDENCE_CLIENT,
                    client_secret=evidence_secret, grant_type='client_credentials')))['access_token']
                for bad_token in (None, lookup_token):
                    try:
                        with call(activation_evidence, body=activation_request, token=bad_token):
                            raise AssertionError('Unauthorized staff activation evidence')
                    except HTTPError as err:
                        assert err.code in (401, 403)
                for invalid in (dict(activation_request, realm='foreign'), dict(activation_request, subject=plain_id),
                                dict(activation_request, subject=str(uuid.uuid4()))):
                    try:
                        with call(activation_evidence, body=invalid, token=evidence_token_now):
                            raise AssertionError('Invalid staff activation evidence')
                    except HTTPError as err:
                        assert err.code == 403
                brokerage_role_evidence = issuer + '/charkhoone-otp-evidence/brokerage-manager-role'
                brokerage_request = dict(realm=REALM, subject=broker_role_subject)
                for bad_token in (None, lookup_token):
                    try:
                        with call(brokerage_role_evidence, body=brokerage_request, token=bad_token):
                            raise AssertionError('Unauthorized brokerage role evidence')
                    except HTTPError as err:
                        assert err.code in (401, 403)
                for invalid in (dict(brokerage_request, realm='foreign'), dict(brokerage_request, subject=plain_id),
                                dict(brokerage_request, subject=staff_id), dict(brokerage_request, subject=str(uuid.uuid4()))):
                    try:
                        with call(brokerage_role_evidence, body=invalid, token=evidence_token_now):
                            raise AssertionError('Invalid brokerage manager role evidence')
                    except HTTPError as err:
                        assert err.code == 403
                assert decode(call(brokerage_role_evidence, body=brokerage_request, token=evidence_token_now)) == dict(
                    realm=REALM, subject=broker_role_subject, roleState='assigned')
                assert call(broker_role_mapping, token=fresh_admin_token, method='DELETE',
                            body=[roles['brokerage-staff-manager']]).status == 204
                assert decode(call(brokerage_role_evidence, body=brokerage_request, token=evidence_token_now)) == dict(
                    realm=REALM, subject=broker_role_subject, roleState='not_assigned')
                activation_proof = decode(call(activation_evidence, body=activation_request, token=evidence_token_now))
                assert activation_proof['realm'] == REALM and activation_proof['subject'] == staff_id
                assert activation_proof['username'] == 'staff-initial-fixture' and activation_proof['disabled'] is True
                assert set(activation_proof['roleIds']) <= set(staff_role_ids.split(','))
                assert decode(call(f'{admin}/users/{staff_id}', token=fresh_admin_token))['enabled'] is False
                print('PASS: staff phone proof and private Keycloak credential, no login session or account enablement')
                phone_claim_url = bridge_origin + '/internal/identity/otp/staff-phone-claim'
                claim_request = dict(realm=REALM, clientId=web_client, subject=staff_id)
                assert decode(call(phone_claim_url, body=claim_request, token=lookup_token)) == dict(subject=staff_id, mobile=None)
                for bad_token in (None, evidence_token_now, fresh_admin_token):
                    try:
                        with call(phone_claim_url, body=claim_request, token=bad_token):
                            raise AssertionError('Unauthorized phone claim read')
                    except HTTPError as err:
                        assert err.code in (401, 403)
                for bad in (dict(claim_request, clientId=MOBILE), dict(claim_request, realm='foreign')):
                    try:
                        with call(phone_claim_url, body=bad, token=lookup_token):
                            raise AssertionError('Foreign phone claim read')
                    except HTTPError as err:
                        assert err.code == 403
                staff_lookup = bridge_origin + '/internal/identity/otp/staff-identify'
                staff_lookup_body = dict(realm=REALM, clientId=web_client, mobile='09120000004')
                assert decode(call(staff_lookup, body=staff_lookup_body, token=lookup_token)) == {'subject': None}
                (work / 'fixture-activate').touch()
                deadline = time.monotonic() + 40
                while not (work / 'fixture-activate.done').exists() and time.monotonic() < deadline:
                    assert bridge_proc.poll() is None, 'Central activation rehearsal failed'
                    time.sleep(0.2)
                assert (work / 'fixture-activate.done').exists()
                activated_account = decode(call(f'{admin}/users/{staff_id}', token=fresh_admin_token))
                assert activated_account['enabled'] is True and activated_account['username'] == 'staff-initial-fixture'
                assert decode(call(staff_lookup, body=staff_lookup_body, token=lookup_token)) == {'subject': staff_id}
                try:
                    with call(staff_lookup, body=dict(staff_lookup_body, clientId=MOBILE), token=lookup_token):
                        raise AssertionError('Staff lookup accepted mobile client')
                except HTTPError as err:
                    assert err.code == 403
                assert decode(call(phone_claim_url, body=claim_request, token=lookup_token)) == dict(subject=staff_id, mobile='09120000004')
                assert decode(call(phone_claim_url, body=dict(claim_request, subject=plain_id), token=lookup_token)) == dict(subject=plain_id, mobile=None)
                assert decode(call(f'{admin}/users/{staff_id}/credentials', token=fresh_admin_token))[0]['id'] == credentials[0]['id']
                assert decode(call(f'{admin}/users/{staff_id}/sessions', token=fresh_admin_token)) == []
                assert decode(call(lookup_url, body=dict(lookup, mobile='09120000004'), token=lookup_token)) == {'subject': None}
                print('PASS: real central activation and separate scoped identity binding')
                assert login(None, None, otp_code_file=code_file, mobile='09120000000') == (plain_id, {'customer'})
                assert login(None, None, web_client, web_callback, web_secret,
                             otp_code_file=code_file, mobile='۰۹۱۲۰۰۰۰۰۰۱') == (second_id, {'customer'})

                # A non-browser HTTP client drives the same required OTP
                # execution through opaque, single-use native capabilities.
                # It does not keep cookies, follow redirects, parse HTML or see
                # issuer evidence. The same token endpoint verifies PKCE.
                native_url = f'{issuer}/charkhoone-native-otp/authorization-challenge'
                def native_auth(mobile, registration, capture):
                    transport = build_opener(ProxyHandler({}), HTTPSHandler(context=tls), NoRedirect())
                    verifier = secrets.token_urlsafe(55)
                    pkce = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b'=').decode()
                    state = secrets.token_urlsafe(32)
                    start = dict(client_id=MOBILE, response_type='code', scope='openid profile offline_access',
                        state=state, redirect_uri=CALLBACK, code_challenge=pkce, code_challenge_method='S256', prompt='login')
                    def post(params):
                        with call(native_url, form=params, browser=transport) as response:
                            assert response.status == 200 and 'no-store' in response.headers['Cache-Control']
                            return decode(response)
                    def deny(params):
                        try:
                            post(params)
                            raise AssertionError('Native invalid request accepted')
                        except HTTPError as err:
                            assert err.code in (400,403,404)
                    deny(dict(start, client_id=CUSTOMER_WEB))
                    deny(dict(start, code_challenge_method='plain'))
                    deny(dict(start, redirect_uri='https://invalid.example/callback'))
                    initial = post(start)
                    assert initial['step'] == 'phone' and set(initial) == {'auth_session','step','message'}
                    previous = initial
                    if registration:
                        previous = post(dict(auth_session=initial['auth_session'], operation='register'))
                        assert previous['step'] == 'registration-phone'
                        deny(dict(auth_session=initial['auth_session'], operation='register'))
                    identified = post(dict(auth_session=previous['auth_session'], operation='identify', mobile=mobile))
                    assert identified['step'] == ('registration-start' if registration else 'start')
                    deny(dict(auth_session=previous['auth_session'], operation='identify', mobile=mobile))
                    assert not code_file.exists()
                    got = post(dict(auth_session=identified['auth_session'], operation='send'))
                    assert got['step'] == ('registration-code' if registration else 'code')
                    assert code_file.exists()
                    code = code_file.read_text(); code_file.unlink()
                    assert re.fullmatch(r'[0-9]{6}', code)
                    deny(dict(auth_session=identified['auth_session'], operation='send'))
                    # Preserve the prior persisted-state proof, not a weaker
                    # success-only exercise. Native transport also proves the
                    # immediate resend budget and records a wrong attempt.
                    if not registration:
                        got = post(dict(auth_session=got['auth_session'], operation='resend'))
                        assert got['step'] == 'code' and not code_file.exists()
                    wrong = ('1' if code[0] == '0' else '0') + code[1:]
                    incorrect = post(dict(auth_session=got['auth_session'], operation='verify', code=wrong))
                    assert incorrect['step'] == ('registration-code' if registration else 'code')
                    assert 'کد واردشده معتبر نیست.' in incorrect['message']
                    deny(dict(auth_session=got['auth_session'], operation='verify', code=wrong))
                    done = post(dict(auth_session=incorrect['auth_session'], operation='verify', code=code))
                    deny(dict(auth_session=incorrect['auth_session'], operation='verify', code=code))
                    if registration:
                        assert done['step'] == 'registration-created'
                        created = done
                        done = post(dict(auth_session=created['auth_session'], operation='finish'))
                        deny(dict(auth_session=created['auth_session'], operation='finish'))
                    assert set(done) == {'code','state'} and done['state'] == state
                    grant = dict(client_id=MOBILE, grant_type='authorization_code', code=done['code'],
                                 redirect_uri=CALLBACK, code_verifier=verifier)
                    capture.update(decode(call(endpoint, form=grant, browser=transport)))
                    segment = capture['access_token'].split('.')[1]
                    claims = json.loads(base64.urlsafe_b64decode(segment+'='*(-len(segment)%4)))
                    assert API in ([claims['aud']] if isinstance(claims['aud'],str) else claims['aud'])
                    assert not claims.get('charkhoone_roles', [])
                    return claims['sub']

                new_mobile_session, new_web_session = {}, {}
                new_mobile = native_auth('۰۹۱۲۰۰۰۰۰۰۲', True, new_mobile_session)
                print('PASS: native registration uses existing OTP bridge and PKCE without browser or cookie')
                new_web = register(CUSTOMER_WEB, customer_callback, customer_secret, '09120000003', code_file, True, new_web_session)
                assert new_mobile != new_web and new_mobile not in (plain_id, second_id)
                # Genuine issuer token after successful OTP/PKCE, but exactly the
                # production failure: its API audience is absent. Add the scoped
                # direct mapper and obtain a newly issued token via refresh.
                def claims_of(token):
                    segment=token.split('.')[1]
                    return json.loads(base64.urlsafe_b64decode(segment+'='*(-len(segment)%4)))
                def audiences_of(token):
                    aud=claims_of(token).get('aud',[])
                    return [aud] if isinstance(aud,str) else aud
                def direct_realm_roles(subject):
                    return {x['id'] for x in decode(call(f'{admin}/users/{subject}/role-mappings/realm', token=fresh_admin_token))}
                assert direct_realm_roles(new_mobile) == {offline_role['id']}
                assert direct_realm_roles(new_web) == set(), 'Web registration must not grant the mobile permission'
                # Exact production scope, roleless verified account, refresh and
                # explicit revocation; no password or customer/admin role granted.
                assert claims_of(new_mobile_session['access_token']).get('charkhoone_roles', []) == []
                assert claims_of(new_mobile_session['refresh_token']).get('typ') == 'Offline'
                offline_refresh = decode(call(endpoint, form=dict(client_id=MOBILE, grant_type='refresh_token',
                    refresh_token=new_mobile_session['refresh_token'])))
                assert claims_of(offline_refresh['access_token'])['sub'] == new_mobile
                assert claims_of(offline_refresh['refresh_token']).get('typ') == 'Offline'
                assert call(f'{issuer}/protocol/openid-connect/revoke', form=dict(client_id=MOBILE,
                    token=offline_refresh['refresh_token'], token_type_hint='refresh_token')).status == 200
                try:
                    with call(endpoint, form=dict(client_id=MOBILE, grant_type='refresh_token',
                              refresh_token=offline_refresh['refresh_token'])):
                        raise AssertionError('Revoked offline refresh token remained valid')
                except HTTPError as err:
                    assert err.code == 400 and decode(err).get('error') == 'invalid_grant'
                print('PASS: roleless mobile registration receives reviewed offline permission, refresh succeeds then revocation rejects')
                missing_audience_token=new_web_session['access_token']
                assert API not in audiences_of(missing_audience_token) and claims_of(missing_audience_token)['sub']==new_web
                web_id=decode(call(f'{admin}/clients?clientId={CUSTOMER_WEB}',token=fresh_admin_token))[0]['id']
                mapper=dict(name='charkhoone-api customer web access-token audience',
                    protocol='openid-connect',protocolMapper='oidc-audience-mapper',consentRequired=False,
                    config={'included.custom.audience':API,'access.token.claim':'true','id.token.claim':'false','lightweight.claim':'true'})
                assert call(f'{admin}/clients/{web_id}/protocol-mappers/models',token=fresh_admin_token,body=mapper).status==201
                new_web_session=decode(call(endpoint,form=dict(client_id=CUSTOMER_WEB,client_secret=customer_secret,
                    grant_type='refresh_token',refresh_token=new_web_session['refresh_token'])))
                assert API in audiences_of(new_web_session['access_token'])
                assert OTP_AUDIENCE not in audiences_of(new_web_session['access_token'])
                assert claims_of(new_web_session['access_token'])['sub']==new_web
                print('PASS: isolated OTP-authenticated web token reproduced missing API audience; scoped mapper restores newly issued token')

                for mobile, subject in (('09120000002', new_mobile), ('09120000003', new_web)):
                    assert decode(call(lookup_url, body=dict(lookup, mobile=mobile),
                                       token=lookup_token)) == {'subject': subject}
                    account = decode(call(f'{admin}/users/{subject}', token=fresh_admin_token))
                    assert account['enabled'] and account['username'] == mobile
                    credentials = decode(call(f'{admin}/users/{subject}/credentials', token=fresh_admin_token))
                    assert not any(c['type'] == 'password' for c in credentials)
                    assert not account.get('requiredActions')
                # Reproduce the exact roleless, bound, enabled legacy customer
                # with UPDATE_PASSWORD reported on production. Only the disposable realm.
                legacy_password = secrets.token_urlsafe(24)
                assert call(f'{admin}/users/{new_web}/reset-password', method='PUT', token=fresh_admin_token,
                            body=dict(type='password', value=legacy_password, temporary=True)).status == 204
                legacy = decode(call(f'{admin}/users/{new_web}', token=fresh_admin_token))
                assert legacy.get('requiredActions') == ['UPDATE_PASSWORD']
                assert any(c['type'] == 'password' for c in decode(call(
                    f'{admin}/users/{new_web}/credentials', token=fresh_admin_token)))
                age.touch()
                deadline = time.monotonic() + 15
                while not Path(str(age) + '.done').exists() and time.monotonic() < deadline:
                    time.sleep(0.2)
                assert Path(str(age) + '.done').exists()
                cross_mobile, cross_web = {}, {}
                assert login(None, None, CUSTOMER_WEB, customer_callback, customer_secret,
                             otp_code_file=code_file, mobile='09120000002', token_capture=cross_mobile) == (new_mobile, set())
                assert login(None, None, otp_code_file=code_file, mobile='09120000003', token_capture=cross_web) == (new_web, set())
                assert direct_realm_roles(new_web) == {offline_role['id']}
                assert claims_of(cross_web['refresh_token']).get('typ') == 'Offline'
                # A subsequent login still requires provisioning and bound
                # mobile even though the only effective role is offline_access.
                repeat_age = Path(str(age) + '.repeat')
                repeat_age.touch()
                deadline = time.monotonic() + 15
                while not Path(str(repeat_age) + '.done').exists() and time.monotonic() < deadline:
                    time.sleep(0.2)
                assert Path(str(repeat_age) + '.done').exists()
                mobile_repeat = {}
                assert native_auth('09120000002', False, mobile_repeat) == new_mobile
                print('PASS: native repeat login stable subject, denied capability replay')
                assert claims_of(mobile_repeat['refresh_token']).get('typ') == 'Offline'
                assert direct_realm_roles(new_mobile) == {offline_role['id']}
                print('PASS: verified roleless-with-offline account re-enters both web and mobile without acquiring application role')
                token_path = work / 'fixture-customer-tokens'
                pending_path = work / 'fixture-customer-tokens.pending'
                pending_path.write_text(json.dumps([new_mobile_session['access_token'], new_web_session['access_token'],
                                                    cross_mobile['access_token'], cross_web['access_token'],missing_audience_token]))
                pending_path.chmod(0o600)
                pending_path.rename(token_path)
                deadline = time.monotonic() + 30
                while not Path(str(token_path) + '.done').exists() and time.monotonic() < deadline:
                    assert bridge_proc.poll() is None, 'Customer panel bearer rehearsal failed'
                    time.sleep(0.2)
                assert Path(str(token_path) + '.done').exists()
                print('PASS: real signed customer web/mobile tokens activate and read same isolated customer panel account')
                assert not decode(call(f'{admin}/users/{new_web}', token=fresh_admin_token)).get('requiredActions')
                assert not any(c['type'] == 'password' for c in decode(call(
                    f'{admin}/users/{new_web}/credentials', token=fresh_admin_token)))
                assert decode(call(lookup_url, body=dict(lookup, mobile='09120000003'),
                                   token=lookup_token)) == {'subject': new_web}
                print('PASS: roleless bound legacy UPDATE_PASSWORD customer signs in with OTP and obsolete password is removed')
                print('PASS: passwordless mobile and web registration, forged flag ignored, cross-client OTP sign-in and stable subject')
                # Dedicated customer clients use the OTP-only flow, not password or direct grants.
                for client, callback, secret in ((MOBILE, CALLBACK, None),
                                                  (CUSTOMER_WEB, customer_callback, customer_secret)):
                    client_config = decode(call(f'{admin}/clients?clientId={client}', token=fresh_admin_token))[0]
                    assert not client_config['directAccessGrantsEnabled'] and not client_config['implicitFlowEnabled']
                    assert client_config['authenticationFlowBindingOverrides']['browser'] == flow_id
                    browser = opener()
                    verifier = secrets.token_urlsafe(55)
                    pkce = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b'=').decode()
                    customer_params = dict(client_id=client, response_type='code', scope='openid',
                        state=secrets.token_urlsafe(18), redirect_uri=callback,
                        code_challenge=pkce, code_challenge_method='S256')
                    page = call(f'{issuer}/protocol/openid-connect/auth?{urlencode(customer_params)}', browser=browser).read().decode()
                    assert 'otp-mobile' in page and 'name="password"' not in page
                    direct = dict(client_id=client, grant_type='password', username='ordinary', password=plain_password)
                    if secret: direct['client_secret'] = secret
                    try:
                        with call(endpoint, form=direct):
                            raise AssertionError('Customer password grant unexpectedly enabled')
                    except HTTPError as err:
                        assert err.code in (400, 401) and 'access_token' not in decode(err)
                print('PASS: both customer clients require OTP browser flow, direct password grant disabled')

                # Attempt a native password action through the customer web client after actual OTP proof.
                # The earlier fixture admission for this number was aged before cross-client sign-in.
                browser = opener()
                verifier = secrets.token_urlsafe(55)
                pkce = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b'=').decode()
                action_params = dict(client_id=CUSTOMER_WEB, response_type='code', scope='openid',
                    state=secrets.token_urlsafe(18), redirect_uri=customer_callback,
                    code_challenge=pkce, code_challenge_method='S256', kc_action='UPDATE_PASSWORD', prompt='login')
                page = call(f'{issuer}/protocol/openid-connect/auth?{urlencode(action_params)}', browser=browser).read().decode()
                page = call(staff_form(page), form=dict(operation='identify', mobile='09120000000'), browser=browser).read().decode()
                page = call(staff_form(page), form=dict(operation='send'), browser=browser).read().decode()
                assert 'otp-code' in page and code_file.exists()
                code = code_file.read_text()
                code_file.unlink()
                credentials_before = decode(call(f'{admin}/users/{plain_id}/credentials', token=fresh_admin_token))
                try:
                    result = call(staff_form(page), form=dict(operation='verify', code=code), browser=browser)
                    assert 'password-new' not in result.read().decode()
                except HTTPError as err:
                    target = err.headers.get('Location', '')
                    if err.code == 302 and target.startswith(issuer + '/login-actions/required-action?'):
                        try:
                            result = call(target, browser=browser)
                            assert 'password-new' not in result.read().decode()
                        except HTTPError as next_err:
                            err = next_err
                            target = err.headers.get('Location', '')
                    if err.code == 302 and target.startswith(customer_callback + '?'):
                        assert parse_qs(urlsplit(target).query).get('kc_action_status') != ['success']
                    elif err.code not in (400, 401, 403) and not target.startswith(issuer + '/login-actions/required-action?'):
                        raise
                credentials_after = decode(call(f'{admin}/users/{plain_id}/credentials', token=fresh_admin_token))
                assert credentials_before == credentials_after
                print('PASS: direct customer UPDATE_PASSWORD action cannot present a password form or change credentials')
                staff_otp_session = {}
                assert login(None, None, web_client, web_callback, web_secret,
                             otp_code_file=code_file, mobile='09120000004', token_capture=staff_otp_session) == (staff_id, set())
                staff_payload = staff_otp_session['access_token'].split('.')[1]
                staff_otp_claims = json.loads(base64.urlsafe_b64decode(staff_payload + '=' * (-len(staff_payload) % 4)))
                assert staff_otp_claims['phone_number'] == '09120000004' and staff_otp_claims['phone_number_verified'] is True
                assert not staff_otp_claims.get('charkhoone_roles')
                print('PASS: internal staff OTP login with verified phone and no automatic role')
                # Staff/partner native password form and lifecycle remain intact.
                config = decode(call(f'{admin}/clients?clientId={web_client}', token=fresh_admin_token))[0]
                browser_flow = next(f for f in decode(call(flows, token=fresh_admin_token))
                                    if f['alias'] == 'browser')
                config['authenticationFlowBindingOverrides'] = {'browser': browser_flow['id']}
                assert call(f"{admin}/clients/{config['id']}", method='PUT',
                            token=fresh_admin_token, body=config).status == 204
                staff_session = {}
                assert login('staff-initial-fixture', staff_password, web_client, web_callback, web_secret,
                             token_capture=staff_session) == (staff_id, set())
                def jwt_payload(token):
                    payload = token.split('.')[1]
                    return json.loads(base64.urlsafe_b64decode(payload + '=' * (-len(payload) % 4)))
                staff_claims = jwt_payload(staff_session['access_token'])
                assert staff_claims['sub'] == staff_id and staff_claims['phone_number'] == '09120000004'
                assert staff_claims['phone_number_verified'] is True
                assert not staff_claims.get('charkhoone_roles')
                assert 'phone_number_verified' not in jwt_payload(staff_session['id_token'])
                print('PASS: registry-backed signed staff phone claims in access token only')
                partner_session = {}
                assert login('partner-manager-fixture', partner_password, web_client, web_callback, web_secret,
                             token_capture=partner_session) == (partner_subject, {'bank-staff'})
                partner_claims = jwt_payload(partner_session['access_token'])
                assert partner_claims['sub'] == partner_subject and partner_claims['phone_number'] == '09120000005'
                assert partner_claims['phone_number_verified'] is True
                partner_claim_url = bridge_origin + '/internal/identity/otp/partner-phone-claim'
                partner_request = dict(realm=REALM, clientId=web_client, subject=partner_subject, category='bank-manager')
                assert decode(call(partner_claim_url, body=partner_request, token=lookup_token)) == dict(subject=partner_subject, mobile='09120000005')
                for wrong_category in ('organization-manager', 'brokerage-manager'):
                    assert decode(call(partner_claim_url, body=dict(partner_request, category=wrong_category),
                                       token=lookup_token)) == dict(subject=partner_subject, mobile=None)
                assert decode(call(staff_lookup, body=dict(staff_lookup_body, mobile='09120000005'),
                                   token=lookup_token)) == {'subject': None}
                for bad_token in (None, evidence_token_now, fresh_admin_token):
                    try:
                        with call(partner_claim_url, body=partner_request, token=bad_token):
                            raise AssertionError('Unauthorized partner claim read')
                    except HTTPError as err:
                        assert err.code in (401, 403)
                # Independent role change cannot make another category's phone
                # evidence appear. Only the disposable realm is mutated here.
                assert call(partner_mapping, method='DELETE', body=[roles['bank-staff']], token=fresh_admin_token).status == 204
                assert call(partner_mapping, body=[roles['organization-staff']], token=fresh_admin_token).status == 204
                wrong_scope_session = {}
                assert login('partner-manager-fixture', partner_password, web_client, web_callback, web_secret,
                             token_capture=wrong_scope_session) == (partner_subject, {'organization-staff'})
                assert 'phone_number_verified' not in jwt_payload(wrong_scope_session['access_token'])
                assert call(partner_mapping, method='DELETE', body=[roles['organization-staff']], token=fresh_admin_token).status == 204
                assert call(partner_mapping, body=[roles['bank-staff']], token=fresh_admin_token).status == 204
                print('PASS: existing partner role, exact verified phone category and cross-category denial')
                # Real Keycloak signed phone proof from disposable activated employee nominations.
                for i,(pcid,pcb,pcs,ename,esid,epwd,emap,employee_role) in enumerate(employee_clients[:2]):
                    category=('bank-staff','organization-staff')[i]
                    mobile='0912000000'+str(6+i)
                    session={}
                    assert login(ename,epwd,pcid,pcb,pcs,token_capture=session)==(esid,{employee_role})
                    claims=jwt_payload(session['access_token'])
                    assert claims['sub']==esid and claims['phone_number']==mobile and claims['phone_number_verified'] is True
                    assert 'phone_number_verified' not in jwt_payload(session['id_token'])
                    req=dict(realm=REALM,clientId=pcid,subject=esid,category=category)
                    assert decode(call(partner_claim_url,body=req,token=lookup_token))==dict(subject=esid,mobile=mobile)
                    try:
                        call(partner_claim_url,body=dict(req,clientId=employee_clients[1-i][0]),token=lookup_token)
                        raise AssertionError('Employee phone evidence crossed portal client')
                    except HTTPError as err:
                        assert err.code==403
                revoke=work/'fixture-employee-revoke'
                revoke.write_text('revoke')
                deadline=time.monotonic()+15
                while not Path(str(revoke)+'.done').exists() and time.monotonic()<deadline:
                    assert bridge_proc.poll() is None
                    time.sleep(.2)
                assert Path(str(revoke)+'.done').exists()
                for pcid,pcb,pcs,ename,esid,epwd,emap,employee_role in employee_clients[:2]:
                    session={}
                    assert login(ename,epwd,pcid,pcb,pcs,token_capture=session)==(esid,{employee_role})
                    assert 'phone_number_verified' not in jwt_payload(session['access_token'])
                print('PASS: real signed employee mobile proof, wrong client denial and cancellation strips evidence from new tokens')
                previous_session = {}
                assert login('partner-manager-fixture', partner_password, web_client, web_callback, web_secret,
                             token_capture=previous_session) == (partner_subject, {'bank-staff'})
                assert jwt_payload(previous_session['access_token'])['phone_number_verified'] is True
                refresh_form = dict(client_id=web_client, client_secret=web_secret, grant_type='refresh_token',
                                    refresh_token=previous_session['refresh_token'])
                refreshed = decode(call(f'{issuer}/protocol/openid-connect/token', form=refresh_form))
                refresh_form['refresh_token'] = refreshed['refresh_token']
                new_password = secrets.token_urlsafe(28)
                current_session = {}
                assert login('partner-manager-fixture', partner_password, web_client, web_callback, web_secret,
                             change_password=new_password, expect_password_rejection=False,
                             token_capture=current_session) == (partner_subject, {'bank-staff'})
                # Server-side policy must invalidate an
                # independently established, previously refreshable session.
                try:
                    with call(f'{issuer}/protocol/openid-connect/token', form=refresh_form):
                        raise AssertionError('Old session refresh survived password change')
                except HTTPError as err:
                    assert err.code == 400 and decode(err).get('error') == 'invalid_grant'
                assert decode(call(f'{issuer}/protocol/openid-connect/token',
                    form=dict(client_id=web_client, client_secret=web_secret, grant_type='refresh_token',
                              refresh_token=current_session['refresh_token'])))['access_token']
                print('PASS: password change without sign-out form field revokes old refresh session; current session remains valid')
                assert login('partner-manager-fixture', partner_password, web_client, web_callback, web_secret,
                             expect_password_rejection=True) is None
                assert login('partner-manager-fixture', new_password, web_client, web_callback, web_secret) == (partner_subject, {'bank-staff'})
                print('PASS: native Keycloak user-owned password update, fresh authentication and unchanged subject')

                # An unknown number sees the same start/code/wrong-code form.
                # No SMS is emitted and the flow never returns an OAuth code.
                browser = opener()
                verifier = secrets.token_urlsafe(55)
                pkce = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b'=').decode()
                params = dict(client_id=MOBILE, response_type='code', scope='openid', state=secrets.token_urlsafe(18),
                              redirect_uri=CALLBACK, code_challenge=pkce, code_challenge_method='S256')
                # Optional local browser smoke: the identical real Keycloak
                # page must advance from a single phone submission to OTP.
                # Unknown fixture phone emits no SMS or OAuth token. CI keeps
                # the independent HTTP + served-script execution checks below.
                if os.environ.get('CHARKHOONE_OTP_BROWSER_REHEARSAL') == 'true':
                    from playwright.sync_api import sync_playwright
                    with sync_playwright() as pw:
                        executable = shutil.which('chromium') or shutil.which('google-chrome')
                        assert executable, 'Browser rehearsal requires local Chromium'
                        chromium = pw.chromium.launch(executable_path=executable, args=['--no-sandbox'])
                        context = chromium.new_context(ignore_https_errors=True)
                        browser_page = context.new_page()
                        browser_page.goto(f'{issuer}/protocol/openid-connect/auth?{urlencode(params)}')
                        browser_page.locator('#otp-mobile').fill('09120000009')
                        browser_page.locator('button[name="operation"][value="identify"]').click()
                        browser_page.locator('#otp-code').wait_for(timeout=15000)
                        assert customer_code_message in browser_page.locator('body').inner_text()
                        assert not code_file.exists(), 'Unknown phone must not dispatch SMS'
                        assert browser_page.locator('form[data-otp-auto-send="true"]').count() == 0
                        context.close()
                        chromium.close()
                    print('PASS: real browser reaches customer OTP after single phone submission, no SMS for unknown')
                with call(f'{issuer}/protocol/openid-connect/auth?{urlencode(params)}', browser=browser) as r:
                    page = r.read().decode()
                def form_action(page):
                    match = re.search(r'<form\b[^>]*\baction="([^"]+)"', page)
                    assert match
                    action = unescape(match[1])
                    assert action.startswith(issuer + '/login-actions/')
                    return action
                with call(form_action(page), form=dict(operation='identify', mobile='09120000009'), browser=browser) as r:
                    page = r.read().decode()
                assert_auto_send(page, browser)
                assert not code_file.exists()
                with call(form_action(page), form=dict(operation='send'), browser=browser) as r:
                    page = r.read().decode()
                assert 'otp-code' in page and not code_file.exists()
                assert_auto_send(page, browser, False)
                assert customer_code_message in page
                with call(form_action(page), form=dict(operation='resend'), browser=browser) as r:
                    page = r.read().decode()
                assert 'otp-code' in page and not code_file.exists()
                assert customer_code_message in page
                assert_auto_send(page, browser, False)
                for _ in range(6):
                    with call(form_action(page), form=dict(operation='verify', code='123456'), browser=browser) as r:
                        page = r.read().decode()
                    assert 'otp-code' in page and 'کد واردشده معتبر نیست.' in page and not code_file.exists()
                with call(form_action(page), form=dict(operation='resend'), browser=browser) as r:
                    page = r.read().decode()
                assert 'otp-code' in page and not code_file.exists()
                assert customer_code_message in page
                assert_auto_send(page, browser, False)
                # A stale/repeated initial send operation from the code phase
                # cannot be replayed as a new send; it is not a resend action.
                try:
                    with call(form_action(page), form=dict(operation='send'), browser=browser) as r:
                        denied = r.read().decode()
                        assert 'otp-code' not in denied and 'data-otp-auto-send="true"' not in denied
                except HTTPError as err:
                    assert err.code in (400, 401, 403, 302)
                    if err.code == 302:
                        assert 'code' not in parse_qs(urlsplit(err.headers.get('Location', '')).query)
                assert not code_file.exists()
                # A verified staff phone has no customer-mobile login or new
                # offline permission, even when the mobile client requests scope.
                staff_roles_before = direct_realm_roles(staff_id)
                staff_browser = opener()
                staff_params = dict(params, state=secrets.token_urlsafe(18), scope='openid profile offline_access',
                    code_challenge=base64.urlsafe_b64encode(hashlib.sha256(secrets.token_urlsafe(55).encode()).digest()).rstrip(b'=').decode())
                staff_page = call(f'{issuer}/protocol/openid-connect/auth?{urlencode(staff_params)}', browser=staff_browser).read().decode()
                staff_page = call(form_action(staff_page), form=dict(operation='identify', mobile='09120000004'), browser=staff_browser).read().decode()
                assert_auto_send(staff_page, staff_browser)
                staff_page = call(form_action(staff_page), form=dict(operation='send'), browser=staff_browser).read().decode()
                assert 'otp-code' in staff_page and customer_code_message in staff_page and not code_file.exists()
                staff_page = call(form_action(staff_page), form=dict(operation='verify', code='123456'), browser=staff_browser).read().decode()
                assert 'کد واردشده معتبر نیست.' in staff_page and direct_realm_roles(staff_id) == staff_roles_before
                print('PASS: staff phone cannot acquire customer mobile offline permission')
                # Forged recovery requests must not send a code or start password setup on customer clients.
                def customer_recovery_denied(client, callback):
                    browser = opener()
                    verifier = secrets.token_urlsafe(55)
                    pkce = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b'=').decode()
                    recovery_params = dict(params, client_id=client, redirect_uri=callback,
                                           state=secrets.token_urlsafe(18), code_challenge=pkce)
                    with call(f'{issuer}/protocol/openid-connect/auth?{urlencode(recovery_params)}', browser=browser) as r:
                        page = r.read().decode()
                    assert 'otp-mobile' in page and 'رمز عبورم را فراموش کرده‌ام' not in page
                    try:
                        with call(form_action(page), form=dict(operation='recover', mobile='09120000003'), browser=browser) as r:
                            denied = r.read().decode()
                            assert 'ارسال کد بازیابی' not in denied and 'password-new' not in denied
                    except HTTPError as err:
                        assert err.code in (400, 401, 403, 302)
                        if err.code == 302:
                            assert 'code' not in parse_qs(urlsplit(err.headers.get('Location', '')).query)
                    assert not code_file.exists()
                customer_recovery_denied(MOBILE, CALLBACK)
                customer_recovery_denied(CUSTOMER_WEB, customer_callback)
                print('PASS: customer mobile and web recovery absent and forged recovery denied')

                def recovery_page(mobile, client, callback):
                    browser = opener()
                    verifier = secrets.token_urlsafe(55)
                    pkce = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b'=').decode()
                    recovery_params = dict(params, client_id=client, redirect_uri=callback,
                                           state=secrets.token_urlsafe(18), code_challenge=pkce)
                    with call(f'{issuer}/protocol/openid-connect/auth?{urlencode(recovery_params)}', browser=browser) as r:
                        page = r.read().decode()
                    assert 'رمز عبورم را فراموش کرده‌ام' in page
                    with call(form_action(page), form=dict(operation='recover', mobile=mobile), browser=browser) as r:
                        page = r.read().decode()
                    assert 'ارسال کد بازیابی' in page and not code_file.exists()
                    with call(form_action(page), form=dict(operation='send'), browser=browser) as r:
                        page = r.read().decode()
                    assert 'otp-code' in page
                    return browser, page

                # Staff recovery is available on the configured web client only.
                # Age the disposable staff login admission timestamp, not its
                # consumption or expiry, to preserve the shared send budget.
                staff_age = Path(str(age) + '.staff')
                staff_age.touch()
                deadline = time.monotonic() + 15
                while not Path(str(staff_age) + '.done').exists() and time.monotonic() < deadline:
                    time.sleep(0.2)
                assert Path(str(staff_age) + '.done').exists()
                # Switch only the disposable web client to the OTP form.
                config['authenticationFlowBindingOverrides'] = {'browser': flow_id}
                assert call(f"{admin}/clients/{config['id']}", method='PUT',
                            token=fresh_admin_token, body=config).status == 204
                browser, page = recovery_page('09120000004', web_client, web_callback)
                assert code_file.exists()
                code = code_file.read_text()
                code_file.unlink()
                wrong = ('1' if code[0] == '0' else '0') + code[1:]
                with call(form_action(page), form=dict(operation='verify', code=wrong), browser=browser) as r:
                    page = r.read().decode()
                assert 'otp-code' in page and 'password-new' not in page
                try:
                    page = call(form_action(page), form=dict(operation='verify', code=code), browser=browser).read().decode()
                except HTTPError as err:
                    target = err.headers.get('Location', '')
                    assert err.code == 302 and target.startswith(issuer + '/login-actions/required-action?')
                    page = call(target, browser=browser).read().decode()
                assert 'password-new' in page and 'password-confirm' in page
                staff_recovered = secrets.token_urlsafe(28) + 'Aa1!'
                with call(form_action(page), form={'password-new': staff_recovered, 'password-confirm': staff_recovered}, browser=browser) as r:
                    assert r.status == 200 and 'password-new' not in r.read().decode()
                for old_session in (staff_otp_session, staff_session):
                    try:
                        with call(f'{issuer}/protocol/openid-connect/token', form=dict(client_id=web_client,
                                  client_secret=web_secret, grant_type='refresh_token', refresh_token=old_session['refresh_token'])):
                            raise AssertionError('Prior staff refresh survived recovery')
                    except HTTPError as err:
                        assert err.code == 400 and decode(err).get('error') == 'invalid_grant'
                config['authenticationFlowBindingOverrides'] = {'browser': browser_flow['id']}
                assert call(f"{admin}/clients/{config['id']}", method='PUT',
                            token=fresh_admin_token, body=config).status == 204
                assert login('staff-initial-fixture', staff_password, web_client, web_callback, web_secret,
                             expect_password_rejection=True) is None
                staff_after_recovery = {}
                assert login('staff-initial-fixture', staff_recovered, web_client, web_callback, web_secret,
                             token_capture=staff_after_recovery) == (staff_id, set())
                claims = jwt_payload(staff_after_recovery['access_token'])
                assert claims['sub'] == staff_id and claims['phone_number'] == '09120000004'
                assert claims['phone_number_verified'] is True
                print('PASS: staff recovery, prior sessions revoked, no automatic OAuth login')
                # Role comes only from the disposable realm operator, never from the
                # user, web request, registry, or application service-account grant.
                roleless_admin, scoped_admin, wrong_client = {}, {}, {}
                assert login('staff-initial-fixture', staff_recovered, admin_web_client,
                             admin_web_callback, admin_web_secret, token_capture=roleless_admin) == (staff_id, set())
                mapping = f'{admin}/users/{staff_id}/role-mappings/clients/{client_id}'
                assert call(mapping, token=fresh_admin_token, body=[roles['internal-staff']]).status == 204
                assert login('staff-initial-fixture', staff_recovered, admin_web_client,
                             admin_web_callback, admin_web_secret, token_capture=scoped_admin) == (staff_id, {'internal-staff'})
                internal = jwt_payload(scoped_admin['access_token'])
                assert internal['azp'] == admin_web_client and internal['sub'] == staff_id
                assert internal['phone_number'] == '09120000004' and internal['phone_number_verified'] is True
                assert internal['resource_access'][API]['roles'] == ['internal-staff']
                assert jwt_payload(scoped_admin['id_token'])['resource_access'][API]['roles'] == ['internal-staff']
                assert 'phone_number_verified' not in jwt_payload(scoped_admin['id_token'])
                assert login('staff-initial-fixture', staff_recovered, web_client, web_callback, web_secret,
                             token_capture=wrong_client) == (staff_id, {'internal-staff'})
                assert 'phone_number_verified' not in jwt_payload(wrong_client['access_token'])
                # Local disposable transfer of short-lived access tokens only.
                # Never print it, include it in arguments, or preserve it as an artifact.
                permission_path = work / 'fixture-permission-token'
                pending_token = work / 'fixture-permission-token.pending'
                with os.fdopen(os.open(pending_token, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600), 'w') as f:
                    json.dump([scoped_admin['access_token'], roleless_admin['access_token'],
                               wrong_client['access_token'], staff_after_recovery['access_token']], f)
                pending_token.rename(permission_path)
                deadline = time.monotonic() + 60
                while not Path(str(permission_path) + '.done').exists() and time.monotonic() < deadline:
                    assert bridge_proc.poll() is None, 'Signed permission rehearsal failed'
                    time.sleep(0.2)
                assert Path(str(permission_path) + '.done').exists() and not permission_path.exists()
                print('PASS: actual issuer-signed staff token through API authorization; grant, isolation and revoke')
                stop.touch()
                assert bridge_proc.wait(timeout=60) == 0, 'Real bridge persisted-state assertions failed'
                print('PASS: real Keycloak form + HTTPS bearer bridge + PostgreSQL OTP; Web and mobile, explicit send, cooldown, wrong/correct code, committed consumption')
            print('PASS: HTTPS OIDC / PKCE, API audience, independent role removal, explicit brokerage manager role, confidential web fixture, effective role lookup, ordinary account isolation, Keycloak admin boundary')
        except Exception:
            log.seek(0)
            print(log.read()[-6000:], file=sys.stderr)
            raise
        finally:
            if bridge_proc is not None:
                if bridge_proc.poll() is None:
                    bridge_proc.terminate()
                    try:
                        bridge_proc.wait(timeout=12)
                    except subprocess.TimeoutExpired:
                        bridge_proc.kill()
                        bridge_proc.wait()
                if bridge_log is not None:
                    if bridge_proc.returncode != 0:
                        bridge_log.seek(0)
                        print(bridge_log.read()[-6000:], file=sys.stderr)
                    bridge_log.close()
            proc.terminate()
            try:
                proc.wait(timeout=12)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait()


if __name__ == '__main__':
    if len(sys.argv) not in (2, 3) or not (Path(sys.argv[1]) / 'bin/kc.sh').is_file() or (
            len(sys.argv) == 3 and sys.argv[2] != '--otp-session-rehearsal'):
        sys.exit('Usage: smoke_keycloak_stage.py /path/to/official/keycloak-distribution [--otp-session-rehearsal]')
    with tempfile.TemporaryDirectory(prefix='charkhoone-idp-smoke-') as tmp:
        rehearsal(Path(sys.argv[1]).resolve(), Path(tmp), len(sys.argv) == 3)
