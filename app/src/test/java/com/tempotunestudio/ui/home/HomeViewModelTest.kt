package com.tempotunestudio.ui.home

import org.junit.Assert.assertTrue
import org.junit.Test

class HomeViewModelTest {

    private val viewModel = HomeViewModel()

    private fun stateFor(url: String): UrlState {
        viewModel.validateUrl(url)
        return viewModel.urlState.value
    }

    @Test
    fun `full link can be loaded`() {
        assertTrue(stateFor("https://example.com/video.mp4") is UrlState.Valid)
        assertTrue(stateFor("http://example.com/video.mp4") is UrlState.Valid)
    }

    @Test
    fun `no error while the start of a link is being typed`() {
        listOf("", "h", "http", "https:/", "https://").forEach {
            assertTrue("\"$it\"", stateFor(it) is UrlState.Empty)
        }
    }

    @Test
    fun `other text is refused`() {
        listOf("example.com", "ftp://example.com", "https://nodot").forEach {
            assertTrue("\"$it\"", stateFor(it) is UrlState.Invalid)
        }
    }
}
