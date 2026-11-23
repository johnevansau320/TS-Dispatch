package com.tsdispatch

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.text.InputType
import android.view.GestureDetector
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager
import android.widget.CheckBox
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import java.net.HttpURLConnection
import java.net.URL

/** Hands out a new token on every start and invalidates the old one on stop/restart, so a stale poll can never report. */
class Generation {
    private val current = java.util.concurrent.atomic.AtomicInteger(0)
    fun next(): Int = current.incrementAndGet()
    fun invalidate() { current.incrementAndGet() }
    fun isCurrent(token: Int): Boolean = current.get() == token
}

/**
 * Asks the PC for /state once a second on its own thread (made-up data for "demo").
 * Display only: it never sends anything but a GET. [onState] or [onDown] is called on the poll thread with the
 * token of the run that produced it; callers drop results whose token is no longer [isCurrent].
 */
class Poller(
    private val host: () -> String,
    private val onState: (DispatchState, Int) -> Unit,
    private val onDown: (address: String, Int) -> Unit,
) {
    private val gen = Generation()
    @Volatile private var thread: Thread? = null

    fun isCurrent(token: Int) = gen.isCurrent(token)

    /** (Re)starts polling; any earlier run is invalidated, so its in-flight result is dropped. */
    @Synchronized fun start() {
        stop()
        if (Address.isBlank(host())) return      // fresh install: nothing to poll
        val token = gen.next()
        val t = Thread {
            while (gen.isCurrent(token)) {
                val began = System.currentTimeMillis()
                poll(token)
                val wait = INTERVAL_MS - (System.currentTimeMillis() - began)
                if (wait > 0) try { Thread.sleep(wait) } catch (e: InterruptedException) { /* loop condition decides */ }
            }
        }
        t.isDaemon = true
        thread = t
        t.start()
    }

    @Synchronized fun stop() { gen.invalidate(); thread?.interrupt(); thread = null }

    private fun poll(token: Int) {
        val url = Address.url(host())
        if (url == null) { if (gen.isCurrent(token)) onState(Demo.state(System.currentTimeMillis()), token); return }
        val state = try { fetch(url) } catch (e: Exception) { null }
        if (!gen.isCurrent(token)) return
        if (state != null) onState(state, token) else onDown(url.removePrefix("http://").removeSuffix("/state"), token)
    }

    private fun fetch(url: String): DispatchState {
        val c = URL(url).openConnection() as HttpURLConnection
        try {
            c.connectTimeout = TIMEOUT_MS; c.readTimeout = TIMEOUT_MS; c.useCaches = false
            c.setRequestProperty("Accept", "application/json")
            if (c.responseCode != 200) throw java.io.IOException("HTTP ${c.responseCode}")
            return StateParser.parse(c.inputStream.bufferedReader(Charsets.UTF_8).use { it.readText() })
        } finally { c.disconnect() }
    }

    companion object {
        const val INTERVAL_MS = 1000L
        const val TIMEOUT_MS = 1500
    }
}

class MainActivity : Activity() {
    private lateinit var settings: Settings
    private lateinit var view: DispatchView
    private lateinit var poller: Poller
    private val ui = Handler(Looper.getMainLooper())

