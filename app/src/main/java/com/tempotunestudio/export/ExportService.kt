package com.tempotunestudio.export

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.ClipData
import android.content.ContentResolver
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.Uri
import android.os.Build
import android.os.IBinder
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import com.tempotunestudio.MainActivity
import com.tempotunestudio.R
import com.tempotunestudio.processing.ProcessingState
import com.tempotunestudio.processing.VideoProcessor
import com.tempotunestudio.utils.FileUtils
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import java.io.File

/** Runs one export at a time in the foreground, with a progress notification. */
class ExportService : Service() {

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var job: Job? = null
    private var lastStartId = 0

    private val notificationManager
        get() = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        lastStartId = startId
        when (intent?.action) {
            ACTION_START -> {
                createChannel()
                showInForeground(progressNotification(0, getString(R.string.export_starting)))
                if (job?.isActive != true) startExport(intent.toRequest())
            }
            ACTION_CANCEL -> {
                val running = job
                if (running?.isActive == true) running.cancel() else stopSelf(startId)
            }
            else -> stopSelf(startId)
        }
        return START_NOT_STICKY
    }

    private fun startExport(request: ExportRequest) {
        notificationManager.cancel(RESULT_ID)
        job = scope.launch {
            var workingFile: File? = null
            try {
                val outputPath = VideoProcessor(applicationContext).processVideo(
                    inputPath = request.source,
                    tempo = request.tempo,
                    pitchSemitones = request.pitchSemitones,
                    format = request.format,
                    onProgress = { progress, message -> report(request, progress, message) }
                )
                workingFile = File(outputPath)
                report(request, 95, getString(R.string.export_saving))
                val uri = FileUtils.saveToMedia(applicationContext, outputPath, request.format)
                finish(request, ProcessingState.Success(uri, request.format))
            } catch (e: CancellationException) {
                // A timeout has already reported its own error
                if (ExportManager.isRunning) ExportManager.clear()
                throw e
            } catch (e: Exception) {
                Log.e(TAG, "Export failed", e)
                finish(request, ProcessingState.Error(getString(R.string.error_export_failed)))
            } finally {
                workingFile?.delete()
                ServiceCompat.stopForeground(this@ExportService, ServiceCompat.STOP_FOREGROUND_REMOVE)
                // Keeps the service alive if another export was requested meanwhile
                stopSelf(lastStartId)
            }
        }
    }

    private fun report(request: ExportRequest, progress: Int, message: String) {
        ExportManager.update(request.source, ProcessingState.Processing(progress, message))
        notificationManager.notify(PROGRESS_ID, progressNotification(progress, message))
    }

    private fun finish(request: ExportRequest, state: ProcessingState) {
        ExportManager.update(request.source, state)
        // An editor on screen shows the result itself
        if (ExportManager.visibleSource != request.source) {
            notificationManager.notify(RESULT_ID, resultNotification(state))
        }
    }

    /** Android 15 and later limit how long a background export may run. */
    override fun onTimeout(startId: Int, fgsType: Int) {
        val source = ExportManager.status.value?.source
        if (source != null && ExportManager.isRunning) {
            val state = ProcessingState.Error(getString(R.string.error_export_timeout))
            ExportManager.update(source, state)
            notificationManager.notify(RESULT_ID, resultNotification(state))
        }
        job?.cancel()
        stopSelf()
    }

    override fun onDestroy() {
        scope.cancel()
        super.onDestroy()
    }

    /**
     * Calls the platform directly: ServiceCompat in androidx.core 1.13 drops the
     * media processing type, which crashes the app on Android 15 and later.
     */
    private fun showInForeground(notification: Notification) {
        when {
            Build.VERSION.SDK_INT >= 35 -> startForeground(
                PROGRESS_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROCESSING
            )
            Build.VERSION.SDK_INT >= 29 -> startForeground(
                PROGRESS_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC
            )
            else -> startForeground(PROGRESS_ID, notification)
        }
    }

    private fun createChannel() {
        if (Build.VERSION.SDK_INT >= 26) {
            notificationManager.createNotificationChannel(
                NotificationChannel(
                    CHANNEL_ID, getString(R.string.export_channel), NotificationManager.IMPORTANCE_LOW
                )
            )
        }
    }

    private fun openAppIntent(): PendingIntent = PendingIntent.getActivity(
        this, 0,
        Intent(this, MainActivity::class.java)
            .setAction(Intent.ACTION_MAIN)
            .addCategory(Intent.CATEGORY_LAUNCHER)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
    )

    private fun progressNotification(progress: Int, message: String): Notification =
        NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(getString(R.string.export_notification_title))
            .setContentText(message)
            .setProgress(100, progress, progress == 0)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setContentIntent(openAppIntent())
            .addAction(
                0, getString(R.string.btn_cancel_export),
                PendingIntent.getService(
                    this, 1, cancelIntent(this),
                    PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
                )
            )
            .build()

    private fun resultNotification(state: ProcessingState): Notification {
        val builder = NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_notification)
            .setAutoCancel(true)
        if (state is ProcessingState.Success) {
            builder.setContentTitle(getString(R.string.export_complete))
                .setContentText(
                    getString(
                        when (state.format) {
                            ExportFormat.VIDEO -> R.string.export_tap_to_open_video
                            ExportFormat.AUDIO -> R.string.export_tap_to_open_audio
                        }
                    )
                )
                .setContentIntent(
                    PendingIntent.getActivity(
                        this, 2, FileUtils.buildViewIntent(state.outputUri, state.format),
                        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
                    )
                )
        } else {
            builder.setContentTitle(getString(R.string.export_failed))
                .setContentText((state as? ProcessingState.Error)?.message)
                .setContentIntent(openAppIntent())
        }
        return builder.build()
    }

    private fun Intent.toRequest() = ExportRequest(
        source = getStringExtra(EXTRA_SOURCE)!!,
        tempo = getFloatExtra(EXTRA_TEMPO, 1f),
        pitchSemitones = getFloatExtra(EXTRA_PITCH, 0f),
        format = ExportFormat.valueOf(getStringExtra(EXTRA_FORMAT)!!)
    )

    companion object {
        private const val TAG = "ExportService"
        private const val CHANNEL_ID = "exports"
        private const val PROGRESS_ID = 1
        private const val RESULT_ID = 2
        private const val ACTION_START = "com.tempotunestudio.export.START"
        private const val ACTION_CANCEL = "com.tempotunestudio.export.CANCEL"
        private const val EXTRA_SOURCE = "source"
        private const val EXTRA_TEMPO = "tempo"
        private const val EXTRA_PITCH = "pitch"
        private const val EXTRA_FORMAT = "format"

        fun startIntent(context: Context, request: ExportRequest): Intent =
            Intent(context, ExportService::class.java)
                .setAction(ACTION_START)
                .putExtra(EXTRA_SOURCE, request.source)
                .putExtra(EXTRA_TEMPO, request.tempo)
                .putExtra(EXTRA_PITCH, request.pitchSemitones)
                .putExtra(EXTRA_FORMAT, request.format.name)
                .apply {
                    // Access to a shared or picked file normally ends when the app's screen
                    // closes, so hand it to the service for as long as the export runs
                    val uri = Uri.parse(request.source)
                    if (uri.scheme == ContentResolver.SCHEME_CONTENT) {
                        clipData = ClipData.newRawUri(null, uri)
                        addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                    }
                }

        fun cancelIntent(context: Context): Intent =
            Intent(context, ExportService::class.java).setAction(ACTION_CANCEL)
    }
}
