package com.tempotunestudio.processing

import android.content.Context
import android.media.MediaMetadataRetriever
import android.net.Uri
import com.tempotunestudio.R

object MediaValidator {

    /**
     * Returns null if the media has an audio track, or a message for the user if it does not
     * (or cannot be read). Must be called on a background thread.
     */
    fun audioError(context: Context, uri: Uri): String? {
        val retriever = MediaMetadataRetriever()
        return try {
            retriever.setDataSource(context, uri)
            val hasAudio = retriever.extractMetadata(
                MediaMetadataRetriever.METADATA_KEY_HAS_AUDIO
            ) == "yes"
            if (hasAudio) null else context.getString(R.string.error_no_audio)
        } catch (e: Exception) {
            context.getString(R.string.error_unreadable)
        } finally {
            retriever.release()
        }
    }
}
