import { BrandLogo } from "@/components/marketing/BrandLogo";
import { ButtonLink } from "@/components/marketing/ButtonLink";

export default function AppDownloadPage() {
  return (
    <main className="ch-download-page" data-node-id="1002:8">
      <header className="ch-download-header" data-node-id="1002:9">
        <BrandLogo source="download" className="ch-download-header__logo" />
        <ButtonLink variant="surface" href="/" data-node-id="1002:10">
          بازگشت به صفحه اصلی
        </ButtonLink>
      </header>

      <section className="ch-download-main" data-node-id="1002:13">
        <div className="ch-download-content" data-node-id="1002:23">
          <span className="ch-eyebrow" data-node-id="1002:24">اپلیکیشن چارخونه</span>
          <h1 data-node-id="1002:26">دانلود اپلیکیشن چارخونه</h1>
          <p className="ch-download-content__lead" data-node-id="1002:27">
            برای استفاده سریع‌تر از خدمات چارخونه، نسخه مناسب دستگاه خود را انتخاب کنید.
          </p>

          <div className="ch-download-option" data-node-id="1002:28">
            <div className="ch-download-option__info" data-node-id="1002:31">
              <strong data-node-id="1002:32">نسخه اندروید</strong>
              <span data-node-id="1002:33">آماده نصب روی گوشی‌های اندرویدی</span>
            </div>
            <a
              className="ch-download-option__button"
              href="https://github.com/mahdimarzooghi4-debug/charkhoone/releases/download/android-latest/charkhoone-android.apk"
              data-node-id="1002:29"
              aria-label="دانلود مستقیم اپلیکیشن اندروید چارخونه"
            >
              دانلود نسخه اندروید
            </a>
          </div>

          <div className="ch-download-option" data-node-id="1002:34">
            <div className="ch-download-option__info" data-node-id="1002:37">
              <strong data-node-id="1002:38">نسخه نصب‌شدنی آیفون</strong>
              <span data-node-id="1002:39">مستقیم از Safari نصب می‌شود؛ بدون اپ‌استور یا فایل نصبی</span>
            </div>
            <a className="ch-download-option__button" href="#install-iphone" data-node-id="1002:35">
              دریافت نسخهٔ آیفون
            </a>
          </div>

          <section id="install-iphone" aria-labelledby="install-iphone-title" className="ch-iphone-install">
            <h2 id="install-iphone-title">نصب چارخونه روی آیفون</h2>
            <ol>
              <li>همین صفحه را در Safari روی آیفون باز کنید.</li>
              <li>از منوی اشتراک‌گذاری، «افزودن به صفحهٔ اصلی» (Add to Home Screen) را بزنید.</li>
              <li>اگر «باز کردن به‌عنوان وب‌اپ» (Open as Web App) را می‌بینید، آن را روشن کنید و «افزودن» (Add) را بزنید.</li>
            </ol>
            <p>پس از نصب، از آیکون چارخونه روی صفحهٔ اصلی گوشی وارد شوید. استفاده از چارخونه به اینترنت نیاز دارد.</p>
          </section>

          <p className="ch-download-content__note" data-node-id="1002:40">
            بعد از نصب، با همان شماره موبایل وارد حساب چارخونه شوید.
          </p>
        </div>

        <div className="ch-app-visual" data-node-id="1002:14">
          <div className="ch-phone-mockup" data-node-id="1002:15">
            <div className="ch-phone-screen" data-node-id="1002:17">
              <BrandLogo source="download-phone" className="ch-phone-screen__logo" />
              <strong data-node-id="1002:19">همراه شما در مسیر قرارداد</strong>
              <span data-node-id="1002:20">اپلیکیشن چارخونه</span>
              <ButtonLink variant="accent" href="/login" className="ch-phone-screen__cta" data-node-id="1002:21">
                شروع با چارخونه
              </ButtonLink>
            </div>
          </div>
        </div>
      </section>
    </main>
  );
}
