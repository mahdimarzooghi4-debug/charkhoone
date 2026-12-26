/* Present Persian digits in the two numeric staff setup fields only.
 * StaffInitialPasswordFlow already normalizes Persian/Arabic digits server-side.
 * Do not change usernames, passwords, form actions, or submission behavior.
 */
(() => {
  "use strict";
  const fields = ["staff-mobile", "staff-code"]
    .map(id => document.getElementById(id))
    .filter(Boolean);
  function localize(field) {
    const value = field.value.replace(/[0-9\u0660-\u0669]/g, digit => {
      const n = digit.charCodeAt(0);
      return String.fromCharCode(0x06f0 + (n >= 0x0660 ? n - 0x0660 : n - 0x30));
    });
    if (value === field.value) return;
    const start = field.selectionStart;
    const end = field.selectionEnd;
    field.value = value;
    if (start !== null && end !== null) field.setSelectionRange(start, end);
  }
  for (const field of fields) {
    field.addEventListener("input", event => {
      if (!event.isComposing) localize(field);
    });
    field.addEventListener("change", () => localize(field));
    field.addEventListener("compositionend", () => localize(field));
    localize(field);
  }
  window.addEventListener("pageshow", () => fields.forEach(localize));
})();
