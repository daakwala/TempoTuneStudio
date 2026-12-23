package com.tempotunestudio.utils

import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.media.MediaScannerConnection
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import androidx.core.content.FileProvider
import com.tempotunestudio.export.ExportFormat
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import java.io.File

object FileUtils {

    /** Copies the processed file into the public Movies or Music folder and returns a shareable Uri. */
    suspend fun saveToMedia(context: Context, sourcePath: String, format: ExportFormat): Uri =
        withContext(Dispatchers.IO) {
            val folder = when (format) {
                ExportFormat.VIDEO -> Environment.DIRECTORY_MOVIES
                ExportFormat.AUDIO -> Environment.DIRECTORY_MUSIC
            }
            val source = File(sourcePath)
            val displayName = source.name

            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                val collection = when (format) {
                    ExportFormat.VIDEO -> MediaStore.Video.Media.EXTERNAL_CONTENT_URI
                    ExportFormat.AUDIO -> MediaStore.Audio.Media.EXTERNAL_CONTENT_URI
                }
                val values = ContentValues().apply {
                    put(MediaStore.MediaColumns.DISPLAY_NAME, displayName)
                    put(MediaStore.MediaColumns.MIME_TYPE, format.mimeType)
                    put(MediaStore.MediaColumns.RELATIVE_PATH, "$folder/TempoTuneStudio")
                    put(MediaStore.MediaColumns.IS_PENDING, 1)
                }
                val resolver = context.contentResolver
                val uri = resolver.insert(collection, values)
                    ?: error("MediaStore insert returned null")

                try {
                    resolver.openOutputStream(uri)!!.use { out ->
                        source.inputStream().use { it.copyTo(out) }
                    }
                    ensureActive()

                    values.clear()
                    values.put(MediaStore.MediaColumns.IS_PENDING, 0)
                    resolver.update(uri, values, null, null)
                } catch (e: Throwable) {
                    resolver.delete(uri, null, null)
                    throw e
                }
                uri
            } else {
                val destDir = File(
                    Environment.getExternalStoragePublicDirectory(folder),
                    "TempoTuneStudio"
                ).also { it.mkdirs() }

                val dest = File(destDir, displayName)
                try {
                    source.copyTo(dest, overwrite = true)
                    ensureActive()
                } catch (e: Throwable) {
                    dest.delete()
                    throw e
                }
                // Makes the file show up in gallery and music apps
                MediaScannerConnection.scanFile(
                    context, arrayOf(dest.absolutePath), arrayOf(format.mimeType), null
                )
                FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", dest)
            }
        }

    /** Returns a chooser for sharing a saved export. */
    fun buildShareIntent(uri: Uri, format: ExportFormat): Intent {
        val send = Intent(Intent.ACTION_SEND).apply {
            type = format.mimeType
            putExtra(Intent.EXTRA_STREAM, uri)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        return Intent.createChooser(send, null)
    }

    fun buildViewIntent(uri: Uri, format: ExportFormat): Intent =
        Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, format.mimeType)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        }
}
