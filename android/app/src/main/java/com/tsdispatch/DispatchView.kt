package com.tsdispatch

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.text.Spannable
import android.text.SpannableStringBuilder
import android.text.TextUtils
import android.text.style.ForegroundColorSpan
import android.text.style.RelativeSizeSpan
import android.text.style.StyleSpan
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

enum class Dot { GREEN, RED, GREY }

/** The small pieces of display logic that do not need a screen (unit tested). */
object Status {
    /** Green when connected, red when the PC (or the game link) cannot be reached, grey otherwise. */
    fun connectionDot(connection: String, reachable: Boolean): Dot = when {
        !reachable || connection.contains("not reachable", ignoreCase = true) -> Dot.RED
        connection.startsWith("Connected") -> Dot.GREEN
        else -> Dot.GREY
    }

    /** The PC's version when it is newer than this app's, else null. */
    fun windowsNewer(pcVersion: String, current: String): String? {
        val pc = UpdateCheck.version(pcVersion) ?: return null
        val me = UpdateCheck.version(current) ?: return null
        return if (UpdateCheck.newer(pc, me)) pcVersion.trim() else null
    }

    fun unreachableText(address: String) = "Can't reach the dispatcher on $address"

    const val ENTER_ADDRESS = "Tap ⚙ to enter the PC address"
}

/** Counts consecutive failed polls; the PC counts as unreachable only after [threshold] in a row. */
class FailureCounter(private val threshold: Int = 2) {
    private var failures = 0

    /** Records a failed poll; true once the PC should be shown as unreachable. */
    fun failed(): Boolean { failures++; return failures >= threshold }

    fun succeeded() { failures = 0 }
}

private object Theme {
    val background = Color.parseColor("#0E1116")
    val panel = Color.parseColor("#151A22")
    val entry = Color.parseColor("#1B212B")
    val border = Color.parseColor("#2A3240")
    val amber = Color.parseColor("#F0B429")
    val green = Color.parseColor("#5FD38A")
    val red = Color.parseColor("#E5534B")
    val text = Color.parseColor("#E6E9EF")
    val dim = Color.parseColor("#8B95A5")
    val faint = Color.parseColor("#5C6675")
    val off = Color.parseColor("#4A5463")
    val track = Color.parseColor("#242B37")
}

/** The thin progress bar of the load card. */
private class BarView(ctx: Context) : View(ctx) {
    var progress: Float = 0f
        set(v) { field = v; invalidate() }
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    override fun onDraw(c: Canvas) {
        val r = height / 2f
        paint.color = Theme.track
        c.drawRoundRect(RectF(0f, 0f, width.toFloat(), height.toFloat()), r, r, paint)
        if (progress > 0f) {
            paint.color = Theme.amber
            c.drawRoundRect(RectF(0f, 0f, maxOf(height.toFloat(), width * progress), height.toFloat()), r, r, paint)
        }
    }
}

/** Layout B: header, the load card on the left, the radio log on the right, the push-to-talk strip at the bottom. Built in code, no XML. */
class DispatchView(private val ctx: Context, private val textScale: Float, private val onGear: () -> Unit) {
    private val density = ctx.resources.displayMetrics.density
    private fun dp(v: Int) = (v * density).toInt()

    val root = LinearLayout(ctx)

    private val title = text(22f, Theme.text, bold = true)
    private val withLine = text(15f, Theme.dim)
    private val note = text(13f, Theme.amber)
    private val dot = View(ctx)
    private val connection = text(15f, Theme.dim)
    private val loadBox = LinearLayout(ctx)
    private val logBox = LinearLayout(ctx)
    private val scroll = ScrollView(ctx)
    private val pttDot = View(ctx)
    private val hold = text(15f, Theme.dim)
    private val problem = text(15f, Theme.red)
    private val cbRadio = ImageView(ctx)
    private val cbLight = View(ctx)
    private val cbState = text(14f, Theme.dim)

    private var lastLog: List<Line>? = null
    private var lastLoad: Load? = null
    private var haveLoad = false

