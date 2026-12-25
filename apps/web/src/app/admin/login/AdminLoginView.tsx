import Link from "next/link";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import { BrandLogo } from "@/components/marketing/BrandLogo";

function resolveOidcLoginUrl() {
  const configured = process.env.CHARKHOONE_ADMIN_OIDC_LOGIN_URL?.trim();
  if (!configured) return null;

  try {
    const url = new URL(configured);
    const developmentHttp =
      process.env.NODE_ENV !== "production" &&
      url.protocol === "http:" &&
      (url.hostname === "localhost" || url.hostname === "127.0.0.1");

    if (
      (url.protocol !== "https:" && !developmentHttp) ||
      url.username ||
      url.password
    ) {
      return null;
    }

    return url.toString();
  } catch {
    return null;
  }
}

export function AdminLoginView({ failed = false }: { failed?: boolean }) {
  const oidcLoginUrl = resolveOidcLoginUrl();
  const previewMode = isAdminPreviewMode();

  return (
    <section
      className={`admin-login${failed ? " admin-login--failed" : ""}`}
      data-name={failed ? "Admin / OIDC Login / Failed" : "Admin / OIDC Login"}
    >
      <aside className="admin-login__identity">
        <BrandLogo className="admin-login__logo" />
        <div className="admin-login__identity-copy">
          <h1>پنل مدیریت چارخونه</h1>
          <strong>{previewMode ? "محیط آزمایشی" : "ورود امن مدیران"}</strong>
          <p>
            {previewMode
              ? "اطلاعات این محیط نمونه است و برای انجام عملیات واقعی نیست."
              : "برای ورود به پنل، از حساب مجاز خود استفاده کنید."}
          </p>
        </div>
        <div className="admin-login__security-note">
          <strong>امنیت حساب</strong>
          <p>{previewMode ? "در محیط آزمایشی از اطلاعات واقعی ورود استفاده نکنید." : "اطلاعات ورود خود را در اختیار دیگران قرار ندهید."}</p>
        </div>
      </aside>

      <main className="admin-login__main">
        <section className="admin-login__card" aria-label="ورود مدیران">
          <header>
            <h2>ورود اپراتور</h2>
            <p>{previewMode ? "به محیط آزمایشی مدیریت وارد شوید." : "برای ورود به پنل ادامه دهید."}</p>
          </header>

          <div className="admin-login__form admin-login__form--oidc">
            {failed ? (
              <p className="admin-login__error" role="alert">
                ورود انجام نشد. با حساب مجاز دوباره تلاش کنید.
              </p>
            ) : (
              <p className="admin-login__hint">
                {previewMode ? "این محیط فقط برای بررسی آزمایشی است." : "پس از ورود به حساب مجاز، به پنل منتقل می‌شوید."}
              </p>
            )}

            {previewMode ? (
              <Link className="admin-login__submit" href="/admin">
                ورود به پیش‌نمایش ادمین
              </Link>
            ) : oidcLoginUrl ? (
              <a className="admin-login__submit" href={oidcLoginUrl}>
                ورود به حساب
              </a>
            ) : (
              <p className="admin-login__error" role="alert">
                ورود در حال حاضر در دسترس نیست. لطفاً بعداً دوباره تلاش کنید.
              </p>
            )}
          </div>

          <div className="admin-login__divider" />
          <p className="admin-login__account-note">
            {previewMode
              ? "این محیط هیچ تغییری در حساب‌های واقعی ایجاد نمی‌کند."
              : "برای دریافت دسترسی به پنل با مدیر سامانه تماس بگیرید."}
          </p>
        </section>
        <p className="admin-login__footer">چارخونه — پنل مدیریت</p>
      </main>
    </section>
  );
}
