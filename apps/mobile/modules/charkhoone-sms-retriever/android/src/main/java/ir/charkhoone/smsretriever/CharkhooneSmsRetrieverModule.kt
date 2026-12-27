package ir.charkhoone.smsretriever

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.Build
import android.os.Handler
import android.os.Looper
import com.google.android.gms.auth.api.phone.SmsRetriever
import com.google.android.gms.common.api.CommonStatusCodes
import com.google.android.gms.common.api.Status
import expo.modules.kotlin.Promise
import expo.modules.kotlin.functions.Queues
import expo.modules.kotlin.modules.Module
import expo.modules.kotlin.modules.ModuleDefinition

// Only Google Play Services' protected, app-hash-matched broadcast is accepted.
// No SMS inbox permissions, persistent message storage or code logging.
class CharkhooneSmsRetrieverModule : Module() {
  private var receiver: BroadcastReceiver? = null
  private var registeredContext: Context? = null
  private var listeningId: String? = null

  override fun definition() = ModuleDefinition {
    Name("CharkhooneSmsRetriever")
    Events("onCode")

    AsyncFunction("start") { id: String, promise: Promise ->
      clear()
      val context = appContext.reactContext?.applicationContext
      if (context == null || !id.matches(Regex("[0-9-]{1,60}"))) {
        promise.resolve(false)
      } else {
        listeningId = id
        val listener = object : BroadcastReceiver() {
          override fun onReceive(context: Context?, intent: Intent?) {
            if (intent?.action != SmsRetriever.SMS_RETRIEVED_ACTION || listeningId != id || receiver !== this) return
            @Suppress("DEPRECATION")
            val status = intent.extras?.get(SmsRetriever.EXTRA_STATUS) as? Status
            val code = if (status?.statusCode == CommonStatusCodes.SUCCESS)
              CharkhooneOtpMessage.extract(intent.getStringExtra(SmsRetriever.EXTRA_SMS_MESSAGE))
            else null
            clear()
            if (code != null) sendEvent("onCode", mapOf("id" to id, "code" to code))
          }
        }
        try {
          val filter = IntentFilter(SmsRetriever.SMS_RETRIEVED_ACTION)
          if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            context.registerReceiver(listener, filter, SmsRetriever.SEND_PERMISSION, null, Context.RECEIVER_EXPORTED)
          } else {
            context.registerReceiver(listener, filter, SmsRetriever.SEND_PERMISSION, null)
          }
          receiver = listener
          registeredContext = context
          SmsRetriever.getClient(context).startSmsRetriever()
            .addOnSuccessListener { promise.resolve(listeningId == id) }
            .addOnFailureListener {
              if (listeningId == id) clear()
              promise.resolve(false)
            }
        } catch (_: Exception) {
          if (listeningId == id) clear()
          promise.resolve(false)
        }
      }
    }.runOnQueue(Queues.MAIN)

    AsyncFunction("stop") { id: String ->
      if (listeningId == id) clear()
    }.runOnQueue(Queues.MAIN)

    OnDestroy {
      Handler(Looper.getMainLooper()).post { clear() }
    }
  }

  private fun clear() {
    val old = receiver
    val context = registeredContext
    receiver = null
    registeredContext = null
    listeningId = null
    if (old != null && context != null) {
      try { context.unregisterReceiver(old) } catch (_: IllegalArgumentException) { }
    }
  }
}

internal object CharkhooneOtpMessage {
  // Accept exactly the approved brand + domain + one 6-digit code and an app hash.
  // Normalise only Persian/Arabic decimal digits in the code itself.
  private val format = Regex("^(?:<#>\\s*)?کد ورود شما به چارخونه:[ \\t]*([0-9۰-۹٠-٩]{6})[ \\t]*\\r?\\nchar-khoone\\.ir[ \\t]*\\r?\\n[A-Za-z0-9+/]{11}\\s*$")
  fun extract(message: String?): String? {
    if (message == null || message.length > 200) return null
    val code = format.matchEntire(message.trim())?.groupValues?.get(1) ?: return null
    return code.map { when (it) {
      in '۰'..'۹' -> ('0'.code + it.code - '۰'.code).toChar()
      in '٠'..'٩' -> ('0'.code + it.code - '٠'.code).toChar()
      else -> it
    } }.joinToString("")
  }
}
