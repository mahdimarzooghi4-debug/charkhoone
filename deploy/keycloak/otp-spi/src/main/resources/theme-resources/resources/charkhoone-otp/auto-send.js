/* The server alone sets this flag on a newly committed OTP start page.
 * Submit the existing form with its normal CSRF/session binding; do not make
 * a new API request, read credentials, or auto-post a reload/back navigation. */
(() => {
  "use strict";
  const form = document.querySelector('form[data-otp-auto-send="true"]');
  const button = form?.querySelector('button[data-otp-send-button]');
  if (!form || !button) return;

  const progress = form.querySelector("[data-otp-progress]");
  const fallbackMessage = progress?.textContent;
  let posted = false;
  form.addEventListener("submit", (event) => {
    if (posted) {
      event.preventDefault();
      return;
    }
    posted = true;
    form.dataset.otpPosting = "true";
    form.setAttribute("aria-busy", "true");
    if (progress) progress.textContent = "در حال آماده‌سازی کد تأیید…";
  });

  // A restored history entry must not silently make another request.
  window.addEventListener("pageshow", (event) => {
    if (event.persisted) {
      posted = false;
      delete form.dataset.otpPosting;
      form.removeAttribute("aria-busy");
      if (progress && fallbackMessage) progress.textContent = fallbackMessage;
    }
  });
  const navigation = performance.getEntriesByType?.("navigation")?.[0];
  const isFreshNavigation = navigation ? navigation.type === "navigate" : performance.navigation?.type === 0;
  if (!isFreshNavigation) return;

  if (typeof form.requestSubmit === "function") form.requestSubmit(button);
  else button.click();
})();
