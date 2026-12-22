package com.tempotunestudio.ui.editor

import java.util.Locale
import kotlin.math.abs

/** Formats semitones with a sign, dropping ".0": 0, +3, −1.5. */
fun formatPitch(semitones: Float): String {
    val sign = when {
        semitones > 0 -> "+"
        semitones < 0 -> "−"
        else -> ""
    }
    val size = abs(semitones)
    val digits = if (size % 1f == 0f) "%.0f" else "%.1f"
    return sign + digits.format(Locale.getDefault(), size)
}

/** Formats a length as m:ss, or h:mm:ss from one hour. */
fun formatLength(millis: Long): String {
    val seconds = (millis + 500) / 1000
    val h = seconds / 3600
    val m = seconds / 60 % 60
    val s = seconds % 60
    return if (h > 0) "%d:%02d:%02d".format(h, m, s) else "%d:%02d".format(m, s)
}
