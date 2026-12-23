package com.tempotunestudio.export

import android.content.Context
import androidx.core.content.ContextCompat
import com.tempotunestudio.processing.ProcessingState
import com.tempotunestudio.processing.VideoProcessor
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/** What to export. [source] is the Uri string of the input media. */
data class ExportRequest(
    val source: String,
    val tempo: Float,
    val pitchSemitones: Float,
    val format: ExportFormat
)

data class ExportStatus(val source: String, val state: ProcessingState)

/**
 * Holds the state of the current export for the whole app, so that it outlives the editor
 * screen. [ExportService] does the work. Use from the main thread.
 */
object ExportManager {

    private val _status = MutableStateFlow<ExportStatus?>(null)

    /** The running export, or the last result nobody has seen yet. */
    val status: StateFlow<ExportStatus?> = _status.asStateFlow()

    val isRunning: Boolean
        get() = _status.value?.state is ProcessingState.Processing

    /** Source shown by an editor that is on screen, which reports the result itself. */
    var visibleSource: String? = null

    /** Returns false if another export is still running. */
    fun start(context: Context, request: ExportRequest, startingMessage: String): Boolean {
        if (isRunning) return false
        update(request.source, ProcessingState.Processing(0, startingMessage))
        try {
            ContextCompat.startForegroundService(context, ExportService.startIntent(context, request))
        } catch (e: RuntimeException) {
            _status.value = null
            throw e
        }
        return true
    }

    fun cancel(context: Context) {
        if (isRunning) context.startService(ExportService.cancelIntent(context))
    }

    fun update(source: String, state: ProcessingState) {
        _status.value = ExportStatus(source, state)
    }

    /** Forgets a finished or cancelled export. */
    fun clear() {
        _status.value = null
    }

    /** Forgets the result for [source] once the user has seen it. */
    fun consumeResult(source: String?) {
        if (!isRunning && _status.value?.source == source) clear()
    }

    /** Deletes downloads that nothing needs any more. */
    fun clearCacheIfIdle(context: Context) {
        if (!isRunning) VideoProcessor(context).clearCache()
    }
}
