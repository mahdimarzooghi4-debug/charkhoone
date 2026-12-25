<#macro otpForm>
<#local customer = otpCustomer?? && otpCustomer>
<#local autoSend = customer && otpAutoSend?? && otpAutoSend && (otpPhase == "start" || otpPhase == "registration-start")>
<div dir="rtl" lang="fa" <#if customer>class="ck-form-area"</#if>>
      <#if otpMessage?has_content && !autoSend><p role="status">${otpMessage}</p></#if>
      <form method="post" action="${url.loginAction}"<#if autoSend> data-otp-auto-send="true"</#if>>
        <#if otpPhase == "phone">
          <label for="otp-mobile">شماره موبایل</label>
          <input id="otp-mobile" name="mobile" type="tel" inputmode="numeric" autocomplete="tel-national" maxlength="11" required />
          <button type="submit" name="operation" value="identify"><#if customer>دریافت کد تأیید<#else>ادامه</#if></button>
          <#if recoveryEnabled?? && recoveryEnabled>
            <button type="submit" name="operation" value="recover">رمز عبورم را فراموش کرده‌ام</button>
          </#if>
          <#if registrationEnabled?? && registrationEnabled>
            <button type="submit" name="operation" value="register" formnovalidate>ثبت‌نام مالک یا مستأجر</button>
          </#if>
          <#if staffInitialPasswordEnabled?? && staffInitialPasswordEnabled>
            <button type="submit" name="operation" value="staff-initial-password" formnovalidate>راه‌اندازی حساب کارکنان و مدیران</button>
          </#if>
        <#elseif otpPhase == "staff-phone">
          <label for="staff-username">نام کاربری ثبت‌شده</label>
          <input id="staff-username" name="username" type="text" autocomplete="username" maxlength="120" required />
          <label for="staff-mobile">شماره موبایل ثبت‌شده</label>
          <input id="staff-mobile" name="mobile" type="tel" inputmode="numeric" autocomplete="tel-national" maxlength="11" required />
          <button type="submit" name="operation" value="identify">ادامه</button>
        <#elseif otpPhase == "staff-start">
          <button type="submit" name="operation" value="send">ارسال کد تأیید شماره</button>
        <#elseif otpPhase == "staff-code">
          <label for="staff-code">رمز یک‌بارمصرف</label>
          <input id="staff-code" name="code" type="text" inputmode="numeric" autocomplete="one-time-code" maxlength="6" />
          <button type="submit" name="operation" value="verify">تأیید کد</button>
          <button type="submit" name="operation" value="resend" formnovalidate>ارسال مجدد</button>
        <#elseif otpPhase == "staff-verified">
          <p id="staff-proof-verified" role="status">شماره موبایل تأیید شد. حساب هنوز فعال نیست.</p>
          <label for="staff-password-new">رمز عبور شخصی</label>
          <input id="staff-password-new" name="password-new" type="password" autocomplete="new-password" required />
          <label for="staff-password-confirm">تکرار رمز عبور</label>
          <input id="staff-password-confirm" name="password-confirm" type="password" autocomplete="new-password" required />
          <button type="submit" name="operation" value="set-password">ثبت رمز عبور</button>
        <#elseif otpPhase == "staff-password-written">
          <p>درخواست تعیین رمز ثبت شد. برای بررسی نتیجه ادامه دهید.</p>
          <button type="submit" name="operation" value="finish-password">بررسی نتیجه</button>
        <#elseif otpPhase == "staff-password-confirmed">
          <p id="staff-password-confirmed" role="status">رمز عبور ثبت شد. حساب هنوز فعال نیست.</p>
        <#elseif otpPhase == "start">
          <#if autoSend>
            <p class="ck-progress" role="status" data-otp-progress>برای دریافت کد تأیید ادامه دهید.</p>
            <button type="submit" name="operation" value="send" data-otp-send-button>دریافت کد تأیید</button>
          <#elseif recoveryMode?? && recoveryMode>
            <p><#if customer>برای دریافت کد بازیابی اقدام کنید.<#else>در صورت امکان، کد بازیابی به شماره ثبت‌شده ارسال می‌شود.</#if></p>
            <button type="submit" name="operation" value="send">ارسال کد بازیابی</button>
          <#else>
            <p><#if customer>برای دریافت کد تأیید اقدام کنید.<#else>در صورت امکان، کد ورود به شماره ثبت‌شده ارسال می‌شود.</#if></p>
            <button type="submit" name="operation" value="send"><#if customer>دریافت کد تأیید<#else>ارسال کد ورود</#if></button>
          </#if>
        <#elseif otpPhase == "code">
          <label for="otp-code"><#if customer>کد تأیید ۶ رقمی<#else>رمز یک‌بارمصرف</#if></label>
          <input id="otp-code" name="code" type="text" inputmode="numeric" autocomplete="one-time-code" maxlength="6" />
          <button type="submit" name="operation" value="verify">تأیید کد</button>
          <button type="submit" name="operation" value="resend" formnovalidate>ارسال مجدد</button>
        <#elseif otpPhase == "resend">
          <button type="submit" name="operation" value="resend" formnovalidate>ارسال مجدد</button>
        <#elseif otpPhase == "registration-phone">
          <label for="registration-mobile">شماره موبایل</label>
          <input id="registration-mobile" name="mobile" type="tel" inputmode="numeric" autocomplete="tel-national" maxlength="11" required />
          <button type="submit" name="operation" value="identify"><#if customer>دریافت کد تأیید<#else>ادامه</#if></button>
        <#elseif otpPhase == "registration-start">
          <#if autoSend>
            <p class="ck-progress" role="status" data-otp-progress>برای دریافت کد تأیید ادامه دهید.</p>
            <button type="submit" name="operation" value="send" data-otp-send-button>دریافت کد تأیید</button>
          <#else>
            <button type="submit" name="operation" value="send">ارسال کد ثبت‌نام</button>
          </#if>
        <#elseif otpPhase == "registration-code">
          <label for="registration-code"><#if customer>کد تأیید ۶ رقمی<#else>رمز یک‌بارمصرف</#if></label>
          <input id="registration-code" name="code" type="text" inputmode="numeric" autocomplete="one-time-code" maxlength="6" />
          <button type="submit" name="operation" value="verify">تأیید کد و ثبت‌نام</button>
          <button type="submit" name="operation" value="resend" formnovalidate>ارسال مجدد</button>
        <#elseif otpPhase == "registration-resend">
          <button type="submit" name="operation" value="resend" formnovalidate>ارسال مجدد</button>
        <#elseif otpPhase == "registration-created">
          <p>شماره شما تأیید شد. برای پایان ثبت‌نام ادامه دهید.</p>
          <button type="submit" name="operation" value="finish">پایان ثبت‌نام</button>
        </#if>
      </form>
    </div>
