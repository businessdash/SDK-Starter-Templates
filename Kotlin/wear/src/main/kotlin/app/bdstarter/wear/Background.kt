package app.bdstarter.wear

import android.Manifest
import android.annotation.SuppressLint
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import app.bd.AnswerBox
import app.bd.CustomerAlert
import app.bd.QuickAnswer
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.util.concurrent.TimeUnit

private val ONLINE = Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build()

/** An alert that gained a row since is new again. */
fun CustomerAlert.seenKey(): String = "$id@$updatedAt"

/** Looks for new alerts every fifteen minutes, the most often Android allows, and buzzes for each. */
class CheckAlerts(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val alerts = WearBd.model(applicationContext).load() ?: return Result.success()
        val fresh = SeenAlerts(applicationContext).note(alerts.map { it.seenKey() })
        alerts.filter { it.seenKey() in fresh }.forEach { Notices.show(applicationContext, it) }
        return Result.success()
    }

    companion object {
        fun schedule(context: Context) {
            WorkManager.getInstance(context).enqueueUniquePeriodicWork(
                "check-alerts",
                ExistingPeriodicWorkPolicy.KEEP,
                PeriodicWorkRequestBuilder<CheckAlerts>(15, TimeUnit.MINUTES).setConstraints(ONLINE).build(),
            )
        }
    }
}

/** Sends the answers when the app has been closed, or the watch was offline. */
class SendAnswers(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result =
        if (WearBd.model(applicationContext).send(keepTrying = false)) Result.success() else Result.retry()

    companion object {
        fun schedule(context: Context) {
            WorkManager.getInstance(context).enqueueUniqueWork(
                "send-answers",
                ExistingWorkPolicy.APPEND_OR_REPLACE,
                OneTimeWorkRequestBuilder<SendAnswers>()
                    .setInitialDelay(AnswerBox.UNDO_MS, TimeUnit.MILLISECONDS)
                    .setConstraints(ONLINE)
                    .build(),
            )
        }
    }
}

/** Notifications, with the answers that need no time on them. */
object Notices {
    private const val CHANNEL = "alerts"

    /** The answers a notification has room for. */
    fun buttons(alert: CustomerAlert): List<QuickAnswer> =
        if (alert.recordId == null) emptyList()
        else ANSWERS[alert.`object`.name]?.answers.orEmpty().filter { it.time != QuickAnswer.Time.Required }.take(3)

    @SuppressLint("MissingPermission") // Checked on the first line.
    fun show(context: Context, alert: CustomerAlert) {
        if (!allowed(context)) return
        val manager = NotificationManagerCompat.from(context)
        context.getSystemService(NotificationManager::class.java)
            .createNotificationChannel(NotificationChannel(CHANNEL, "Alerts", NotificationManager.IMPORTANCE_HIGH))
        val open = PendingIntent.getActivity(
            context,
            alert.id.hashCode(),
            Intent(context, MainActivity::class.java).putExtra(MainActivity.ALERT, alert.id),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val builder = NotificationCompat.Builder(context, CHANNEL)
            .setSmallIcon(R.drawable.launch_logo)
            .setContentTitle(alert.title)
            .setContentText(alert.body)
            .setContentIntent(open)
            .setAutoCancel(true)
        for (answer in buttons(alert)) {
            val tap = Intent(context, AnswerFromNotice::class.java)
                // Tells one button's intent from the next.
                .setAction("${alert.id}/${answer.id}")
                .putExtra(AnswerFromNotice.ALERT, Json.encodeToString(alert))
                .putExtra(AnswerFromNotice.ANSWER, answer.id)
            builder.addAction(
                0,
                answer.label,
                PendingIntent.getBroadcast(context, 0, tap, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT),
            )
        }
        manager.notify(alert.id, 0, builder.build())
    }

    fun clear(context: Context, alertId: String) = NotificationManagerCompat.from(context).cancel(alertId, 0)

    /** An alert answered here, or read on another device, leaves the watch. */
    fun clearAllBut(context: Context, alerts: List<CustomerAlert>) {
        val open = alerts.mapTo(mutableSetOf()) { it.id }
        context.getSystemService(NotificationManager::class.java).activeNotifications
            .mapNotNull { it.tag }
            .filterNot { it in open }
            .forEach { clear(context, it) }
    }

    fun allowed(context: Context): Boolean = Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU ||
        context.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED
}

/** A tap on a notification's button. */
class AnswerFromNotice : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val alert = runCatching { Json.decodeFromString<CustomerAlert>(intent.getStringExtra(ALERT).orEmpty()) }.getOrNull() ?: return
        val set = ANSWERS[alert.`object`.name] ?: return
        val answer = set.answers.firstOrNull { it.id == intent.getStringExtra(ANSWER) } ?: return
        if (WearBd.model(context).answer(alert, set, answer) != null) Notices.clear(context, alert.id)
    }

    companion object {
        const val ALERT = "alert"
        const val ANSWER = "answer"
    }
}