    init {
        root.orientation = LinearLayout.VERTICAL
        root.setBackgroundColor(Theme.background)
        root.setPadding(dp(24), dp(16), dp(24), dp(14))
        root.addView(header(), LinearLayout.LayoutParams(-1, -2))

        val body = LinearLayout(ctx)
        body.orientation = LinearLayout.HORIZONTAL
        body.weightSum = 100f
        // left card: the load at the top, the CB radio picture and its on/off light at the foot (like the PC window)
        val leftCard = LinearLayout(ctx)
        leftCard.orientation = LinearLayout.VERTICAL
        leftCard.background = card()
        leftCard.setPadding(dp(20), dp(16), dp(20), dp(16))
        loadBox.orientation = LinearLayout.VERTICAL
        leftCard.addView(loadBox, LinearLayout.LayoutParams(-1, -2))
        cbRadio.setImageResource(R.drawable.cb_radio)
        cbRadio.scaleType = ImageView.ScaleType.FIT_END
        // the spare height of the card holds the picture, 200 dp wide at most and sitting on the light below it;
        // a short screen shrinks it instead of hiding the load
        val cbSpace = FrameLayout(ctx)
        cbSpace.addView(cbRadio, FrameLayout.LayoutParams(dp(200), dp(141), Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL))
        cbSpace.addOnLayoutChangeListener { _, _, top, _, bottom, _, _, _, _ ->
            val h = minOf(dp(141), bottom - top).coerceAtLeast(0)
            val lp = cbRadio.layoutParams as FrameLayout.LayoutParams
            if (lp.height != h) { lp.height = h; lp.width = h * 200 / 141; cbSpace.post { cbRadio.layoutParams = lp } }
        }
        leftCard.addView(cbSpace, LinearLayout.LayoutParams(-1, 0, 1f).apply { topMargin = dp(10) })
        val cbRow = LinearLayout(ctx)
        cbRow.orientation = LinearLayout.HORIZONTAL
        cbRow.gravity = Gravity.CENTER
        cbRow.addView(cbLight, LinearLayout.LayoutParams(dp(12), dp(12)).apply { rightMargin = dp(8) })
        cbRow.addView(cbState)
        leftCard.addView(cbRow, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(6) })
        body.addView(leftCard, LinearLayout.LayoutParams(0, -1, 32f).apply { rightMargin = dp(8) })

        logBox.orientation = LinearLayout.VERTICAL
        logBox.background = card()
        logBox.setPadding(dp(20), dp(16), dp(10), dp(12))
        logBox.addView(label("RADIO"))
        scroll.isVerticalScrollBarEnabled = true
        scroll.overScrollMode = View.OVER_SCROLL_NEVER
        scroll.addView(LinearLayout(ctx).apply { orientation = LinearLayout.VERTICAL }, FrameLayout.LayoutParams(-1, -2))
        logBox.addView(scroll, LinearLayout.LayoutParams(-1, 0, 1f).apply { topMargin = dp(8) })
        body.addView(logBox, LinearLayout.LayoutParams(0, -1, 68f).apply { leftMargin = dp(8) })
        root.addView(body, LinearLayout.LayoutParams(-1, 0, 1f).apply { topMargin = dp(14) })

