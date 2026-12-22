package com.tempotunestudio.ui.editor

import org.junit.Assert.assertEquals
import org.junit.Test

class EditorFormatTest {

    @Test
    fun `pitch shows a sign and only needed decimals`() {
        assertEquals("0", formatPitch(0f))
        assertEquals("+3", formatPitch(3f))
        assertEquals("−1.5", formatPitch(-1.5f))
    }

    @Test
    fun `length uses minutes, and hours when needed`() {
        assertEquals("0:09", formatLength(9_400))
        assertEquals("3:42", formatLength(222_000))
        assertEquals("1:00:05", formatLength(3_605_000))
    }
}
