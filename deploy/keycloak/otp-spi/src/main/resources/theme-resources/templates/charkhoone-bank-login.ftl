<#ftl output_format="HTML" auto_esc=true>
<#import "charkhoone-bank-layout.ftl" as bank>
<#assign panel=partnerLabel!"بانک">
<@bank.page title=("ورود به پنل " + panel) partner=panel>
  <p class="bank-description">نام کاربری و رمز عبور حساب فعال خود را وارد کنید.</p>
  <#if bankLoginRejected?? && bankLoginRejected>
    <p class="bank-message bank-error" role="alert">ورود انجام نشد. اطلاعات ورود و وضعیت حساب خود را بررسی کنید.</p>
  </#if>
  <form method="post" action="${url.loginAction}" class="bank-form">
    <label for="username">نام کاربری</label>
    <input id="username" name="username" type="text" autocomplete="username" value="${bankUsername!''}" required>
    <label for="password">رمز عبور</label>
    <input id="password" name="password" type="password" autocomplete="current-password" required>
    <#if realm.rememberMe?? && realm.rememberMe>
      <label class="bank-checkbox"><input type="checkbox" name="rememberMe" <#if bankRemember?? && bankRemember>checked</#if>> مرا به خاطر بسپار</label>
    </#if>
    <button class="bank-primary" type="submit">ورود</button>
    <#if realm.resetPasswordAllowed?? && realm.resetPasswordAllowed>
      <a class="bank-link" href="${url.loginResetCredentialsUrl}">رمز عبورم را فراموش کرده‌ام</a>
    </#if>
  </form>
  <#if bankSetupEnabled?? && bankSetupEnabled>
    <div class="bank-divider"></div>
    <p class="bank-description">برای نخستین ورود، اگر حساب شما توسط چارخونه تعریف شده است، رمز عبور شخصی خود را تعیین کنید.</p>
    <form method="post" action="${url.loginAction}" class="bank-form">
      <button class="bank-secondary" type="submit" name="operation" value="staff-initial-password">راه‌اندازی حساب کارکنان و مدیران</button>
    </form>
  </#if>
</@bank.page>
