package com.tempotunestudio.processing

import android.net.Uri
import com.tempotunestudio.export.ExportFormat

sealed class ProcessingState {
    object Idle : ProcessingState()
    data class Downloading(val progress: Int) : ProcessingState()
    data class Processing(val progress: Int, val message: String) : ProcessingState()
    data class Success(val outputUri: Uri, val format: ExportFormat) : ProcessingState()
    data class Error(val message: String) : ProcessingState()

    /** The media could not be loaded, so there is nothing to edit. */
    data class LoadFailed(val message: String) : ProcessingState()
}
