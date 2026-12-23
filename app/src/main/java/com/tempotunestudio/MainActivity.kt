package com.tempotunestudio

import android.content.Intent
import android.content.res.Configuration
import android.os.Bundle
import androidx.activity.enableEdgeToEdge
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.isVisible
import androidx.core.os.bundleOf
import androidx.navigation.fragment.NavHostFragment
import androidx.navigation.navOptions
import androidx.navigation.ui.setupActionBarWithNavController
import com.tempotunestudio.databinding.ActivityMainBinding
import com.tempotunestudio.export.ExportManager
import com.tempotunestudio.utils.sharedMediaUri

class MainActivity : AppCompatActivity() {

    private lateinit var binding: ActivityMainBinding

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        // A fresh start: remove files left behind if the app was killed mid-export
        if (savedInstanceState == null) ExportManager.clearCacheIfIdle(applicationContext)
        binding = ActivityMainBinding.inflate(layoutInflater)
        setContentView(binding.root)
        applySystemBarInsets()
        setSupportActionBar(binding.toolbar)

        val navHost = supportFragmentManager
            .findFragmentById(R.id.nav_host_fragment) as NavHostFragment
        setupActionBarWithNavController(navHost.navController)
        // Home shows the logo and name itself, and landscape needs the height for the editor
        val landscape = resources.configuration.orientation == Configuration.ORIENTATION_LANDSCAPE
        navHost.navController.addOnDestinationChangedListener { _, destination, _ ->
            binding.appBar.isVisible = destination.id != R.id.homeFragment && !landscape
        }

        // After a rotation the editor is restored, so the share is already open
        if (savedInstanceState == null) openSharedMedia(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        openSharedMedia(intent)
    }

    /** Opens a file shared from another app, replacing any video already in the editor. */
    private fun openSharedMedia(intent: Intent?) {
        val uri = sharedMediaUri(intent) ?: return
        val navHost = supportFragmentManager
            .findFragmentById(R.id.nav_host_fragment) as NavHostFragment
        navHost.navController.navigate(
            R.id.editorFragment,
            bundleOf("videoUri" to uri.toString()),
            navOptions { popUpTo(R.id.homeFragment) }
        )
    }

    /** Keeps content clear of the system bars, camera cutout and keyboard. */
    private fun applySystemBarInsets() {
        ViewCompat.setOnApplyWindowInsetsListener(binding.root) { view, insets ->
            val bars = insets.getInsets(
                WindowInsetsCompat.Type.systemBars() or
                    WindowInsetsCompat.Type.displayCutout() or
                    WindowInsetsCompat.Type.ime()
            )
            view.setPadding(bars.left, bars.top, bars.right, bars.bottom)
            WindowInsetsCompat.CONSUMED
        }
    }

    override fun onSupportNavigateUp(): Boolean {
        val navHost = supportFragmentManager
            .findFragmentById(R.id.nav_host_fragment) as NavHostFragment
        return navHost.navController.navigateUp() || super.onSupportNavigateUp()
    }
}
