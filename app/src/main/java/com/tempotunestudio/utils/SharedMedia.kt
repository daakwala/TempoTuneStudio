package com.tempotunestudio.utils

import android.content.ContentResolver
import android.content.Intent
import android.net.Uri
import androidx.core.content.IntentCompat

/**
 * Returns the media another app shared, or null if [intent] is not a usable share.
 * Only content links are accepted, so another app cannot point us at our own private files.
 */
fun sharedMediaUri(intent: Intent?): Uri? {
    if (intent?.action != Intent.ACTION_SEND) return null
    // Reopening from the recents list repeats the old share, whose access has expired
    if (intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY != 0) return null
    return IntentCompat.getParcelableExtra(intent, Intent.EXTRA_STREAM, Uri::class.java)
        ?.takeIf { it.scheme == ContentResolver.SCHEME_CONTENT }
}
