#!/usr/bin/env bash
# Disposable CI-only issuer rehearsal. No live realm, real users or credentials.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
version=26.7.3
# Exact digest from the official GitHub release asset metadata for this version.
digest=77657f30b7e90d70f727712ce1c967f430fd6a5e9f458d32d8c6df0635345f47
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
archive="$work/keycloak-$version.tar.gz"
curl --fail --silent --show-error --location --retry 3 --connect-timeout 20 --max-time 300 \
  --proto '=https' --proto-redir '=https' \
  "https://github.com/keycloak/keycloak/releases/download/$version/keycloak-$version.tar.gz" \
  --output "$archive"
printf '%s  %s\n' "$digest" "$archive" | sha256sum --check --status
tar -xzf "$archive" -C "$work" --no-same-owner
test -x "$work/keycloak-$version/bin/kc.sh"
printf 'keycloak-version=%s\nkeycloak-archive-sha256=%s\n' "$version" "$digest"
# Rehearse the same provider artifact used for a release. The probe is a
# separate CI-only jar and is never included in the production artifact.
bash "$root/scripts/identity/build-otp-provider.sh" "$work/keycloak-$version" "$work/charkhoone-otp.jar"
cp "$work/charkhoone-otp.jar" "$work/keycloak-$version/providers/"
mkdir -p "$work/probe/META-INF/services"
classpath="$(find "$work/keycloak-$version/lib" -type f -name '*.jar' -print | sort | paste -sd: -)"
javac --release 21 -classpath "$classpath:$work/charkhoone-otp.jar" -d "$work/probe" \
  "$root/scripts/identity/fixtures/OtpSessionRehearsalAuthenticator.java"
printf '%s\n' 'ir.charkhoone.identity.OtpSessionRehearsalAuthenticator' \
  > "$work/probe/META-INF/services/org.keycloak.authentication.AuthenticatorFactory"
touch "$work/probe/META-INF/beans.xml"
jar --create --file "$work/otp-rehearsal-probe.jar" -C "$work/probe" .
cp "$work/otp-rehearsal-probe.jar" "$work/keycloak-$version/providers/"
python3 "$root/scripts/identity/smoke_keycloak_stage.py" "$work/keycloak-$version" --otp-session-rehearsal