        val strip = LinearLayout(ctx)
        strip.orientation = LinearLayout.HORIZONTAL
        strip.gravity = Gravity.CENTER_VERTICAL
        strip.addView(pttDot, LinearLayout.LayoutParams(dp(14), dp(14)).apply { rightMargin = dp(10); leftMargin = dp(4) })
        hold.isSingleLine = true; hold.ellipsize = TextUtils.TruncateAt.END
        strip.addView(hold, LinearLayout.LayoutParams(0, -2, 1f))
        problem.isSingleLine = true; problem.ellipsize = TextUtils.TruncateAt.END
        strip.addView(problem, LinearLayout.LayoutParams(-2, -2).apply { leftMargin = dp(16) })
        root.addView(strip, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(12) })

        showLoad(null)
        setPtt("idle", "", null)
        setConnection("", Dot.GREY)
        setCb(false)
    }

    private fun header(): View {
        val row = LinearLayout(ctx)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        val left = LinearLayout(ctx)
        left.orientation = LinearLayout.HORIZONTAL
        left.gravity = Gravity.BOTTOM
        left.addView(title)
        withLine.isSingleLine = true; withLine.ellipsize = TextUtils.TruncateAt.END
        left.addView(withLine, LinearLayout.LayoutParams(-2, -2).apply { leftMargin = dp(14) })
        row.addView(left, LinearLayout.LayoutParams(0, -2, 1f))

        val right = LinearLayout(ctx)
        right.orientation = LinearLayout.VERTICAL
        right.gravity = Gravity.END
        val conn = LinearLayout(ctx)
        conn.gravity = Gravity.CENTER_VERTICAL
        conn.addView(dot, LinearLayout.LayoutParams(dp(11), dp(11)).apply { rightMargin = dp(9) })
        connection.isSingleLine = true; connection.ellipsize = TextUtils.TruncateAt.END
        conn.addView(connection)
        right.addView(conn)
        note.visibility = View.GONE
        right.addView(note, LinearLayout.LayoutParams(-2, -2).apply { topMargin = dp(2) })
        row.addView(right, LinearLayout.LayoutParams(-2, -2).apply { rightMargin = dp(14) })

        val gear = TextView(ctx)
        gear.text = "⚙︎"
        gear.setTextSize(TypedValue.COMPLEX_UNIT_SP, 24f * textScale)
        gear.setTextColor(Theme.text)
        gear.gravity = Gravity.CENTER
        gear.contentDescription = "Settings"
        gear.background = GradientDrawable().apply { cornerRadius = dp(6).toFloat(); setColor(Theme.panel); setStroke(dp(1), Theme.border) }
        gear.setOnClickListener { onGear() }
        row.addView(gear, LinearLayout.LayoutParams(dp(48), dp(40)))
        return row
    }

    private fun text(sp: Float, color: Int, bold: Boolean = false) = TextView(ctx).apply {
        setTextSize(TypedValue.COMPLEX_UNIT_SP, sp * textScale)
        setTextColor(color)
        if (bold) typeface = Typeface.DEFAULT_BOLD
        includeFontPadding = false
    }

    private fun label(s: String) = text(12f, Theme.amber).apply { text = s; letterSpacing = 0.08f }

    private fun card() = GradientDrawable().apply { cornerRadius = dp(10).toFloat(); setColor(Theme.panel); setStroke(dp(1), Theme.border) }

    private fun dotDrawable(color: Int) = GradientDrawable().apply { shape = GradientDrawable.OVAL; setColor(color) }

    // ---- header ----

    fun setHeader(driver: String, dispatcher: String, region: String) {
        val sb = SpannableStringBuilder("DISPATCH")
        sb.setSpan(ForegroundColorSpan(Theme.amber), 0, sb.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
        if (driver.isNotBlank()) sb.append(" · ").append(driver)
        title.text = sb
        val parts = listOf(dispatcher, region).filter { it.isNotBlank() }
        withLine.text = if (parts.isEmpty()) "" else "with " + parts.joinToString(", ")
    }

    fun setConnection(textValue: String, kind: Dot) {
        connection.text = textValue
        dot.background = dotDrawable(when (kind) { Dot.GREEN -> Theme.green; Dot.RED -> Theme.red; Dot.GREY -> Theme.off })
    }

    fun setNote(s: String) {
        note.text = s
        note.visibility = if (s.isEmpty()) View.GONE else View.VISIBLE
    }

    // ---- push to talk strip ----

    fun setPtt(ptt: String, holdText: String, problemText: String?) {
        pttDot.background = dotDrawable(when (ptt) { "talking" -> Theme.green; "speaking" -> Theme.amber; else -> Theme.off })
        hold.text = holdText
        problem.text = problemText ?: ""
        problem.visibility = if (problemText.isNullOrEmpty()) View.GONE else View.VISIBLE
    }

    // ---- CB light ----

    /** Green light and a bright radio when CB chatter is on in the PC app; a dark light and a faded radio when off. */
    fun setCb(on: Boolean) {
        cbLight.background = dotDrawable(if (on) Theme.green else Theme.off)
        cbRadio.alpha = if (on) 1f else 0.45f
        cbState.text = if (on) "CB chatter on" else "CB chatter off"
        cbState.setTextColor(if (on) Theme.text else Theme.dim)
        cbRadio.contentDescription = cbState.text
    }

    // ---- load card ----

    fun showLoad(load: Load?) {
        if (haveLoad && load == lastLoad) return
        haveLoad = true; lastLoad = load
        loadBox.removeAllViews()
        loadBox.addView(label("CURRENT LOAD"))
        if (load == null) {
            loadBox.addView(text(22f, Theme.dim).apply { text = "No load" }, LinearLayout.LayoutParams(-2, -2).apply { topMargin = dp(12) })
            return
        }
        loadBox.addView(text(26f, Theme.text, bold = true).apply { text = load.cargo }, LinearLayout.LayoutParams(-2, -2).apply { topMargin = dp(12) })
        if (load.massPay.isNotBlank()) loadBox.addView(text(15f, Theme.dim).apply { text = load.massPay }, LinearLayout.LayoutParams(-2, -2).apply { topMargin = dp(6) })
        loadBox.addView(text(18f, Theme.text).apply { text = load.from }, LinearLayout.LayoutParams(-2, -2).apply { topMargin = dp(22) })
        loadBox.addView(text(16f, Theme.faint).apply { text = "↓" }, LinearLayout.LayoutParams(-2, -2).apply { topMargin = dp(2); bottomMargin = dp(2) })
        loadBox.addView(text(18f, Theme.text).apply { text = load.to })
        load.progress?.let { p ->
            loadBox.addView(BarView(ctx).also { it.progress = p }, LinearLayout.LayoutParams(-1, dp(8)).apply { topMargin = dp(22) })
        }
        if (load.distance.isNotBlank()) loadBox.addView(text(16f, Theme.text).apply { text = load.distance }, LinearLayout.LayoutParams(-2, -2).apply { topMargin = dp(12) })
        if (load.due.isNotBlank() || load.dueState.isNotBlank()) {
            val sb = SpannableStringBuilder(load.due)
            if (load.dueState.isNotBlank()) {
                if (sb.isNotEmpty()) sb.append(" · ")
                val start = sb.length
                sb.append(load.dueState)
                val c = when (load.dueState) { "on time" -> Theme.green; "tight" -> Theme.amber; "late" -> Theme.red; else -> Theme.text }
                sb.setSpan(StyleSpan(Typeface.BOLD), start, sb.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
                sb.setSpan(ForegroundColorSpan(c), start, sb.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
            }
            loadBox.addView(text(15f, Theme.dim).apply { text = sb }, LinearLayout.LayoutParams(-2, -2).apply { topMargin = dp(4) })
        }
    }

    // ---- radio log ----

    /** Rebuilds the entries, newest at the top. Stays at the top when it was at the top; scrolled down to read older
     *  lines, the view moves with them so new lines above do not push the text being read. */
    fun showLog(log: List<Line>) {
        if (log == lastLog) return
        val first = lastLog == null
        lastLog = log
        val list = scroll.getChildAt(0) as LinearLayout
        val atTop = first || scroll.scrollY < dp(48)
        val keepY = scroll.scrollY
        val oldHeight = list.height
        list.removeAllViews()
        for (l in log.asReversed()) list.addView(entry(l), LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(8); rightMargin = dp(10) })
        scroll.post { if (atTop) scroll.scrollTo(0, 0) else scroll.scrollTo(0, keepY + (list.height - oldHeight).coerceAtLeast(0)) }
    }

    private fun entry(l: Line): View {
        val color = when (l.who) { "dispatch" -> Theme.amber; "driver" -> Theme.green; else -> Theme.dim }
        val row = LinearLayout(ctx)
        row.background = GradientDrawable().apply { cornerRadius = dp(4).toFloat(); setColor(Theme.entry) }
        row.addView(View(ctx).apply { setBackgroundColor(color) }, LinearLayout.LayoutParams(dp(3), -1))
        val sb = SpannableStringBuilder(l.name)
        sb.setSpan(StyleSpan(Typeface.BOLD), 0, sb.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
        sb.setSpan(ForegroundColorSpan(color), 0, sb.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
        sb.append("  ")
        val t = sb.length
        sb.append(l.time)
        sb.setSpan(ForegroundColorSpan(Theme.faint), t, sb.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
        sb.setSpan(RelativeSizeSpan(0.8f), t, sb.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
        sb.append("  ").append(l.text)
        val tv = text(18f, Theme.text)
        tv.text = sb
        tv.setLineSpacing(0f, 1.1f)
        tv.includeFontPadding = true
        tv.setPadding(dp(12), dp(8), dp(12), dp(8))
        row.addView(tv, LinearLayout.LayoutParams(0, -2, 1f))
        return row
    }
}
