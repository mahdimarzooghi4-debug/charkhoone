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
# Compile against the exact pinned issuer distribution, no extra dependency downloads.
mkdir -p "$work/spi-classes/META-INF/services"
classpath="$(find "$work/keycloak-$version/lib" -type f -name '*.jar' -print | sort | paste -sd: -)"
test -n "$classpath"
javac --release 21 -classpath "$classpath" -d "$work/spi-classes" \
  "$root/deploy/keycloak/otp-spi/src/main/java/ir/charkhoone/identity/ActiveOtpSession.java" \
  "$root/deploy/keycloak/otp-spi/src/main/java/ir/charkhoone/identity/OtpSessionEvidenceResource.java" \
  "$root/deploy/keycloak/otp-spi/src/main/java/ir/charkhoone/identity/OtpBridgeClient.java" \
  "$root/deploy/keycloak/otp-spi/src/main/java/ir/charkhoone/identity/OtpLoginAuthenticator.java" \
  "$root/scripts/identity/fixtures/OtpSessionRehearsalAuthenticator.java"
printf '%s\n' 'ir.charkhoone.identity.OtpSessionRehearsalAuthenticator' 'ir.charkhoone.identity.OtpLoginAuthenticator' \
  > "$work/spi-classes/META-INF/services/org.keycloak.authentication.AuthenticatorFactory"
printf '%s\n' 'ir.charkhoone.identity.OtpSessionEvidenceResource$Factory' \
  > "$work/spi-classes/META-INF/services/org.keycloak.services.resource.RealmResourceProviderFactory"
touch "$work/spi-classes/META-INF/beans.xml"
cp -R "$root/deploy/keycloak/otp-spi/src/main/resources/theme-resources" "$work/spi-classes/"
jar --create --file "$work/otp-session-rehearsal.jar" -C "$work/spi-classes" .
cp "$work/otp-session-rehearsal.jar" "$work/keycloak-$version/providers/"
python3 "$root/scripts/identity/smoke_keycloak_stage.py" "$work/keycloak-$version" --otp-session-rehearsal
