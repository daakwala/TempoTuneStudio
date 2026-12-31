package com.tempotunestudio.ui.editor

import android.Manifest
import android.annotation.SuppressLint
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import android.view.LayoutInflater
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.Toast
import androidx.activity.OnBackPressedCallback
import androidx.annotation.OptIn
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AlertDialog
import androidx.core.content.ContextCompat
import androidx.fragment.app.Fragment
import androidx.fragment.app.viewModels
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.core.view.ViewCompat
import androidx.core.view.accessibility.AccessibilityNodeInfoCompat.AccessibilityActionCompat
import androidx.core.view.children
import androidx.core.view.isInvisible
import androidx.core.view.isVisible
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.PlaybackException
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.Player
import androidx.media3.common.Tracks
import androidx.media3.common.util.UnstableApi
import androidx.media3.exoplayer.ExoPlayer
import androidx.navigation.fragment.findNavController
import com.google.android.material.chip.Chip
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.tempotunestudio.MainActivity
import com.tempotunestudio.R
import com.tempotunestudio.databinding.FragmentEditorBinding
import com.tempotunestudio.databinding.ItemPresetBinding
import com.tempotunestudio.export.ExportFormat
import com.tempotunestudio.export.ExportManager
import com.tempotunestudio.processing.ProcessingState
import com.tempotunestudio.processing.semitonesToPitchFactor
import com.tempotunestudio.utils.FileUtils
import kotlinx.coroutines.launch
import kotlin.math.roundToInt

class EditorFragment : Fragment() {

    private var _binding: FragmentEditorBinding? = null
    private val binding get() = _binding!!
    private val viewModel: EditorViewModel by viewModels()
    private var player: ExoPlayer? = null
    private var dialog: AlertDialog? = null

    // While comparing, the preview plays the untouched sound
    private var comparing = false
    private var playedBeforeComparing = false

    private val backToEditor = object : OnBackPressedCallback(false) {
        // The player's own button keeps track of its state, so everything goes through it
        override fun handleOnBackPressed() = pressFullScreenButton()
    }

