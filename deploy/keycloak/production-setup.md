# هویت مستقل چارخونه

این بسته یک Keycloak و PostgreSQL مستقل برای چارخونه ایجاد می‌کند. پایگاه داده، volume و شبکهٔ داخلی آن با ماه و دیتابیس عملیاتی چارخونه مشترک نیست. فقط اتصال شبکهٔ ورودی با نام `charkhoone_edge` برای gateway فعلی قابل استفاده است؛ در جابه‌جایی به سرور مستقل، نام شبکه را عوض کنید و gateway چارخونه را همان‌جا مستقر کنید.

## مرز این بسته

- Keycloak فقط روی شبکهٔ Docker در دسترس است و هیچ پورتی روی میزبان منتشر نمی‌کند.
- PostgreSQL فقط روی شبکهٔ داخلی هویت است و port mapping ندارد.
- داده‌ها در volume پایدار `charkhoone-identity-postgres` می‌مانند.
- bootstrap admin برای عملیات خود Keycloak است؛ با نقش `platform-admin` در برنامه یکی نیست.
- این بسته به‌تنهایی ورود برنامه، OTP یا پیامک را فعال نمی‌کند. مسیر API مدیریت کاربران در مخزن چارخونه آماده شده، اما تا تنظیم OIDC، service account و credential delivery عملیاتی نیست. realm آزمایشی موجود را روی کاربران واقعی import نکنید.
- پیش از استفادهٔ عملیاتی باید gateway دامنهٔ `auth.char-khoone.ir` به alias داخلی `charkhoone-identity:8080` وصل شود. نمونهٔ محدودکننده در `Caddyfile.fragment` مسیرهای مدیریتی و realm master را از اینترنت می‌بندد؛ عملیات هویت از داخل سرور انجام می‌شود. در VPS فعلی gateway مشترک است؛ منبع و دادهٔ هویت همچنان مستقل می‌مانند. هیچ تغییر یا PR در مخزن ماه لازم نیست.
- دامنه باید با TLS به gateway برسد و proxy باید `Host` و `X-Forwarded-Proto: https` را حفظ کند. مسیرهای کنسول مدیریت Keycloak را برای اینترنت عمومی باز نگذارید.

## آماده‌سازی فایل اسرار

فایل نمونه را بیرون از مخزن کپی کنید و مقدارهای یکتا و محرمانه بگذارید:

```sh
install -d -m 700 /etc/charkhoone/identity
install -m 600 /dev/null /etc/charkhoone/identity/identity.env
```

سپس محتوای `identity.env.example` را در فایل بالا کپی کنید، برای image Keycloak digest کامل و تأییدشدهٔ مخزن رسمی را جایگزین کنید، و رمز پایگاه داده و bootstrap را با مقادیر تصادفیِ جداگانه عوض کنید. هیچ رمز واقعی را در Git، چت یا command history قرار ندهید. نام کاربری/رمز bootstrap فقط برای اولین ایجاد master realm است؛ پس از ساخت حساب عملیات، دو مقدار bootstrap را از فایل اسرار حذف کنید. Compose پس از حذف آن‌ها همچنان بالا می‌آید.

## راه‌اندازی سرویس هویت

روی سرور، بعد از checkout همین نسخهٔ مخزن چارخونه و پس از آماده بودن شبکهٔ gateway:

```sh
docker compose \
  --env-file /etc/charkhoone/identity/identity.env \
  -f /opt/charkhoone/deploy/keycloak/compose.identity.yaml \
  config --quiet
```

اگر بررسی پیکربندی موفق بود، سرویس را بسازید و وضعیتش را ببینید:

```sh
docker compose \
  --env-file /etc/charkhoone/identity/identity.env \
  -f /opt/charkhoone/deploy/keycloak/compose.identity.yaml \
  up -d

docker compose \
  --env-file /etc/charkhoone/identity/identity.env \
  -f /opt/charkhoone/deploy/keycloak/compose.identity.yaml \
  ps
```

این مرحله شبکهٔ خصوصی API مدیریت کاربران را نیز می‌سازد. سرویس هویت را پیش از compose برنامه بالا بیاورید تا شبکهٔ `charkhoone-identity-admin-api` هنگام استقرار API موجود باشد. راه‌اندازی service account فقط طبق `docs/implementation/keycloak-user-management-v1.md` انجام شود.

تنظیمات proxy/gateway باید قبل از اعلام آمادگی login مستقر و از داخل شبکهٔ gateway بررسی شود. سپس discovery را از بیرون بررسی کنید:

```
https://auth.char-khoone.ir/realms/master/.well-known/openid-configuration
```

پاسخ باید JSON و issuer آن دقیقاً `https://auth.char-khoone.ir/realms/master` باشد. پاسخ 404، TLS error یا issuer متفاوت یعنی هنوز به مرحلهٔ اتصال API نروید. مسیر master از سمت عمومی بسته است؛ برای آزمون ابتدایی discovery را داخل شبکهٔ Docker از خود gateway انجام دهید یا از مسیر عمومی یک realm عملیاتی را پس از ساخت آن بررسی کنید.