    private var lastState: DispatchState? = null
    private var lastSeq = -1L
    private var reachable = true
    private var unreachableShown = false
    private val failures = FailureCounter()
    private var update: UpdateInfo? = null
    private var bannerOffered = false
    private var gestures: GestureDetector? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        settings = Settings(this)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        buildView()
        poller = Poller({ settings.host },
            { s, t -> ui.post { if (!isFinishing && !isDestroyed && poller.isCurrent(t)) onState(s) } },
            { a, t -> ui.post { if (!isFinishing && !isDestroyed && poller.isCurrent(t)) onDown(a) } })
        gestures = GestureDetector(this, object : GestureDetector.SimpleOnGestureListener() {
            override fun onLongPress(e: MotionEvent) { showSettings() }
        })
    }

    /** A long press anywhere opens the settings too (the same as the gear). Touches still reach the views. */
    override fun dispatchTouchEvent(ev: MotionEvent): Boolean {
        gestures?.onTouchEvent(ev)
        return super.dispatchTouchEvent(ev)
    }

    private fun buildView() {
        view = DispatchView(this, if (settings.textLarge) 1.3f else 1f) { showSettings() }
        setContentView(view.root)
        applyAll()
    }

    @Suppress("DEPRECATION")
    private fun immersive() {
        window.decorView.systemUiVisibility = View.SYSTEM_UI_FLAG_FULLSCREEN or View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY or
            View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN or View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION or View.SYSTEM_UI_FLAG_LAYOUT_STABLE
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) { super.onWindowFocusChanged(hasFocus); if (hasFocus) immersive() }

    override fun onResume() {
        super.onResume()
        immersive()
        poller.start()
        maybeCheckUpdate()
    }

    override fun onPause() {
        super.onPause()
        poller.stop()
    }

    override fun onDestroy() {
        poller.stop()
        ui.removeCallbacksAndMessages(null)
        super.onDestroy()
    }

    // ---- showing the state ----

    /** Draws the whole screen from the last state (after the view was rebuilt, or the host changed). */
    private fun applyAll() {
        if (Address.isBlank(settings.host)) { drawNoAddress(); updateNote(); return }
        val s = lastState
        if (s != null) draw(s)
        if (!reachable) drawUnreachable(lastAddress)
        else if (s == null) view.setConnection("Connecting...", Dot.GREY)
        updateNote()
    }

    private var lastAddress = ""

    /** Fresh install: no address yet, so no data and no polling. */
    private fun drawNoAddress() {
        view.setHeader("", "", "")
        view.setConnection(Status.ENTER_ADDRESS, Dot.GREY)
        view.showLoad(null)
        view.showLog(emptyList())
        view.setPtt("idle", "", null)
        view.setCb(false)
    }

    private fun onState(s: DispatchState) {
        failures.succeeded()
        val wasDown = !reachable || unreachableShown
        reachable = true; unreachableShown = false
        // redraw only when something changed: a new seq, or the PC was away a moment ago
        if (s.seq == lastSeq && !wasDown && lastState != null) return
        lastSeq = s.seq
        lastState = s
        draw(s)
        updateNote()
    }

    private fun draw(s: DispatchState) {
        view.setHeader(s.driver, s.dispatcher, s.region)
        view.setConnection(s.connection, Status.connectionDot(s.connection, true))
        view.showLoad(s.load)
        view.showLog(s.log)
        view.setPtt(s.ptt, s.hold, s.problem)
        view.setCb(s.cb)
    }

    private fun onDown(address: String) {
        lastAddress = address
        if (!failures.failed()) return          // one missed poll is not an outage
        if (!reachable && unreachableShown) return
        reachable = false; unreachableShown = true
        drawUnreachable(address)
    }

    private fun drawUnreachable(address: String) {
        view.setConnection(Status.unreachableText(address), Dot.RED)
    }

    private fun updateNote() {
        val notes = ArrayList<String>()
        lastState?.let { s -> Status.windowsNewer(s.version, BuildConfig.VERSION_NAME)?.let { notes.add("Windows app is newer ($it)") } }
        update?.let { notes.add("Update ${it.latest} available - open the settings") }
        view.setNote(notes.joinToString("  ·  "))
    }

    // ---- settings ----

    private fun showSettings() {
        val pad = (20 * resources.displayMetrics.density).toInt()
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.setPadding(pad, pad / 2, pad, 0)
        val input = EditText(this)
        input.inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI
        input.setSingleLine()
        input.setText(settings.host)
        input.hint = "e.g. 192.168.1.20, or demo"
        val large = CheckBox(this).apply { text = "Large text"; isChecked = settings.textLarge }
        val updates = CheckBox(this).apply { text = "Check for updates"; isChecked = settings.checkUpdates }
        val version = TextView(this).apply { text = "TS Dispatch ${BuildConfig.VERSION_NAME}"; setPadding(0, pad / 2, 0, 0) }
        box.addView(TextView(this).apply { text = "PC address" })
        box.addView(input)
        box.addView(large)
        box.addView(updates)
        box.addView(version)

        fun save(): Boolean {
            val hostChanged = input.text.toString().trim() != settings.host
            val sizeChanged = large.isChecked != settings.textLarge
            settings.host = input.text.toString()
            settings.textLarge = large.isChecked
            settings.checkUpdates = updates.isChecked
            if (hostChanged) { lastSeq = -1L; lastState = null; reachable = true; unreachableShown = false; failures.succeeded(); poller.start() }
            if (sizeChanged || hostChanged) buildView()
            if (!updates.isChecked) { update = null; updateNote() }
            return hostChanged
        }

        AlertDialog.Builder(this).setTitle("TS Dispatch").setView(box)
            .setPositiveButton("Save") { _, _ -> save(); maybeCheckUpdate() }
            .setNeutralButton("Check for updates now") { _, _ -> save(); maybeCheckUpdate(true) }
            .setNegativeButton("Cancel", null).show()
    }

    // ---- GitHub update check: at most once a day, nothing is downloaded; the note offers to open the release page ----

    private fun maybeCheckUpdate(force: Boolean = false) {
        if (!settings.checkUpdates && !force) return
        val now = System.currentTimeMillis()
        if (!force && now - settings.lastUpdateCheck < 24L * 3600 * 1000) { showBanner(); return }
        settings.lastUpdateCheck = now
        Thread {
            val found = try { UpdateCheck.check(BuildConfig.VERSION_NAME) } catch (e: Exception) { null }
            ui.post {
                if (isFinishing || isDestroyed) return@post
                update = found
                updateNote()
                if (found != null && (force || found.latest != settings.skippedVersion)) showBanner()
                else if (force) AlertDialog.Builder(this).setMessage("You have the latest version, or the check could not reach GitHub.").setPositiveButton("OK", null).show()
            }
        }.start()
    }

    private fun showBanner() {
        val u = update ?: return
        updateNote()
        if (bannerOffered) return
        bannerOffered = true
        AlertDialog.Builder(this).setTitle("Update available").setMessage("Version ${u.latest} is available. Open the download page?")
            .setPositiveButton("Open") { _, _ -> startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(u.pageUrl))) }
            .setNeutralButton("Skip this version") { _, _ -> settings.skippedVersion = u.latest; update = null; updateNote() }
            .setNegativeButton("Later", null).show()
    }
}
