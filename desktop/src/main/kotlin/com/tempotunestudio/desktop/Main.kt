package com.tempotunestudio.desktop

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.skiaCanvas
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Window
import androidx.compose.ui.window.application
import androidx.compose.ui.window.rememberWindowState
import com.tempotunestudio.ui.editor.formatLength
import com.tempotunestudio.ui.editor.formatPitch
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.jetbrains.skia.ColorAlphaType
import org.jetbrains.skia.ColorType
import org.jetbrains.skia.Image
import org.jetbrains.skia.ImageInfo
import org.jetbrains.skia.Rect
import java.awt.FileDialog
import java.awt.Frame
import java.io.File
import java.io.IOException
import kotlin.math.roundToInt

private const val TITLE = "TempoTuneStudio preview trial"

/** Opens the file given on the command line, if there is one. */
fun main(args: Array<String>) = application {
    val state = rememberWindowState(width = 900.dp, height = 760.dp)
    Window(onCloseRequest = ::exitApplication, state = state, title = TITLE) {
        TrialTheme {
            Surface(Modifier.fillMaxSize()) {
                TrialScreen(args.firstOrNull()?.let(::File)) { chooseFile(window) }
            }
        }
    }
}

private fun chooseFile(parent: Frame): File? =
    FileDialog(parent, "Choose a video or audio file", FileDialog.LOAD)
        .apply { isVisible = true }
        .files.firstOrNull()

/** The Android app's colours: violet for pitch, teal for tempo. */
@Composable
private fun TrialTheme(content: @Composable () -> Unit) {
    val colors = if (isSystemInDarkTheme()) {
        darkColorScheme(
            primary = Color(0xFFCDB6FF), onPrimary = Color(0xFF33008A), tertiary = Color(0xFF5EE0CC),
            background = Color(0xFF14101C), surface = Color(0xFF14101C), onSurface = Color(0xFFE8E1F0)
        )
    } else {
        lightColorScheme(
            primary = Color(0xFF5427B0), tertiary = Color(0xFF00705F),
            background = Color(0xFFFBF8FF), surface = Color(0xFFFBF8FF), onSurface = Color(0xFF1C1826)
        )
    }
    MaterialTheme(colorScheme = colors, content = content)
}

@Composable
private fun TrialScreen(initialFile: File?, chooseFile: () -> File?) {
    val scope = rememberCoroutineScope()
    var player by remember { mutableStateOf<PreviewPlayer?>(null) }
    var message by remember { mutableStateOf("Open a video or audio file to start") }
    var edit by remember { mutableStateOf(Edit()) }

    fun open(file: File) {
        scope.launch {
            message = "Opening ${file.name}…"
            val previous = player
            player = null
            try {
                player = withContext(Dispatchers.IO) {
                    previous?.close()
                    PreviewPlayer(file, readMediaInfo(file)).also { it.edit = edit }
                }
                message = file.name
                player?.play()
            } catch (e: CancellationException) {
                throw e
            } catch (e: IOException) {
                message = "${file.name}: ${e.message}"
            } catch (e: Exception) {
                e.printStackTrace()
                message = "Could not open the speakers: ${e.message}"
            }
        }
    }

    LaunchedEffect(Unit) { initialFile?.let(::open) }
    DisposableEffect(Unit) { onDispose { player?.close() } }

    fun change(new: Edit) {
        edit = new
        player?.edit = new
    }

    Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            OutlinedButton(onClick = { chooseFile()?.let(::open) }) { Text("Open file") }
            Spacer(Modifier.width(16.dp))
            Text(message, maxLines = 1)
        }
        Box(Modifier.weight(1f).fillMaxWidth().background(Color.Black), Alignment.Center) {
            player?.let { Picture(it) }
        }
        player?.let { Transport(it) }
        ValueSlider(
            "Pitch", "${formatPitch(edit.pitch)} st", edit.pitch, -12f..12f, MaterialTheme.colorScheme.primary,
            onReset = { change(edit.copy(pitch = 0f)) }
        ) { change(edit.copy(pitch = (it * 2).roundToInt() / 2f)) }
        ValueSlider(
            "Tempo", "${(edit.tempo * 100).roundToInt()}%", edit.tempo, 0.5f..2f, MaterialTheme.colorScheme.tertiary,
            onReset = { change(edit.copy(tempo = 1f)) }
        ) { change(edit.copy(tempo = (it * 100).roundToInt() / 100f)) }
    }
}

