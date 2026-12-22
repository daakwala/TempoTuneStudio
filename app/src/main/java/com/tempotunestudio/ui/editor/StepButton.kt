package com.tempotunestudio.ui.editor

import android.view.View

private const val REPEAT_MS = 60L

/** Runs [onStep] on each tap, and keeps repeating it while the button is held down. */
fun View.setOnStepListener(onStep: () -> Unit) {
    setOnClickListener { onStep() }
    setOnLongClickListener {
        post(object : Runnable {
            override fun run() {
                if (!isPressed || !isEnabled || !isAttachedToWindow) return
                onStep()
                postDelayed(this, REPEAT_MS)
            }
        })
        true
    }
}
