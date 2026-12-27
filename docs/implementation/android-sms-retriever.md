# Android SMS Retriever candidate

The previous APK only provided keyboard autofill hints; a real-device test confirmed delivery but no fill. This candidate starts the protected Google SMS Retriever before the issuer sends or resends, accepts only the app-hash-matched Charkhoone template, fills the six boxes, and leaves verification to the existing issuer and explicit confirmation. No SMS permission, logging, new endpoint, or bypass is introduced. Manual entry remains available on devices without compatible Google Play Services.

Required SMS.ir template (the actual enrolled template must be approved and used by the existing OTP transport; do not activate or replace the live template without owner approval):

```
کد ورود شما به چارخونه: {CODE}
char-khoone.ir
<11-character hash of exact APK package and public signing certificate>
```

Per Google, derive the 11-character identifier from the exact package and DER certificate, with the certificate encoded as lower-case hex, SHA-256, first 9 bytes, base64, first 11 characters. Verify message byte length and SMS.ir delivery of the exact hash line. This candidate is not production-signed; do not reuse a hash from an old APK or assume signing keys match. A real device must verify arrival, correct fill, manual submit, valid issuer authorization, expired/wrong code denial, resend, changing phone, manual fallback, and unchanged web/partner flows. No live SMS template change or deployment is included.

References: https://developers.google.com/identity/sms-retriever/verify and https://developers.google.com/identity/sms-retriever/request
