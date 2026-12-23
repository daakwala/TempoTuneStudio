package com.tempotunestudio.ui.editor

import androidx.annotation.StringRes
import com.tempotunestudio.R

/** Ready-made pitch and tempo pairs, in the order the editor offers them. */
enum class Preset(@StringRes val label: Int, val semitones: Float, val tempoPercent: Int) {
    ORIGINAL(R.string.preset_original, 0f, 100),
    PRACTICE(R.string.preset_practice, 0f, 75),
    HALF_STEP_DOWN(R.string.preset_half_step_down, -1f, 100),
    HALF_STEP_UP(R.string.preset_half_step_up, 1f, 100),
    SLOWED(R.string.preset_slowed, -2f, 85),
    SPED_UP(R.string.preset_sped_up, 3f, 125),
    DEEP_VOICE(R.string.preset_deep_voice, -5f, 100),
    HIGH_VOICE(R.string.preset_high_voice, 5f, 100);

    val tempo: Float get() = tempoPercent / 100f

    fun matches(semitones: Float, tempo: Float) =
        semitones == this.semitones && tempo == this.tempo
}
