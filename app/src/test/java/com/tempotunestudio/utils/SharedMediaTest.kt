package com.tempotunestudio.utils

import android.app.Application
import android.content.Intent
import android.net.Uri
import androidx.test.core.app.ApplicationProvider
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class SharedMediaTest {

    private val video = Uri.parse("content://media/video/1")

    private fun share(uri: Uri?) = Intent(Intent.ACTION_SEND)
        .setType("video/mp4").putExtra(Intent.EXTRA_STREAM, uri)

    private fun handlers(type: String) =
        ApplicationProvider.getApplicationContext<Application>().let { app ->
            val intent = Intent(Intent.ACTION_SEND).setType(type).setPackage(app.packageName)
            app.packageManager.queryIntentActivities(intent, 0).size
        }

    @Test
    fun `share menu offers the app for video and audio only`() {
        assertEquals(1, handlers("video/mp4"))
        assertEquals(1, handlers("audio/mpeg"))
        assertEquals(0, handlers("image/png"))
        assertEquals(0, handlers("text/plain"))
    }

    @Test
    fun `shared file is opened`() = assertEquals(video, sharedMediaUri(share(video)))

    @Test
    fun `private file path is refused`() =
        assertNull(sharedMediaUri(share(Uri.parse("file:///data/data/com.tempotunestudio/x"))))

    @Test
    fun `normal launch and empty share are ignored`() {
        assertNull(sharedMediaUri(Intent(Intent.ACTION_MAIN)))
        assertNull(sharedMediaUri(share(null)))
    }

    @Test
    fun `old share reopened from recents is ignored`() = assertNull(
        sharedMediaUri(share(video).addFlags(Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY))
    )
}
