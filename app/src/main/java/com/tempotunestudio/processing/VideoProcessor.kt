package com.tempotunestudio.processing

import android.content.Context
import android.net.Uri
import androidx.annotation.OptIn
import androidx.media3.common.MediaItem
import androidx.media3.common.MimeTypes
import androidx.media3.common.audio.SonicAudioProcessor
import androidx.media3.common.util.UnstableApi
import androidx.media3.effect.SpeedChangeEffect
import androidx.media3.transformer.Composition
import androidx.media3.transformer.EditedMediaItem
import androidx.media3.transformer.EditedMediaItemSequence
import androidx.media3.transformer.Effects
import androidx.media3.transformer.ExportException
import androidx.media3.transformer.ExportResult
import androidx.media3.transformer.ProgressHolder
import androidx.media3.transformer.Transformer
import com.tempotunestudio.R
import com.tempotunestudio.export.ExportFormat
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import okhttp3.MediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

@OptIn(UnstableApi::class)
class VideoProcessor(private val context: Context) {

    private val httpClient = OkHttpClient.Builder()
        .connectTimeout(30, TimeUnit.SECONDS)
        .readTimeout(120, TimeUnit.SECONDS)
        .build()

    /**
     * Downloads a direct media link to the cache. Fails if the link leads to a web page
     * instead of a media file. Cancelling the coroutine stops the download.
     */
    suspend fun downloadVideo(
        url: String,
        onProgress: (Int) -> Unit
    ): String = withContext(Dispatchers.IO) {
        val call = httpClient.newCall(Request.Builder().url(url).build())
        // Blocking reads ignore coroutine cancellation, so cancel the call itself.
        val canceller = launch {
            try {
                awaitCancellation()
            } finally {
                call.cancel()
            }
        }
        val outputFile = File(context.cacheDir, "$DOWNLOAD_PREFIX${System.currentTimeMillis()}.mp4")

        try {
            call.execute().use { response ->
                if (!response.isSuccessful) {
                    throw IOException(context.getString(R.string.error_http, response.code))
                }
                val body = response.body ?: throw IOException("Empty response body")
                if (isWebPage(body.contentType())) {
                    throw IOException(context.getString(R.string.error_web_page))
                }
                val contentLength = body.contentLength()

                body.byteStream().use { inputStream ->
                    FileOutputStream(outputFile).use { outputStream ->
                        val buffer = ByteArray(8 * 1024)
                        var bytesRead = 0L
                        var bytes: Int
                        while (inputStream.read(buffer).also { bytes = it } != -1) {
                            outputStream.write(buffer, 0, bytes)
                            bytesRead += bytes
                            if (contentLength > 0) {
                                onProgress((bytesRead * 100 / contentLength).toInt().coerceIn(0, 100))
                            }
                        }
                    }
                }
            }
            outputFile.absolutePath
        } catch (e: Throwable) {
            outputFile.delete()
            throw e
        } finally {
            canceller.cancel()
        }
    }

    private fun isWebPage(type: MediaType?): Boolean =
        type != null && (type.subtype == "html" || type.subtype == "xhtml+xml")

    suspend fun processVideo(
        inputPath: String,
        tempo: Float,
        pitchSemitones: Float,
        format: ExportFormat,
        onProgress: (Int, String) -> Unit
    ): String = withContext(Dispatchers.Main) {
        val outputDir = exportDir().apply { mkdirs() }
        val outputFile = File(outputDir, "TempoTuneStudio_${System.currentTimeMillis()}.${format.extension}")

        onProgress(5, "Preparing export…")

        val pitchShift = semitonesToPitchFactor(pitchSemitones)

        val sonicProcessor = SonicAudioProcessor().apply {
            if (tempo != 1.0f) setSpeed(tempo)
            if (pitchSemitones != 0.0f) setPitch(pitchShift)
        }

        val audioEffects = mutableListOf<androidx.media3.common.audio.AudioProcessor>()
        if (tempo != 1.0f || pitchSemitones != 0.0f) {
            audioEffects.add(sonicProcessor)
        }

        val videoEffects = mutableListOf<androidx.media3.common.Effect>()
        if (tempo != 1.0f && format == ExportFormat.VIDEO) {
            videoEffects.add(SpeedChangeEffect(tempo))
        }

        val effects = Effects(audioEffects, videoEffects)

        // Use fromFile() for bare paths so Transformer gets a proper file:// URI
        val inputUri = if (inputPath.startsWith("/")) Uri.fromFile(File(inputPath))
                       else Uri.parse(inputPath)
        val editedMediaItem = EditedMediaItem.Builder(MediaItem.fromUri(inputUri))
            .setEffects(effects)
            .setRemoveVideo(format == ExportFormat.AUDIO)
            .build()

        try {
            runTransformer(editedMediaItem, outputFile, format, onProgress)
        } catch (e: Throwable) {
            outputFile.delete()
            throw e
        }
    }

    /** Must be called on the main thread, which Transformer uses for its callbacks. */
    private suspend fun runTransformer(
        editedMediaItem: EditedMediaItem,
        outputFile: File,
        format: ExportFormat,
        onProgress: (Int, String) -> Unit
    ): String {
        return suspendCancellableCoroutine { continuation ->
            val transformer = Transformer.Builder(context)
                .apply {
                    // Without this, unedited sound keeps its own format, which music
                    // apps may not expect in an .m4a file
                    if (format == ExportFormat.AUDIO) setAudioMimeType(MimeTypes.AUDIO_AAC)
                }
                .addListener(object : Transformer.Listener {
                    override fun onCompleted(composition: Composition, exportResult: ExportResult) {
                        continuation.resume(outputFile.absolutePath)
                    }
                    override fun onError(
                        composition: Composition,
                        exportResult: ExportResult,
                        exportException: ExportException
                    ) {
                        continuation.resumeWithException(IOException(exportException))
                    }
                })
                .build()

            transformer.start(editedMediaItem, outputFile.absolutePath)

            // Poll progress on the main thread
            val progressHolder = ProgressHolder()
            continuation.invokeOnCancellation { transformer.cancel() }

            // Launch a side-effect coroutine on Main to report progress
            // (Transformer.Listener callbacks already run on Main)
            android.os.Handler(android.os.Looper.getMainLooper()).post(object : Runnable {
                override fun run() {
                    if (continuation.isActive) {
                        val state = transformer.getProgress(progressHolder)
                        if (progressHolder.progress > 0) {
                            val pct = 10 + (progressHolder.progress * 0.8f).toInt()
                            onProgress(pct, "Processing… ${progressHolder.progress}%")
                        }
                        if (state != Transformer.PROGRESS_STATE_NOT_STARTED) {
                            android.os.Handler(android.os.Looper.getMainLooper()).postDelayed(this, 500)
                        }
                    }
                }
            })
        }
    }

    private fun exportDir() = File(context.filesDir, "exports")

    /** Deletes downloads and unfinished exports. Do not call while an export is running. */
    fun clearCache() {
        context.cacheDir.listFiles { f -> f.name.startsWith(DOWNLOAD_PREFIX) }
            ?.forEach { it.delete() }
        exportDir().listFiles()?.forEach { it.delete() }
    }

    private companion object {
        const val DOWNLOAD_PREFIX = "input_"
    }
}