@Composable
private fun Picture(player: PreviewPlayer) {
    val picture = player.info.picture
    if (picture == null) {
        Text("Sound only", color = Color.White)
        return
    }
    var image by remember(player) { mutableStateOf<Image?>(null) }
    LaunchedEffect(player) {
        while (true) {
            withFrameNanos { }
            val frame = player.takeFrame() ?: continue
            val info = ImageInfo(frame.width, frame.height, ColorType.BGRA_8888, ColorAlphaType.OPAQUE)
            val previous = image
            image = Image.makeRaster(info, frame.pixels, frame.width * 4)
            // Freed here because the garbage collector does not see how large it is
            previous?.close()
        }
    }
    Canvas(Modifier.fillMaxSize()) {
        val current = image ?: return@Canvas
        val sideways = picture.rotation % 180 != 0
        val shape = if (sideways) 1 / picture.shape else picture.shape
        val shownWidth = minOf(size.width, size.height * shape)
        val shownHeight = shownWidth / shape
        val width = if (sideways) shownHeight else shownWidth
        val height = if (sideways) shownWidth else shownHeight
        drawIntoCanvas {
            val canvas = it.skiaCanvas
            canvas.save()
            canvas.translate(size.width / 2, size.height / 2)
            canvas.rotate(picture.rotation.toFloat())
            canvas.drawImageRect(current, Rect.makeXYWH(-width / 2, -height / 2, width, height))
            canvas.restore()
        }
    }
}

@Composable
private fun Transport(player: PreviewPlayer) {
    var positionUs by remember(player) { mutableLongStateOf(0) }
    var playing by remember(player) { mutableStateOf(player.isPlaying) }
    var skipped by remember(player) { mutableIntStateOf(0) }
    var error by remember(player) { mutableStateOf<String?>(null) }
    LaunchedEffect(player) {
        while (true) {
            withFrameNanos { }
            positionUs = player.positionUs()
            playing = player.isPlaying
            skipped = player.skippedFrames.get()
            error = player.error
        }
    }
    val durationUs = player.info.durationUs
    Row(verticalAlignment = Alignment.CenterVertically) {
        Button(
            onClick = { if (playing) player.pause() else player.play() },
            modifier = Modifier.width(100.dp)
        ) { Text(if (playing) "Pause" else "Play") }
        Slider(
            value = positionUs.toFloat(),
            onValueChange = { player.seekTo(it.toLong()) },
            valueRange = 0f..maxOf(durationUs, 1).toFloat(),
            modifier = Modifier.weight(1f).padding(horizontal = 16.dp)
        )
        Text("${formatLength(positionUs / 1000)} / ${formatLength(durationUs / 1000)}")
    }
    // For judging the trial, not meant for the finished app
    Text(
        error ?: if (player.info.picture == null) "" else "Skipped frames: $skipped",
        style = MaterialTheme.typography.bodySmall
    )
}

@Composable
private fun ValueSlider(
    label: String, shown: String, value: Float, range: ClosedFloatingPointRange<Float>, color: Color,
    onReset: () -> Unit, onChange: (Float) -> Unit
) {
    Row(Modifier.height(48.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(label, Modifier.width(64.dp))
        Slider(
            value, onChange, Modifier.weight(1f), valueRange = range,
            colors = SliderDefaults.colors(thumbColor = color, activeTrackColor = color)
        )
        Text(shown, Modifier.padding(start = 16.dp).width(72.dp), color = color)
        TextButton(onReset) { Text("Reset") }
    }
}
