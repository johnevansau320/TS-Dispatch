package com.tsdispatch

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class StatusTest {
    @Test
    fun dotColours() {
        assertEquals(Dot.GREEN, Status.connectionDot("Connected to ATS", true))
        assertEquals(Dot.RED, Status.connectionDot("Connected to ATS", false))
        assertEquals(Dot.RED, Status.connectionDot("Telemetry server not reachable", true))
        assertEquals(Dot.GREY, Status.connectionDot("Demo data", true))
        assertEquals(Dot.GREY, Status.connectionDot("Waiting for the game", true))
        assertEquals(Dot.GREY, Status.connectionDot("", true))
    }

    @Test
    fun windowsNewerNote() {
        assertEquals("1.1.0", Status.windowsNewer("1.1.0", "1.0.0"))
        assertNull(Status.windowsNewer("1.0.0", "1.0.0"))
        assertNull(Status.windowsNewer("0.9.0", "1.0.0"))
        assertNull(Status.windowsNewer("", "1.0.0"))
        assertNull(Status.windowsNewer("garbage", "1.0.0"))
    }

    @Test
    fun unreachableLine() {
        assertEquals("Can't reach the dispatcher on 10.0.2.2:31379", Status.unreachableText("10.0.2.2:31379"))
    }

    @Test
    fun unreachableOnlyAfterTwoConsecutiveFailures() {
        val c = FailureCounter()
        assertFalse(c.failed())
        assertTrue(c.failed())
        assertTrue(c.failed())
        c.succeeded()
        assertFalse(c.failed())        // a success resets the count
        assertTrue(c.failed())
    }

    @Test
    fun enterAddressLine() {
        assertEquals("Tap ⚙ to enter the PC address", Status.ENTER_ADDRESS)
    }
}
