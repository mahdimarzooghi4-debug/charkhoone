package ir.charkhoone.smsretriever

import org.junit.Assert.*
import org.junit.Test

class CharkhooneOtpMessageTest {
  @Test fun exactTemplateOnly() {
    val prefix = "کد ورود شما به چارخونه: "
    val suffix = "\nchar-khoone.ir\nAbCdEfGhI+/"

    assertEquals("123456", CharkhooneOtpMessage.extract(prefix + "۱۲۳٤۵۶" + suffix))
    assertEquals("123456", CharkhooneOtpMessage.extract("<#> " + prefix + "123456" + suffix))
    assertNull(CharkhooneOtpMessage.extract(prefix + "123456\nchar-khoone.ir"))
    assertNull(CharkhooneOtpMessage.extract("wrong " + prefix + "123456" + suffix))
    assertNull(CharkhooneOtpMessage.extract(prefix + "1234567" + suffix))
    assertNull(CharkhooneOtpMessage.extract(prefix + "123456" + suffix + "\n123456"))
    assertNull(CharkhooneOtpMessage.extract(prefix + "123456\nother.ir\nAbCdEfGhI+/"))
  }
}
