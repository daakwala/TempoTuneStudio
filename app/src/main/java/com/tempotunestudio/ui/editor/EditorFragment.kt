package com.tempotunestudio.ui.editor

import android.Manifest
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AlertDialog
import androidx.core.content.ContextCompat
import androidx.fragment.app.Fragment
import androidx.fragment.app.viewModels
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.media3.common.MediaItem
import androidx.media3.common.PlaybackException
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.Player
import androidx.media3.exoplayer.ExoPlayer
import androidx.navigation.fragment.findNavController
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.slider.Slider
import com.tempotunestudio.R
import com.tempotunestudio.databinding.FragmentEditorBinding
import com.tempotunestudio.export.ExportManager
import com.tempotunestudio.processing.ProcessingState
import com.tempotunestudio.processing.semitonesToPitchFactor
import com.tempotunestudio.utils.FileUtils
import kotlinx.coroutines.launch

class EditorFragment : Fragment() {

    private var _binding: FragmentEditorBinding? = null
    private val binding get() = _binding!!
    private val viewModel: EditorViewModel by viewModels()
    private var player: ExoPlayer? = null
    private var dialog: AlertDialog? = null

    private val requestStorage =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
            if (granted) {
                viewModel.exportVideo()
            } else {
                Toast.makeText(requireContext(), R.string.error_storage_permission, Toast.LENGTH_LONG).show()
            }
        }

    // The export runs either way; without permission Android just hides its notification
    private val requestNotifications =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) {
            viewModel.exportVideo()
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
        setupSliders()
        setupButtons()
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
        player = ExoPlayer.Builder(requireContext()).build().apply {
            addListener(object : Player.Listener {
                override fun onPlayerError(error: PlaybackException) = showPlayerError()
            })
        }
        binding.playerView.player = player
    }

    /** Also called from onStart, for an error that arrived while the screen was hidden. */
    private fun showPlayerError() {
        // Releasing the player can report an error after the screen has gone
        if (_binding == null || !lifecycle.currentState.isAtLeast(Lifecycle.State.STARTED)) return
        // Video decoders can fail for a moment, for example while the screen rotates
        showLoadError(getString(R.string.error_cannot_play)) { player?.prepare() }
    }

    private fun startExport() {
        when {
            Build.VERSION.SDK_INT <= Build.VERSION_CODES.P &&
                isMissing(Manifest.permission.WRITE_EXTERNAL_STORAGE) ->
                requestStorage.launch(Manifest.permission.WRITE_EXTERNAL_STORAGE)
            Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
                isMissing(Manifest.permission.POST_NOTIFICATIONS) ->
                requestNotifications.launch(Manifest.permission.POST_NOTIFICATIONS)
            else -> viewModel.exportVideo()
        }
    }

    private fun isMissing(permission: String) =
        ContextCompat.checkSelfPermission(requireContext(), permission) !=
            PackageManager.PERMISSION_GRANTED

    private fun setupSliders() {
        binding.sliderPitch.addOnChangeListener(Slider.OnChangeListener { _, value, _ ->
            viewModel.setPitch(value)
            val label = if (value >= 0) "+%.1f st".format(value) else "%.1f st".format(value)
            binding.tvPitchValue.text = label
        })

        binding.sliderTempo.addOnChangeListener(Slider.OnChangeListener { _, value, _ ->
            viewModel.setTempo(value)
            binding.tvTempoValue.text = "%.0f%%".format(value * 100)
        })
    }

    private fun setupButtons() {
        binding.btnExport.setOnClickListener { startExport() }
        binding.btnCancelExport.setOnClickListener { viewModel.cancelExport() }

        binding.btnResetPitch.setOnClickListener {
            binding.sliderPitch.value = 0f
            viewModel.setPitch(0f)
        }

        binding.btnResetTempo.setOnClickListener {
            binding.sliderTempo.value = 1f
            viewModel.setTempo(1f)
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

        // Keep preview pitch/tempo in sync with sliders
        viewLifecycleOwner.lifecycleScope.launch {
            viewModel.pitch.collect { semitones ->
                val pitchFactor = semitonesToPitchFactor(semitones)
                val currentSpeed = viewModel.tempo.value
                player?.playbackParameters = PlaybackParameters(currentSpeed, pitchFactor)
            }
        }

        viewLifecycleOwner.lifecycleScope.launch {
            viewModel.tempo.collect { speed ->
                val semitones = viewModel.pitch.value
                val pitchFactor = semitonesToPitchFactor(semitones)
                player?.playbackParameters = PlaybackParameters(speed, pitchFactor)
            }
        }

        viewLifecycleOwner.lifecycleScope.launch {
            viewLifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                viewModel.processingState.collect { state ->
                    when (state) {
                        is ProcessingState.Idle -> showIdle()
                        is ProcessingState.Downloading -> showDownloading(state.progress)
                        is ProcessingState.Processing -> showProcessing(state.progress, state.message)
                        is ProcessingState.Success -> showSuccess(state.outputUri)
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

    private fun showIdle() {
        binding.progressBar.visibility = View.GONE
        binding.tvStatus.visibility = View.GONE
        binding.btnCancelExport.visibility = View.GONE
        binding.btnExport.visibility = View.VISIBLE
        binding.btnExport.isEnabled = viewModel.localVideoPath.value != null
        setControlsEnabled(true)
    }

    private fun showDownloading(progress: Int) {
        showBusy(progress, "Downloading… $progress%")
    }

    private fun showProcessing(progress: Int, message: String) {
        showBusy(progress, message)
        binding.btnExport.visibility = View.GONE
        binding.btnCancelExport.visibility = View.VISIBLE
    }

    private fun showBusy(progress: Int, message: String) {
        binding.progressBar.visibility = View.VISIBLE
        binding.progressBar.progress = progress
        binding.tvStatus.visibility = View.VISIBLE
        binding.tvStatus.text = message
        binding.btnExport.isEnabled = false
        setControlsEnabled(false)
    }

    private fun setControlsEnabled(enabled: Boolean) {
        binding.controlsCard.alpha = if (enabled) 1f else 0.5f
        binding.sliderPitch.isEnabled = enabled
        binding.sliderTempo.isEnabled = enabled
        binding.btnResetPitch.isEnabled = enabled
        binding.btnResetTempo.isEnabled = enabled
    }

    private fun showSuccess(outputUri: Uri) {
        showIdle()
        showDialog(
            MaterialAlertDialogBuilder(requireContext())
                .setTitle(R.string.export_complete)
                .setMessage(R.string.export_saved_message)
                .setPositiveButton(R.string.btn_share) { _, _ ->
                    startActivity(FileUtils.buildShareIntent(outputUri))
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
        dialog?.dismiss()
        dialog = null
        player?.release()
        player = null
        _binding = null
    }
}
