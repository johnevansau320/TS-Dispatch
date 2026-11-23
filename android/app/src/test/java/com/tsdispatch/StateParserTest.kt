package com.tsdispatch

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class StateParserTest {
    private fun resource(name: String): String =
        javaClass.classLoader!!.getResourceAsStream(name)!!.readBytes().toString(Charsets.UTF_8)

    @Test
    fun fullState() {
        val s = StateParser.parse(resource("state.json"))
        assertEquals("1.0.0", s.version)
        assertEquals(7L, s.seq)
        assertEquals("Mark", s.driver)
        assertEquals("Mike", s.dispatcher)
        assertEquals("West Coast Operations", s.region)
        assertEquals("Connected to ATS", s.connection)
        assertEquals("ATS", s.game)
        assertEquals("idle", s.ptt)
        assertEquals("Hold Wheel button 12 to call dispatch", s.hold)
        assertEquals("Trailer brakes need attention", s.problem)
        val load = s.load!!
        assertEquals("Heavy machinery", load.cargo)
        assertEquals("39,683 lb · \$14,200", load.massPay)
        assertEquals("Phoenix", load.from)
        assertEquals("Los Angeles", load.to)
        assertEquals(0.64f, load.progress!!, 0.0001f)
        assertEquals("132 mi left", load.distance)
        assertEquals("Due 18:40", load.due)
        assertEquals("on time", load.dueState)
        assertEquals(4, s.log.size)
        assertEquals(
            Line("17:02", "dispatch", "Mike", "Mark, dispatch. You have 132 miles left to Los Angeles and you are on time."),
            s.log[0],
        )
        assertEquals(Line("17:03", "driver", "You", "10-4, rolling."), s.log[1])
        assertEquals("chatter", s.log[2].who)
        assertEquals("Chatter", s.log[2].name)
        assertTrue(s.log[2].text.contains("Kraków"))
        assertEquals(Line("17:06", "dispatch", "Mike", "Copy that, Mark. Keep it smooth."), s.log[3])
    }

    @Test
    fun toleratesLeadingBom() {
        assertEquals(7L, StateParser.parse("﻿" + resource("state.json")).seq)
    }

    @Test
    fun nullLoad() {
        val s = StateParser.parse(
            """{"version":"1.0.0","seq":1,"driver":"D","dispatcher":"M","region":"R","connection":"c","game":"ETS2","load":null,"ptt":"talking","hold":"h","problem":null,"log":[]}"""
        )
        assertNull(s.load)
        assertNull(s.problem)
        assertEquals("talking", s.ptt)
        assertEquals("ETS2", s.game)
        assertTrue(s.log.isEmpty())
    }

    @Test
    fun nullProgress() {
        val s = StateParser.parse(
            """{"load":{"cargo":"c","massPay":"m","from":"a","to":"b","progress":null,"distance":"","due":"","dueState":""}}"""
        )
        assertNotNull(s.load)
        assertNull(s.load!!.progress)
    }

    @Test
    fun missingAndUnknownFields() {
        val s = StateParser.parse("""{"seq":3,"ptt":"shouting","extra":1}""")
        assertEquals(3L, s.seq)
        assertEquals("idle", s.ptt)
        assertTrue(s.log.isEmpty())
        assertNull(s.load)
        assertNull(s.problem)
        assertEquals("", s.driver)
        assertEquals("", s.version)
    }

    @Test
    fun addressForms() {
        assertEquals("http://192.168.1.20:31379/state", Address.url("192.168.1.20"))
        assertEquals("http://pc:4000/state", Address.url("pc:4000"))
        assertEquals("http://x:1/state", Address.url("http://x:1/"))
        assertNull(Address.url("demo"))
        assertNull(Address.url(""))
        assertNull(Address.url("  DEMO "))
        assertEquals("http://pc:31379/state", Address.url(" http://pc/state "))
        assertTrue(Address.isBlank("  "))
        assertTrue(Address.isBlank(""))
        assertFalse(Address.isBlank("pc"))
        assertFalse(Address.isBlank("demo"))
        assertTrue(Address.isDemo(" DeMo "))
        assertFalse(Address.isDemo(""))
        assertFalse(Address.isDemo("10.0.0.2"))
    }

    @Test
    fun demoStory() {
        val s = Demo.state(0L)
        assertEquals("Mike", s.dispatcher)
        assertEquals("Phoenix", s.load!!.from)
        assertEquals("Los Angeles", s.load!!.to)
        assertEquals(4, s.log.size)
        assertEquals(5, Demo.state(10_000L).log.size)
        assertTrue(Demo.state(10_000L).seq > s.seq)
    }

    private fun progressOf(raw: String) = StateParser.parse(
        """{"load":{"cargo":"c","massPay":"m","from":"a","to":"b","progress":$raw,"distance":"","due":"","dueState":""}}"""
    ).load!!.progress

    @Test
    fun nonNumericProgressIsNullNotNaN() {
        assertNull(progressOf("\"abc\""))
        assertNull(progressOf("\"\""))
        assertNull(progressOf("true"))
        assertNull(progressOf("{}"))
    }

    @Test
    fun progressIsClampedToZeroOne() {
        assertEquals(1f, progressOf("1.7")!!, 0f)
        assertEquals(0f, progressOf("-0.3")!!, 0f)
        assertEquals(0.5f, progressOf("0.5")!!, 0f)
        assertEquals(0f, progressOf("0")!!, 0f)
    }

    @Test
    fun cbFlag() {
        assertTrue(StateParser.parse("""{"cb":true}""").cb)
        assertFalse(StateParser.parse("""{"cb":false}""").cb)
        assertFalse(StateParser.parse("""{"seq":1}""").cb)       // an older PC app sends no flag: shown as off
        assertFalse(StateParser.parse("""{"cb":null}""").cb)
        assertTrue(Demo.state(0L).cb)
    }

    @Test
    fun emptyProblemIsNull() {
        assertNull(StateParser.parse("""{"problem":""}""").problem)
        assertEquals("x", StateParser.parse("""{"problem":"x"}""").problem)
    }
}
