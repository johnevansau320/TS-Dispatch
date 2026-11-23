package com.tsdispatch

import android.content.Context
import android.content.SharedPreferences

/** The remembered options (stored privately on the device). */
class Settings(ctx: Context) {
    private val p: SharedPreferences = ctx.getSharedPreferences("dispatch", Context.MODE_PRIVATE)

    /** The PC running TS Dispatch: "192.168.1.20" or "192.168.1.20:31379". "demo" shows made-up data. */
    var host: String
        get() = p.getString("host", "") ?: ""
        set(v) { p.edit().putString("host", v.trim()).apply() }
    /** Large text is 1.3 times the normal size. */
    var textLarge: Boolean
        get() = p.getBoolean("textLarge", false)
        set(v) { p.edit().putBoolean("textLarge", v).apply() }
    var checkUpdates: Boolean
        get() = p.getBoolean("updates", true)
        set(v) { p.edit().putBoolean("updates", v).apply() }
    var lastUpdateCheck: Long
        get() = p.getLong("lastCheck", 0L)
        set(v) { p.edit().putLong("lastCheck", v).apply() }
    var skippedVersion: String
        get() = p.getString("skipped", "") ?: ""
        set(v) { p.edit().putString("skipped", v).apply() }
}
