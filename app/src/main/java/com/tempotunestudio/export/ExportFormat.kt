package com.tempotunestudio.export

/** What kind of file an export produces. */
enum class ExportFormat(val extension: String, val mimeType: String) {
    VIDEO("mp4", "video/mp4"),

    /** Only the sound, as AAC. */
    AUDIO("m4a", "audio/mp4")
}
