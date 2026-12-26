// Presentation only: identity references, URLs and form values stay unchanged.
export function adminUserDigits(value: string | number): string {
  return String(value).replace(/[0-9٠-٩]/gu, digit => {
    const code = digit.charCodeAt(0);
    return String.fromCharCode(0x06f0 + (code >= 0x0660 ? code - 0x0660 : code - 0x30));
  });
}

// A telephone is numeric data, not an arbitrary username or email address.
// Preserve non-digit characters for the existing server-side validation.
export function adminUserAsciiDigits(value: string): string {
  return value.replace(/[۰-۹٠-٩]/gu, digit => {
    const code = digit.charCodeAt(0);
    return String(code >= 0x06f0 ? code - 0x06f0 : code - 0x0660);
  });
}
