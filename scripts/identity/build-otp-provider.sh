#!/usr/bin/env bash
# Build the Charkhoone provider against the pinned Keycloak distribution.
set -euo pipefail
if [ "$#" -ne 2 ] || [ ! -d "$1/lib" ]; then
  echo "Usage: $0 /path/to/keycloak-26.7.3 /path/to/charkhoone-otp.jar" >&2
  exit 2
fi
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
keycloak="$(cd "$1" && pwd)"
output="$(realpath -m "$2")"
find "$keycloak/lib" -type f -name 'org.keycloak.keycloak-core-26.7.3.jar' -print -quit | grep -q .
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
mkdir -p "$work/META-INF/services"
classpath="$(find "$keycloak/lib" -type f -name '*.jar' -print | sort | paste -sd: -)"
javac --release 21 -classpath "$classpath" -d "$work" \
  "$root"/deploy/keycloak/otp-spi/src/main/java/ir/charkhoone/identity/*.java
printf '%s\n' 'ir.charkhoone.identity.OtpLoginAuthenticator' 'ir.charkhoone.identity.BankUsernamePasswordForm$Factory' \
  > "$work/META-INF/services/org.keycloak.authentication.AuthenticatorFactory"
printf '%s\n' 'ir.charkhoone.identity.OtpSessionEvidenceResource$Factory' 'ir.charkhoone.identity.NativeOtpResource$Factory' \
  > "$work/META-INF/services/org.keycloak.services.resource.RealmResourceProviderFactory"
printf '%s\n' 'ir.charkhoone.identity.ManagedUpdatePassword' \
  > "$work/META-INF/services/org.keycloak.authentication.RequiredActionFactory"
printf '%s\n' 'ir.charkhoone.identity.StaffVerifiedPhoneMapper' \
  > "$work/META-INF/services/org.keycloak.protocol.ProtocolMapper"
touch "$work/META-INF/beans.xml"
cp -R "$root/deploy/keycloak/otp-spi/src/main/resources/theme-resources" "$work/"
jar --create --file "$output" -C "$work" .
