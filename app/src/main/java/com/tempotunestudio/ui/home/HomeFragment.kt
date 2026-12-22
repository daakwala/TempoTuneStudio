package com.tempotunestudio.ui.home

import android.graphics.Rect
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.widget.doAfterTextChanged
import androidx.fragment.app.Fragment
import androidx.fragment.app.viewModels
import androidx.lifecycle.lifecycleScope
import androidx.navigation.fragment.findNavController
import com.google.android.material.snackbar.Snackbar
import com.tempotunestudio.R
import com.tempotunestudio.databinding.FragmentHomeBinding
import com.tempotunestudio.processing.MediaValidator
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

class HomeFragment : Fragment() {

    private var _binding: FragmentHomeBinding? = null
    private val binding get() = _binding!!
    private val viewModel: HomeViewModel by viewModels()

    private val pickFile = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri == null) return@registerForActivityResult
        viewLifecycleOwner.lifecycleScope.launch {
            setValidating(true)
            val context = requireContext().applicationContext
            val error = withContext(Dispatchers.IO) { MediaValidator.audioError(context, uri) }
            setValidating(false)
            if (error != null) {
                Snackbar.make(binding.root, error, Snackbar.LENGTH_LONG).show()
            } else {
                val bundle = Bundle().apply { putString("videoUri", uri.toString()) }
                findNavController().navigate(R.id.action_home_to_editor, bundle)
            }
        }
    }

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentHomeBinding.inflate(inflater, container, false)
        return binding.root
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)

        binding.etUrl.doAfterTextChanged { text ->
            viewModel.validateUrl(text?.toString() ?: "")
        }

        viewLifecycleOwner.lifecycleScope.launch {
            viewModel.urlState.collect { state ->
                when (state) {
                    is UrlState.Empty -> {
                        binding.tilUrl.error = null
                        binding.btnLoad.isEnabled = false
                    }
                    is UrlState.Valid -> {
                        binding.tilUrl.error = null
                        binding.btnLoad.isEnabled = true
                    }
                    is UrlState.Invalid -> {
                        binding.tilUrl.error = state.reason
                        binding.btnLoad.isEnabled = false
                    }
                }
            }
        }

        // Android scrolls only the text box above the keyboard, so bring the button along
        binding.root.addOnLayoutChangeListener { _, _, top, _, bottom, _, oldTop, _, oldBottom ->
            if (bottom - top < oldBottom - oldTop) view.post { showLoadButton() }
        }

        binding.btnLoad.setOnClickListener {
            val url = binding.etUrl.text?.toString()?.trim() ?: return@setOnClickListener
            val bundle = Bundle().apply { putString("videoUrl", url) }
            findNavController().navigate(R.id.action_home_to_editor, bundle)
        }

        binding.btnPaste.setOnClickListener {
            val clipboard = requireContext().getSystemService(android.content.Context.CLIPBOARD_SERVICE)
                    as android.content.ClipboardManager
            val text = clipboard.primaryClip?.getItemAt(0)?.text?.toString()
            if (!text.isNullOrBlank()) binding.etUrl.setText(text)
        }

        binding.btnPickFile.setOnClickListener {
            pickFile.launch(arrayOf("*/*"))
        }
    }

    private fun setValidating(active: Boolean) {
        binding.btnPickFile.isEnabled = !active
        binding.layoutValidating.visibility = if (active) View.VISIBLE else View.GONE
    }

    private fun showLoadButton() {
        val button = _binding?.takeIf { it.etUrl.hasFocus() }?.btnLoad ?: return
        button.requestRectangleOnScreen(Rect(0, 0, button.width, button.height))
    }

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }
}