    private val requestStorage =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
            if (granted) {
                viewModel.export()
            } else {
                Toast.makeText(requireContext(), R.string.error_storage_permission, Toast.LENGTH_LONG).show()
            }
        }

    // The export runs either way; without permission Android just hides its notification
    private val requestNotifications =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) {
            viewModel.export()
        }

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentEditorBinding.inflate(inflater, container, false)
        return binding.root
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)

        setupPlayer()
        setupFullScreen()
        setupControls()
        setupPresets()
        setupCompare()
        observeState()

        // After a rotation, a failed load is already on show, so do not start it again
        if (viewModel.localVideoPath.value == null &&
            viewModel.processingState.value is ProcessingState.Idle
        ) {
            loadFromArguments()
        }
    }

    private fun loadFromArguments() {
        val videoUri = arguments?.getString("videoUri")
        val videoUrl = arguments?.getString("videoUrl")
        when {
            videoUri != null -> viewModel.openLocalVideo(videoUri)
            videoUrl != null -> viewModel.loadVideo(videoUrl)
        }
    }

    private fun setupPlayer() {
        player = buildPreviewPlayer(requireContext()).apply {
            addListener(object : Player.Listener {
                private var retried = false

                override fun onPlayerError(error: PlaybackException) {
                    // Some video decoders are not free yet right after a rotation, so
                    // try once more before bothering the user
                    if (retried) {
                        showPlayerError()
                    } else {
                        retried = true
                        view?.postDelayed({ player?.prepare() }, 500)
                    }
                }

                override fun onPlaybackStateChanged(state: Int) {
                    if (state == Player.STATE_READY && _binding != null) showLength()
                }

                override fun onTracksChanged(tracks: Tracks) {
                    // A song has nothing to show in full screen
                    if (_binding != null && !tracks.isEmpty) {
                        offerFullScreen(tracks.containsType(C.TRACK_TYPE_VIDEO))
                    }
                }

                override fun onIsPlayingChanged(isPlaying: Boolean) = keepScreenOn()
            })
        }
        binding.playerView.player = player
        hideUnusedPlayerButtons()
    }

    /** There is one video, and the player's own speed menu would fight the tempo slider. */
    @OptIn(UnstableApi::class)
    private fun hideUnusedPlayerButtons() = with(binding.playerView) {
        setShowPreviousButton(false)
        setShowNextButton(false)
        findViewById<View>(androidx.media3.ui.R.id.exo_settings)?.isVisible = false
    }

    @OptIn(UnstableApi::class)
    private fun setupFullScreen() {
        requireActivity().onBackPressedDispatcher.addCallback(viewLifecycleOwner, backToEditor)
        binding.playerView.setFullscreenButtonClickListener(::onFullScreenButton)
        if (viewModel.fullScreen) {
            pressFullScreenButton()
        } else {
            // Also undoes a sideways screen if Android stopped the app in full screen
            showFullScreen(false)
            (requireActivity() as MainActivity).setSideways(false)
        }
    }

    /** The player has a second button for when it is very small. */
    private fun offerFullScreen(offered: Boolean) {
        listOf(androidx.media3.ui.R.id.exo_fullscreen, androidx.media3.ui.R.id.exo_minimal_fullscreen)
            .forEach { binding.playerView.findViewById<View>(it).isVisible = offered }
    }

    private fun pressFullScreenButton() {
        binding.playerView.findViewById<View>(androidx.media3.ui.R.id.exo_fullscreen).performClick()
    }

    private fun onFullScreenButton(on: Boolean) {
        val byUser = viewModel.fullScreen != on   // and not after the screen was rebuilt
        viewModel.fullScreen = on
        showFullScreen(on)
        if (byUser) {
            val size = player?.videoSize
            val wide = size != null && size.width * size.pixelWidthHeightRatio > size.height
            (requireActivity() as MainActivity).setSideways(on && wide)
        }
    }

    private fun showFullScreen(on: Boolean) {
        if (on) stopComparing()
        backToEditor.isEnabled = on
        // Leaves only the video, in both the portrait and the landscape layout
        var part = binding.playerView.parent as View
        while (part !== binding.root) {
            val whole = part.parent as ViewGroup
            whole.children.forEach { if (it !== part) it.isVisible = !on }
            part = whole
        }
        showCompareButton()
        keepScreenOn()
        (requireActivity() as MainActivity).setFullScreen(on)
    }

    /** Nobody touches the phone while watching, so it would go dark. */
    private fun keepScreenOn() {
        _binding?.playerView?.keepScreenOn = viewModel.fullScreen && player?.isPlaying == true
    }

    /** Also called from onStart, for an error that arrived while the screen was hidden. */
    private fun showPlayerError() {
        // Releasing the player can report an error after the screen has gone
        if (_binding == null || !lifecycle.currentState.isAtLeast(Lifecycle.State.STARTED)) return
        showLoadError(getString(R.string.error_cannot_play)) { player?.prepare() }
    }

    private fun chooseFormat() {
        // An audio file has no picture to keep
        val tracks = player?.currentTracks
        if (tracks != null && !tracks.isEmpty && !tracks.containsType(C.TRACK_TYPE_VIDEO)) {
            startExport(ExportFormat.AUDIO)
            return
        }
        val choices = arrayOf(getString(R.string.export_video), getString(R.string.export_audio))
        showDialog(
            MaterialAlertDialogBuilder(requireContext())
                .setTitle(R.string.export_choose)
                .setItems(choices) { _, which ->
                    startExport(if (which == 0) ExportFormat.VIDEO else ExportFormat.AUDIO)
                }
        )
    }

    private fun startExport(format: ExportFormat) {
        viewModel.exportFormat = format
        when {
            Build.VERSION.SDK_INT <= Build.VERSION_CODES.P &&
                isMissing(Manifest.permission.WRITE_EXTERNAL_STORAGE) ->
                requestStorage.launch(Manifest.permission.WRITE_EXTERNAL_STORAGE)
            Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
                isMissing(Manifest.permission.POST_NOTIFICATIONS) ->
                requestNotifications.launch(Manifest.permission.POST_NOTIFICATIONS)
            else -> viewModel.export()
        }
    }

    private fun isMissing(permission: String) =
        ContextCompat.checkSelfPermission(requireContext(), permission) !=
            PackageManager.PERMISSION_GRANTED

    private fun setupControls() = with(binding.controls) {
        sliderPitch.addOnChangeListener { _, value, fromUser -> if (fromUser) viewModel.setPitch(value) }
        sliderTempo.addOnChangeListener { _, value, fromUser ->
            if (fromUser) viewModel.setTempo((value * 100).roundToInt() / 100f)
        }
        sliderPitch.setLabelFormatter { getString(R.string.pitch_spoken, formatPitch(it)) }
        sliderTempo.setLabelFormatter { getString(R.string.tempo_value, (it * 100).roundToInt()) }

        btnPitchDown.setOnStepListener { viewModel.stepPitch(-1) }
        btnPitchUp.setOnStepListener { viewModel.stepPitch(1) }
        btnTempoDown.setOnStepListener { viewModel.stepTempo(-1) }
        btnTempoUp.setOnStepListener { viewModel.stepTempo(1) }
        btnResetPitch.setOnClickListener { viewModel.setPitch(0f) }
        btnResetTempo.setOnClickListener { viewModel.setTempo(1f) }

        binding.exportBar.btnExport.setOnClickListener { chooseFormat() }
        binding.exportBar.btnCancelExport.setOnClickListener { viewModel.cancelExport() }
    }

    private fun setupPresets() {
        val chips = binding.presets.presetChips
        Preset.entries.forEach { preset ->
            val chip = ItemPresetBinding.inflate(layoutInflater, chips, false).root
            chip.setText(preset.label)
            chip.tag = preset
            chip.setOnClickListener {
                viewModel.applyPreset(preset)
                // Tapping the chosen preset again would otherwise clear its mark
                showPreset()
            }
            chips.addView(chip)
        }
    }

    /** Marks the preset that matches the current values, however they were set. */
    private fun showPreset() {
        binding.presets.presetChips.children.forEach { chip ->
            (chip as Chip).isChecked =
                (chip.tag as Preset).matches(viewModel.pitch.value, viewModel.tempo.value)
        }
    }

    // Touch is press and hold. A click only comes from a keyboard or a screen reader,
    // where holding is impractical, so there it switches back and forth.
    @SuppressLint("ClickableViewAccessibility")
    private fun setupCompare() = with(binding.btnCompare.root) {
        setOnTouchListener { _, event ->
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> startComparing()
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> stopComparing()
            }
            true
        }
        setOnClickListener { if (comparing) stopComparing() else startComparing() }
        ViewCompat.replaceAccessibilityAction(
            this, AccessibilityActionCompat.ACTION_CLICK, getString(R.string.compare_switch), null
        )
    }

    private fun startComparing() {
        val player = player ?: return
        if (comparing) return
        comparing = true
        playedBeforeComparing = player.playWhenReady
        if (player.playbackState == Player.STATE_ENDED) player.seekTo(0)
        player.playWhenReady = true
        applyPlayback()
        showCompare()
    }

    private fun stopComparing() {
        if (!comparing) return
        comparing = false
        player?.playWhenReady = playedBeforeComparing
        applyPlayback()
        showCompare()
    }

    private fun showCompare() = with(binding.btnCompare.root) {
        isActivated = comparing
        setText(if (comparing) R.string.compare_playing else R.string.compare_hold)
    }

    /** Sends the current values to the preview, or the original ones while comparing. */
    private fun applyPlayback() {
        player?.playbackParameters = if (comparing) {
            PlaybackParameters.DEFAULT
        } else {
            PlaybackParameters(viewModel.tempo.value, semitonesToPitchFactor(viewModel.pitch.value))
        }
    }

    /** Everything that depends on both values. */
    private fun showEdit() {
        showPreset()
        val edited = !Preset.ORIGINAL.matches(viewModel.pitch.value, viewModel.tempo.value)
        if (!edited) stopComparing()
        showCompareButton()
        applyPlayback()
    }

    private fun showCompareButton() {
        val edited = !Preset.ORIGINAL.matches(viewModel.pitch.value, viewModel.tempo.value)
        binding.btnCompare.root.isInvisible =
            !edited || viewModel.localVideoPath.value == null || viewModel.fullScreen
    }

    private fun showPitch(semitones: Float) = with(binding.controls) {
        sliderPitch.value = semitones
        tvPitchValue.text = getString(R.string.pitch_value, formatPitch(semitones))
        btnResetPitch.isInvisible = semitones == 0f
    }

    private fun showTempo(tempo: Float) = with(binding.controls) {
        sliderTempo.value = tempo
        tvTempoValue.text = getString(R.string.tempo_value, (tempo * 100).roundToInt())
        btnResetTempo.isInvisible = tempo == 1f
        showLength()
    }

    /** Shows how long the exported video will be, unless progress is on show. */
    private fun showLength() {
        val state = viewModel.processingState.value
        if (state is ProcessingState.Processing || state is ProcessingState.Downloading) return
        val original = player?.duration?.takeIf { it != C.TIME_UNSET && it > 0 }
        val tempo = viewModel.tempo.value
        binding.exportBar.tvStatus.text = when {
            original == null -> ""
            tempo == 1f -> getString(R.string.length_same, formatLength(original))
            else -> getString(
                R.string.length_changed,
                formatLength(original), formatLength((original / tempo).toLong())
            )
        }
    }

    private fun observeState() {
        viewLifecycleOwner.lifecycleScope.launch {
            viewModel.localVideoPath.collect { path ->
                if (path != null) {
                    player?.apply {
                        setMediaItem(MediaItem.fromUri(path), viewModel.playbackPositionMs)
                        prepare()
                        // Before onStart, playback waits until the screen is visible
                        val visible = viewLifecycleOwner.lifecycle.currentState
                            .isAtLeast(Lifecycle.State.STARTED)
                        playWhenReady = visible && viewModel.playWhenReady
                    }
                    showEdit()
                    // The state was already Idle while the file was checked, so it is not sent again
                    if (viewModel.processingState.value is ProcessingState.Idle) showIdle()
                }
            }
        }

        // Tells the export service whether this screen will show the result itself
        viewLifecycleOwner.lifecycleScope.launch {
            viewLifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                viewModel.localVideoPath.collect { ExportManager.visibleSource = it }
            }
        }

        // The view model holds the values; the controls and the preview follow it
        viewLifecycleOwner.lifecycleScope.launch {
            viewModel.pitch.collect { semitones ->
                showPitch(semitones)
                showEdit()
            }
        }

        viewLifecycleOwner.lifecycleScope.launch {
            viewModel.tempo.collect { speed ->
                showTempo(speed)
                showEdit()
            }
        }

        viewLifecycleOwner.lifecycleScope.launch {
            viewLifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                viewModel.processingState.collect { state ->
                    when (state) {
                        is ProcessingState.Idle -> showIdle()
                        is ProcessingState.Downloading -> showDownloading(state.progress)
                        is ProcessingState.Processing -> showProcessing(state.progress, state.message)
                        is ProcessingState.Success -> showSuccess(state)
                        is ProcessingState.Error -> showError(state.message)
                        is ProcessingState.LoadFailed -> {
                            showIdle()
                            // Only a link can work the second time
                            val isLink = arguments?.getString("videoUrl") != null
                            showLoadError(
                                state.message, onRetry = if (isLink) ::loadFromArguments else null
                            )
                        }
                    }
                }
            }
        }
    }

    private fun showIdle() = with(binding.exportBar) {
        progressBar.isInvisible = true
        btnCancelExport.isVisible = false
        btnExport.isVisible = true
        btnExport.isEnabled = viewModel.localVideoPath.value != null
        setControlsEnabled(true)
        showLength()
    }

    private fun showDownloading(progress: Int) {
        showBusy(progress, getString(R.string.downloading, progress))
    }

    private fun showProcessing(progress: Int, message: String) {
        showBusy(progress, message)
        binding.exportBar.btnExport.isVisible = false
        binding.exportBar.btnCancelExport.isVisible = true
    }

    private fun showBusy(progress: Int, message: String) = with(binding.exportBar) {
        progressBar.isInvisible = false
        progressBar.progress = progress
        tvStatus.text = message
        btnExport.isEnabled = false
        setControlsEnabled(false)
    }

    private fun setControlsEnabled(enabled: Boolean) = with(binding.controls) {
        binding.presets.root.alpha = if (enabled) 1f else 0.5f
        binding.presets.presetChips.children.forEach { it.isEnabled = enabled }
        root.alpha = if (enabled) 1f else 0.5f
        listOf(
            sliderPitch, btnPitchDown, btnPitchUp, btnResetPitch,
            sliderTempo, btnTempoDown, btnTempoUp, btnResetTempo
        ).forEach { it.isEnabled = enabled }
    }

    private fun showSuccess(result: ProcessingState.Success) {
        showIdle()
        showDialog(
            MaterialAlertDialogBuilder(requireContext())
                .setTitle(R.string.export_complete)
                .setMessage(
                    when (result.format) {
                        ExportFormat.VIDEO -> R.string.export_saved_video
                        ExportFormat.AUDIO -> R.string.export_saved_audio
                    }
                )
                .setPositiveButton(R.string.btn_share) { _, _ ->
                    startActivity(FileUtils.buildShareIntent(result.outputUri, result.format))
                    viewModel.resetState()
                }
                .setNegativeButton(R.string.btn_done) { _, _ -> viewModel.resetState() }
                .setOnCancelListener { viewModel.resetState() }
        )
    }

    /** There is nothing to edit, so offer the way back instead of a dead player. */
    private fun showLoadError(message: String, onRetry: (() -> Unit)?) {
        val builder = MaterialAlertDialogBuilder(requireContext())
            .setTitle(R.string.error_cannot_load)
            .setMessage(message)
            .setCancelable(false)
            .setNegativeButton(R.string.btn_back) { _, _ -> findNavController().navigateUp() }
        if (onRetry != null) {
            builder.setPositiveButton(R.string.btn_try_again) { _, _ -> onRetry() }
        }
        showDialog(builder)
    }

    /** State is delivered again when the screen returns, so replace any dialog already showing. */
    private fun showDialog(builder: MaterialAlertDialogBuilder) {
        dialog?.dismiss()
        dialog = builder.show()
    }

    private fun showError(message: String) {
        showIdle()
        Toast.makeText(requireContext(), message, Toast.LENGTH_LONG).show()
        viewModel.resetState()
    }

    override fun onStart() {
        super.onStart()
        player?.playWhenReady = viewModel.playWhenReady
        if (player?.playerError != null) view?.post { showPlayerError() }
    }

    override fun onStop() {
        super.onStop()
        stopComparing()   // so a pause from before the comparison is what gets saved
        // When a new share replaces this editor, the new one may already be on screen
        if (ExportManager.visibleSource == viewModel.localVideoPath.value) {
            ExportManager.visibleSource = null
        }
        player?.let {
            viewModel.playWhenReady = it.playWhenReady
            viewModel.playbackPositionMs = it.currentPosition
            it.pause()
        }
    }

    override fun onDestroyView() {
        super.onDestroyView()
        // Leaving for another screen, for example because the video cannot be played
        if (viewModel.fullScreen && !requireActivity().isChangingConfigurations) {
            viewModel.fullScreen = false
            (requireActivity() as MainActivity).apply {
                setFullScreen(false)
                setSideways(false)
            }
        }
        dialog?.dismiss()
        dialog = null
        player?.release()
        player = null
        _binding = null
    }
}
