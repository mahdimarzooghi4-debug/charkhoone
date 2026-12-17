<#import "template.ftl" as layout>
<@layout.registrationLayout displayMessage=false; section>
  <#if section = "header">ورود با رمز یک‌بارمصرف
  <#elseif section = "form">
    <div dir="rtl" lang="fa">
      <#if otpMessage?has_content><p role="status">${otpMessage}</p></#if>
      <form method="post" action="${url.loginAction}">
        <#if otpPhase == "phone">
          <label for="otp-mobile">شماره موبایل</label>
          <input id="otp-mobile" name="mobile" type="tel" inputmode="numeric" autocomplete="tel-national" maxlength="11" required />
          <button type="submit" name="operation" value="identify">ادامه</button>
        <#elseif otpPhase == "start">
          <p>در صورت امکان، کد ورود به شماره ثبت‌شده ارسال می‌شود.</p>
          <button type="submit" name="operation" value="send">ارسال کد ورود</button>
        <#elseif otpPhase == "code">
          <label for="otp-code">رمز یک‌بارمصرف</label>
          <input id="otp-code" name="code" type="text" inputmode="numeric" autocomplete="one-time-code" maxlength="6" />
          <button type="submit" name="operation" value="verify">تأیید کد</button>
          <button type="submit" name="operation" value="resend">ارسال مجدد</button>
        <#elseif otpPhase == "resend">
          <button type="submit" name="operation" value="resend">ارسال مجدد</button>
        </#if>
      </form>
    </div>
  </#if>
</@layout.registrationLayout>
