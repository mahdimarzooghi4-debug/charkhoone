<#ftl output_format="HTML" auto_esc=true>
<#macro page title step=0 partner="بانک">
<!doctype html>
<html lang="fa" dir="rtl">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>چارخونه | ${title}</title>
  <link rel="preload" href="${url.resourcesPath}/charkhoone-otp/Vazirmatn.woff2" as="font" type="font/woff2" crossorigin="anonymous">
  <link rel="stylesheet" href="${url.resourcesPath}/charkhoone-otp/bank.css?v=1">
  <#if step gt 0><script defer src="${url.resourcesPath}/charkhoone-otp/bank-digits.js?v=1"></script></#if>
</head>
<body>
  <main class="bank-login">
    <aside class="bank-brand">
      <div class="bank-brand-inner">
        <img src="${url.resourcesPath}/charkhoone-otp/wordmark.png" width="1616" height="388" alt="چارخونه – همراه مالک، حامی مستأجر">
        <p class="bank-kicker">پنل ${partner}</p>
        <h2>ورود امن کارکنان و مدیران ${partner}</h2>
        <p>دسترسی به پنل ${partner} فقط برای حساب‌های فعال و دارای مجوز است.</p>
      </div>
    </aside>
    <div class="bank-content">
      <section class="bank-card" aria-labelledby="bank-heading">
        <div class="bank-card-heading">
          <p class="bank-kicker">چارخونه | پنل ${partner}</p>
          <h1 id="bank-heading">${title}</h1>
        </div>
        <#if step gt 0>
          <nav aria-label="مراحل راه‌اندازی" class="bank-steps">
            <#list ["مشخصات", "تأیید شماره", "رمز عبور", "نتیجه"] as item>
              <span <#if item?index + 1 == step>aria-current="step"</#if>><span class="bank-step-number">${["۱","۲","۳","۴"][item?index]}</span><span>${item}</span></span>
            </#list>
          </nav>
        </#if>
        <#nested>
      </section>
      <p class="bank-footer">همراه مالک، حامی مستأجر</p>
    </div>
  </main>
</body>
</html>
</#macro>
