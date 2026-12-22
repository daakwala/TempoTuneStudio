package com.tempotunestudio.processing

import android.app.Application
import androidx.test.core.app.ApplicationProvider
import kotlinx.coroutines.runBlocking
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import java.io.File
import java.io.IOException

@RunWith(RobolectricTestRunner::class)
class DownloadTest {

    private val app = ApplicationProvider.getApplicationContext<Application>()
    private val server = MockWebServer()
    private val processor = VideoProcessor(app)

    @Before
    fun setUp() = server.start()

    @After
    fun tearDown() = server.shutdown()

    private fun download() = runBlocking {
        processor.downloadVideo(server.url("/watch").toString()) {}
    }

    private fun downloads() = app.cacheDir.listFiles { f -> f.name.startsWith("input_") }!!

    @Test
    fun `media link is saved to the cache`() {
        server.enqueue(MockResponse().setHeader("Content-Type", "video/mp4").setBody("media"))
        assertArrayEquals("media".toByteArray(), File(download()).readBytes())
    }

    @Test
    fun `web page link is rejected and leaves no file`() {
        server.enqueue(
            MockResponse().setHeader("Content-Type", "text/html; charset=utf-8").setBody("<html/>")
        )
        val error = assertThrows(IOException::class.java) { download() }
        assertTrue(error.message!!.contains("web page"))
        assertEquals(0, downloads().size)
    }

    @Test
    fun `missing file reports the server error`() {
        server.enqueue(MockResponse().setResponseCode(404))
        val error = assertThrows(IOException::class.java) { download() }
        assertTrue(error.message!!.contains("404"))
    }
}
