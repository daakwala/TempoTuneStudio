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
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import java.io.File

object FileUtils {

    /** Copies the processed file into the public Movies gallery and returns a shareable Uri. */
    suspend fun saveToGallery(context: Context, sourcePath: String): Uri =
        withContext(Dispatchers.IO) {
            val source = File(sourcePath)
            val displayName = source.name

            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                val values = ContentValues().apply {
                    put(MediaStore.Video.Media.DISPLAY_NAME, displayName)
                    put(MediaStore.Video.Media.MIME_TYPE, "video/mp4")
                    put(MediaStore.Video.Media.RELATIVE_PATH, Environment.DIRECTORY_MOVIES + "/TempoTuneStudio")
                    put(MediaStore.Video.Media.IS_PENDING, 1)
                }
                val resolver = context.contentResolver
                val uri = resolver.insert(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, values)
                    ?: error("MediaStore insert returned null")

                try {
                    resolver.openOutputStream(uri)!!.use { out ->
                        source.inputStream().use { it.copyTo(out) }
                    }
                    ensureActive()

                    values.clear()
                    values.put(MediaStore.Video.Media.IS_PENDING, 0)
                    resolver.update(uri, values, null, null)
                } catch (e: Throwable) {
                    resolver.delete(uri, null, null)
                    throw e
                }
                uri
            } else {
                val destDir = File(
                    Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_MOVIES),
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
                // Makes the file show up in gallery apps
                MediaScannerConnection.scanFile(
                    context, arrayOf(dest.absolutePath), arrayOf("video/mp4"), null
                )
                FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", dest)
            }
        }

    /** Returns a chooser for sharing an exported video that was saved to the gallery. */
    fun buildShareIntent(uri: Uri): Intent {
        val send = Intent(Intent.ACTION_SEND).apply {
            type = "video/mp4"
            putExtra(Intent.EXTRA_STREAM, uri)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        return Intent.createChooser(send, null)
    }

    fun buildViewIntent(uri: Uri): Intent =
        Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, "video/mp4")
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        }
}
