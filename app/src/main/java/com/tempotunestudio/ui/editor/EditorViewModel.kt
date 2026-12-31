package com.tempotunestudio.ui.editor

import android.app.Application
import android.net.Uri
import android.util.Log
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.tempotunestudio.R
import com.tempotunestudio.export.ExportFormat
import com.tempotunestudio.export.ExportManager
import com.tempotunestudio.export.ExportRequest
import com.tempotunestudio.export.ExportStatus
import com.tempotunestudio.processing.MediaValidator
import com.tempotunestudio.processing.ProcessingState
import com.tempotunestudio.processing.VideoProcessor
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import kotlin.math.roundToInt

class EditorViewModel(private val app: Application) : AndroidViewModel(app) {

    private val processor = VideoProcessor(app)

    private val _localVideoPath = MutableStateFlow<String?>(null)
    val localVideoPath: StateFlow<String?> = _localVideoPath.asStateFlow()

    private val _pitch = MutableStateFlow(0f)   // semitones, -12..+12
    val pitch: StateFlow<Float> = _pitch.asStateFlow()

    private val _tempo = MutableStateFlow(1f)   // multiplier, 0.5..2.0
    val tempo: StateFlow<Float> = _tempo.asStateFlow()

    private val _processingState = MutableStateFlow<ProcessingState>(ProcessingState.Idle)
    val processingState: StateFlow<ProcessingState> = _processingState.asStateFlow()

    // Playback is restored from here when the player is rebuilt, for example after rotation
    var playbackPositionMs = 0L
    var playWhenReady = true

    /** Turning a wide video sideways rebuilds the screen, so this has to outlive it. */
    var fullScreen = false

    /** What to export. Kept here so that it survives a permission question. */
    var exportFormat = ExportFormat.VIDEO

    init {
        viewModelScope.launch {
            ExportManager.status.collect { showExportStatus(it) }
        }
    }

    /** The export belongs to the app, not this screen, so only show it if it is for this video. */
    private fun showExportStatus(status: ExportStatus?) {
        if (status != null && status.source == _localVideoPath.value) {
            _processingState.value = status.state
        } else if (status == null && _processingState.value is ProcessingState.Processing) {
            _processingState.value = ProcessingState.Idle   // cancelled
        }
    }

    fun loadVideo(url: String) {
        if (_processingState.value is ProcessingState.Downloading) return
        _processingState.value = ProcessingState.Downloading(0)
        viewModelScope.launch {
            try {
                val path = processor.downloadVideo(url) { progress ->
                    _processingState.value = ProcessingState.Downloading(progress)
                }
                if (!openIfPlayable(Uri.fromFile(File(path)))) File(path).delete()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                _processingState.value = ProcessingState.LoadFailed(
                    e.message ?: app.getString(R.string.error_unreadable)
                )
            }
        }
    }

    /** Opens a file picked in the app or shared from another one, if it has sound. */
    fun openLocalVideo(uriString: String) {
        viewModelScope.launch { openIfPlayable(Uri.parse(uriString)) }
    }

    private suspend fun openIfPlayable(uri: Uri): Boolean {
        val error = withContext(Dispatchers.IO) { MediaValidator.audioError(app, uri) }
        if (error == null) {
            loadLocalVideo(uri.toString())
        } else {
            _processingState.value = ProcessingState.LoadFailed(error)
        }
        return error == null
    }

    fun loadLocalVideo(uriString: String) {
        _localVideoPath.value = uriString
        _processingState.value = ProcessingState.Idle
        showExportStatus(ExportManager.status.value)
    }

    fun setPitch(semitones: Float) { _pitch.value = semitones }
    fun setTempo(multiplier: Float) { _tempo.value = multiplier }

    fun applyPreset(preset: Preset) {
        setPitch(preset.semitones)
        setTempo(preset.tempo)
    }

    /** Moves pitch by [steps] half semitones, staying in range. */
    fun stepPitch(steps: Int) {
        val halves = (_pitch.value * 2).roundToInt() + steps
        _pitch.value = halves.coerceIn(-24, 24) / 2f
    }

    /** Moves tempo by [steps] percent, staying in range. */
    fun stepTempo(steps: Int) {
        val percent = (_tempo.value * 100).roundToInt() + steps
        _tempo.value = percent.coerceIn(50, 200) / 100f
    }

    fun export() {
        val source = _localVideoPath.value ?: run {
            _processingState.value = ProcessingState.Error(app.getString(R.string.error_no_video))
            return
        }
        if (_processingState.value is ProcessingState.Processing) return

        try {
            val request = ExportRequest(source, _tempo.value, _pitch.value, exportFormat)
            if (!ExportManager.start(app, request, app.getString(R.string.export_starting))) {
                _processingState.value =
                    ProcessingState.Error(app.getString(R.string.error_export_running))
            }
        } catch (e: RuntimeException) {
            Log.e("EditorViewModel", "Could not start the export", e)
            _processingState.value =
                ProcessingState.Error(app.getString(R.string.error_export_failed))
        }
    }

    fun cancelExport() = ExportManager.cancel(app)

    fun resetState() {
        _processingState.value = ProcessingState.Idle
        ExportManager.consumeResult(_localVideoPath.value)
    }

    override fun onCleared() {
        super.onCleared()
        // A running export may still be reading the downloaded file
        ExportManager.clearCacheIfIdle(app)
    }
}
