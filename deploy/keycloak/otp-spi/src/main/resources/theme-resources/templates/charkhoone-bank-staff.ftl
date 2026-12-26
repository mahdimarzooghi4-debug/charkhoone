<#ftl output_format="HTML" auto_esc=true>
<#import "charkhoone-bank-layout.ftl" as bank>
<#assign step=1>
<#assign title="راه‌اندازی حساب">
<#if otpPhase == "staff-start" || otpPhase == "staff-code">
  <#assign step=2><#assign title="تأیید شماره موبایل">
<#elseif otpPhase == "staff-verified">
  <#assign step=3><#assign title="تعیین رمز عبور شخصی">
<#elseif otpPhase == "staff-password-written" || otpPhase == "staff-password-confirmed">
  <#assign step=4><#assign title="نتیجه راه‌اندازی حساب">
</#if>
<@bank.page title=title step=step partner=(partnerLabel!"بانک")>
  <#if otpMessage?has_content>
    <p class="bank-message" role="status"><#if otpPhase == "staff-code" && otpMessage == "در صورت امکان، کد تأیید ارسال می‌شود.">درخواست ارسال کد تأیید ثبت شد. کد دریافتی را وارد کنید.<#else>${otpMessage}</#if></p>
  </#if>
  <#if otpPhase == "staff-password-confirmed">
    <div class="bank-result" role="status" id="staff-password-confirmed">
      <span class="bank-check" aria-hidden="true">✓</span>
      <h2>رمز عبور ثبت شد</h2>
      <p>حساب شما هنوز فعال نیست. پس از بررسی و فعال‌سازی توسط مدیریت مرکزی چارخونه می‌توانید با نام کاربری و رمز عبور وارد شوید.</p>
    </div>
  <#else>
    <form method="post" action="${url.loginAction}" class="bank-form">
      <#if otpPhase == "staff-phone">
        <p class="bank-description">نام کاربری و شماره موبایل ثبت‌شده را وارد کنید.</p>
        <label for="staff-username">نام کاربری ثبت‌شده</label>
        <input id="staff-username" name="username" type="text" autocomplete="username" maxlength="120" required>
        <label for="staff-mobile">شماره موبایل ثبت‌شده</label>
        <input id="staff-mobile" name="mobile" type="tel" inputmode="numeric" autocomplete="tel-national" minlength="11" maxlength="11" placeholder="۰۹۱۲۳۴۵۶۷۸۹" required>
        <button class="bank-primary" type="submit" name="operation" value="identify">ادامه</button>
      <#elseif otpPhase == "staff-start">
        <p class="bank-description">برای تأیید شماره ثبت‌شده، درخواست ارسال کد یک‌بارمصرف بدهید.</p>
        <button class="bank-primary" type="submit" name="operation" value="send">دریافت کد تأیید</button>
      <#elseif otpPhase == "staff-code">
        <label for="staff-code">کد تأیید ۶ رقمی</label>
        <input id="staff-code" name="code" type="text" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required>
        <button class="bank-primary" type="submit" name="operation" value="verify">تأیید کد</button>
        <button class="bank-secondary" type="submit" name="operation" value="resend" formnovalidate>ارسال مجدد کد</button>
      <#elseif otpPhase == "staff-verified">
        <p class="bank-message" role="status" id="staff-proof-verified">شماره موبایل تأیید شد. حساب هنوز فعال نیست.</p>
        <label for="staff-password-new">رمز عبور شخصی</label>
        <input id="staff-password-new" name="password-new" type="password" autocomplete="new-password" required>
        <label for="staff-password-confirm">تکرار رمز عبور</label>
        <input id="staff-password-confirm" name="password-confirm" type="password" autocomplete="new-password" required>
        <button class="bank-primary" type="submit" name="operation" value="set-password">ثبت رمز عبور</button>
      <#elseif otpPhase == "staff-password-written">
        <p class="bank-description">درخواست تعیین رمز ثبت شد. برای بررسی نتیجه ادامه دهید.</p>
        <button class="bank-primary" type="submit" name="operation" value="finish-password">بررسی نتیجه</button>
      <#else>
        <p class="bank-message bank-error" role="alert">درخواست راه‌اندازی انجام نشد. از صفحه ورود مجدداً تلاش کنید.</p>
      </#if>
    </form>
  </#if>
</@bank.page>