</#macro>
<#if otpCustomer?? && otpCustomer>
<!doctype html>
<html lang="fa" dir="rtl">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>چارخونه | ورود و ثبت‌نام</title>
  <link rel="preload" href="${url.resourcesPath}/charkhoone-otp/Vazirmatn.woff2" as="font" type="font/woff2" crossorigin="anonymous">
  <link rel="stylesheet" href="${url.resourcesPath}/charkhoone-otp/customer.css">
  <#if otpAutoSend?? && otpAutoSend && (otpPhase == "start" || otpPhase == "registration-start")>
    <script defer src="${url.resourcesPath}/charkhoone-otp/auto-send.js"></script>
  </#if>
</head>
<body>
  <main class="ck-page">
    <div class="ck-split">
      <section class="ck-showcase">
        <p>چارخونه</p>
        <h2>همراه مالک، حامی مستأجر</h2>
        <p>چارخونه مسیر قرارداد، تأمین مالی مستأجر و تسویه مالک را در یک تجربه یکپارچه و شفاف کنار هم قرار می‌دهد.</p>
      </section>
      <div class="ck-panel">
        <div class="ck-logo"><img src="${url.resourcesPath}/charkhoone-otp/wordmark.png" width="1616" height="388" alt="چارخونه – همراه مالک، حامی مستأجر"></div>
        <section class="ck-card" aria-labelledby="ck-heading">
          <h1 id="ck-heading"><#if otpPhase == "error">ورود انجام نشد<#elseif otpPhase == "code" || otpPhase == "resend" || otpPhase == "registration-code" || otpPhase == "registration-resend">تأیید شماره موبایل<#elseif otpAutoSend?? && otpAutoSend && (otpPhase == "start" || otpPhase == "registration-start")>دریافت کد تأیید<#elseif otpPhase?starts_with("registration-")>ثبت‌نام با شماره موبایل<#else>ورود به چارخونه</#if></h1>
          <#if otpPhase == "error">
            <p role="alert">درخواست احراز هویت انجام نشد. لطفاً از صفحه ورود دوباره تلاش کنید.</p>
          <#else>
            <@otpForm/>
          </#if>
        </section>
      </div>
    </div>
  </main>
</body>
</html>
<#else>
  <#import "template.ftl" as layout>
  <@layout.registrationLayout displayMessage=false; section>
    <#if section = "header"><#if otpPhase?starts_with("registration-")>ثبت‌نام با شماره موبایل<#elseif otpPhase?starts_with("staff-")>تأیید شماره کارکنان و مدیران<#else>ورود با رمز یک‌بارمصرف</#if>
    <#elseif section = "form"><@otpForm/>
    </#if>
  </@layout.registrationLayout>
</#if>
