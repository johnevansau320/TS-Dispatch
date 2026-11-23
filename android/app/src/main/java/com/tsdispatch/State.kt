package com.tsdispatch

import org.json.JSONObject

data class Line(val time: String, val who: String, val name: String, val text: String)

data class Load(
    val cargo: String,
    val massPay: String,
    val from: String,
    val to: String,
    val progress: Float?,
    val distance: String,
    val due: String,
    val dueState: String,
)

data class DispatchState(
    val version: String,
    val seq: Long,
    val driver: String,
    val dispatcher: String,
    val region: String,
    val connection: String,
    val game: String,
    val load: Load?,
    val ptt: String, // idle | talking | speaking
    val hold: String,
    val problem: String?,
    val log: List<Line>,
    val cb: Boolean = false, // CB chatter switched on in the PC app's Settings
)

object StateParser {
    private val pttValues = setOf("idle", "talking", "speaking")

    fun parse(json: String): DispatchState {
        val o = JSONObject(json.trimStart('﻿'))
        val ptt = o.str("ptt")
        val loadObj = o.optJSONObject("load")
        val logArr = o.optJSONArray("log")
        val log = ArrayList<Line>()
        if (logArr != null) {
            for (i in 0 until logArr.length()) {
                val l = logArr.optJSONObject(i) ?: continue
                log.add(Line(l.str("time"), l.str("who"), l.str("name"), l.str("text")))
            }
        }
        return DispatchState(
            version = o.str("version"),
            seq = o.optLong("seq", 0L),
            driver = o.str("driver"),
            dispatcher = o.str("dispatcher"),
            region = o.str("region"),
            connection = o.str("connection"),
            game = o.str("game"),
            load = loadObj?.let {
                Load(
                    cargo = it.str("cargo"),
                    massPay = it.str("massPay"),
                    from = it.str("from"),
                    to = it.str("to"),
                    progress = progressOf(it),
                    distance = it.str("distance"),
                    due = it.str("due"),
                    dueState = it.str("dueState"),
                )
            },
            ptt = if (ptt in pttValues) ptt else "idle",
            hold = o.str("hold"),
            problem = o.str("problem").ifEmpty { null },
            log = log,
            cb = !o.isNull("cb") && o.optBoolean("cb", false),
        )
    }

    // A number clamped to 0..1; null (missing, null, text, NaN) when it is not a number.
    private fun progressOf(o: JSONObject): Float? {
        val d = o.optDouble("progress", Double.NaN)
        return if (d.isNaN()) null else d.coerceIn(0.0, 1.0).toFloat()
    }

    // optString would turn a JSON null into the text "null"; missing and null both become "".
    private fun JSONObject.str(key: String): String = if (isNull(key)) "" else optString(key, "")
}

object Demo {
    private val base = listOf(
        Line("17:02", "dispatch", "Mike", "Mark, dispatch. You have 132 miles left to Los Angeles and you are on time."),
        Line("17:03", "driver", "You", "10-4, rolling."),
        Line("17:05", "chatter", "Chatter", "Heads up on the I-10, slow traffic near the grade."),
        Line("17:06", "dispatch", "Mike", "Copy that, Mark. Keep it smooth."),
    )
    private val extra = listOf(
        Line("17:08", "driver", "You", "Dispatch, radio check."),
        Line("17:08", "dispatch", "Mike", "Loud and clear, Mark. Still on time."),
        Line("17:10", "chatter", "Chatter", "Scale is open at the next exit."),
        Line("17:12", "dispatch", "Mike", "Mark, dispatch. Fuel stop coming up in 40 miles if you need it."),
    )

    /** A made-up, slowly advancing story: every 10 s one more log line appears (up to 8). */
    fun state(nowMs: Long): DispatchState {
        val step = (nowMs.coerceAtLeast(0L) / 10_000L).toInt()
        val lines = base + extra.take(step.coerceAtMost(extra.size))
        return DispatchState(
            version = BuildConfig.VERSION_NAME,
            seq = 1L + step,
            driver = "Mark",
            dispatcher = "Mike",
            region = "West Coast Operations",
            connection = "Demo data",
            game = "ATS",
            load = Load(
                cargo = "Heavy machinery",
                massPay = "39,683 lb · \$14,200",
                from = "Phoenix",
                to = "Los Angeles",
                progress = 0.64f,
                distance = "132 mi left",
                due = "Due 18:40",
                dueState = "on time",
            ),
            ptt = "idle",
            hold = "Hold Wheel button 12 to call dispatch",
            problem = null,
            log = lines,
            cb = true,
        )
    }
}

object Address {
    const val DEFAULT_PORT = 31379

    /** True when nothing is entered yet (a fresh install): no polling, no data. */
    fun isBlank(setting: String) = setting.trim().isEmpty()

    /** True only for an explicit "demo" (any case): made-up data. */
    fun isDemo(setting: String) = setting.trim().equals("demo", ignoreCase = true)

    /** "host" or "host:port" (a scheme, path and trailing slash are tolerated). "demo" or blank gives null. */
    fun url(setting: String): String? {
        val t = setting.trim()
        if (t.isEmpty() || t.equals("demo", ignoreCase = true)) return null
        val hostPort = t.substringAfter("://").substringBefore('/').trim()
        val host = hostPort.substringBefore(':')
        if (host.isEmpty()) return null
        val port = hostPort.substringAfter(':', "").toIntOrNull() ?: DEFAULT_PORT
        return "http://$host:$port/state"
    }
}
