// The self-entered profile name is display-only. It is neither a
// verified legal name nor a source of identity/authorization evidence.
export function directoryUserName(firstName: string | null | undefined, lastName: string | null | undefined, profileName: string | null | undefined) {
  const identityName = [firstName, lastName].filter((value): value is string => typeof value === "string" && !!value.trim()).map(value => value.trim()).join(" ");
  if (identityName) return { text: identityName, fromProfile: false };
  if (typeof profileName === "string" && profileName.trim()) return { text: profileName.trim(), fromProfile: true };
  return { text: "ثبت نشده", fromProfile: false };
}
