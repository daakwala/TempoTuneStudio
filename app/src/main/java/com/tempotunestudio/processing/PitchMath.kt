package com.tempotunestudio.processing

import kotlin.math.pow

/** Converts a pitch shift in semitones to the frequency factor used by preview and export. */
fun semitonesToPitchFactor(semitones: Float): Float = 2.0.pow(semitones / 12.0).toFloat()