## تعریف ادمین برنامه

بعد از بالا آمدن سرویس، realm عملیاتی `charkhoone` را جدا از `master` بسازید. برای ورود پنل، client محرمانهٔ `charkhoone-admin-web` از نوع OIDC با Standard Flow و callback دقیق `https://char-khoone.ir/oauth2/callback` بسازید؛ secret فقط در فایل محیط سرور با نام `CHARKHOONE_ADMIN_WEB_CLIENT_SECRET` قرار بگیرد. به dedicated scope کلاینت یک Audience mapper اضافه کنید: `Included Custom Audience=charkhoone-api`، **Add to access token روشن** و **Add to ID token خاموش**. نقش `platform-admin` فقط نقش برنامه است و هیچ مجوز `realm-management` نمی‌گیرد. ادمین اصلی برنامه باید از مسیر کنترل‌شدهٔ Keycloak ساخته شود و نقش `platform-admin` را بگیرد.

زمان نشست را در سطح کلاینت `charkhoone-admin-web` تنظیم کنید: `client.session.idle.timeout=86400` و `client.session.max.lifespan=86400`. سیاست نشست realm را برای محدود کردن اپلیکیشن موبایل تغییر ندهید. Access Token پنج دقیقه اعتبار دارد؛ OAuth2 Proxy با Redis اختصاصی و کوکی ۲۴ ساعته، نشست را هر دو دقیقه هنگام درخواست تمدید می‌کند. دستورالعمل و آزمون‌های باقی‌مانده در [راهنمای نشست ادمین](../../docs/operations/admin-session-release-v1.md) ثبت شده‌اند. secret کوکی را با `openssl rand -base64 32` بسازید و به فرمت base64url تبدیل کنید؛ هر دو secret فقط داخل فایل محیط سرور باشند. تا وقتی shared HTTPS gateway مسیرهای `/oauth2/*` و `/admin*` را به Nginx انتشار چارخونه وصل نکرده و ورود واقعی بررسی نشده، پنل مدیریت کاربران عملیاتی نیست.

## انتقال بعدی به سرور جدا

پیش از انتقال، بکاپ PostgreSQL را با روش dump/restore مصوب بگیرید؛ volume را تنها منبع بکاپ تلقی نکنید. روی سرور مقصد ابتدا شبکهٔ ورودی چارخونه و TLS را بسازید، سپس DB و Keycloak را با همان نسخه و تنظیمات بالا بیاورید، صحت discovery و login را بررسی کنید و در پایان DNS/gateway را جابه‌جا کنید. volume را حذف نکنید و `start --import-realm` را روی realm دارای کاربران اجرا نکنید.

## Controlled theme packaging (candidate only)

The 12 committed assets are captured from the live server and pinned in `deploy/keycloak/themes/charkhoone-login/SHA256SUMS`. The remaining three exact WOFF2 assets originated from the deployed Web build (Next.js `next/font/google`, Vazirmatn). The operator must establish the exact build provenance and applicable license/notices before provisioning; no fonts are distributed by this repository change. A changed build is not assumed to produce the same bytes.

From the approved checkout run `python3 scripts/release/verify-keycloak-theme.py --source`. To assemble a **new** external directory, supply an approved, already available font directory (no downloading or regeneration by the script):

```sh
python3 scripts/release/verify-keycloak-theme.py --prepare /opt/charkhoone/runtime/themes/charkhoone-login-APPROVED-SHA --font-dir /path/to/approved/font-directory
python3 scripts/release/verify-keycloak-theme.py --runtime-root /opt/charkhoone/runtime/themes/charkhoone-login-APPROVED-SHA
````

Replace APPROVED-SHA with the exact approved release SHA. The runtime parent must exist, be operator-controlled and not writable by the container; maintain readable directory traversal and file modes. For the existing live directory, verify it in place using --runtime-root; do not overwrite or recreate it. No secrets belong in the theme. A missing, extra, changed or symlinked asset blocks the verifier. These checks are mandatory operator preflight, not automatic Compose enforcement of hashes or a license grant.

Set CHARKHOONE_LOGIN_THEME_PATH to that verified absolute directory in the private identity env and add `-f deploy/keycloak/compose.identity.theme.yaml` AFTER the base identity Compose file for every identity command using this opt-in configuration. Run config --quiet before any approved release. The override mounts only the theme read-only with create_host_path disabled, leaving the base stack unchanged. Do not select or change a realm theme, restart Keycloak, import a realm or deploy without explicit approval; record the existing realm theme before any eventual change. Verify the exact Keycloak version, template compatibility, license notices, browser login/error/required-action flows and client isolation. Rollback uses the prior verified theme path and prior realm setting, never deletes the identity database.
