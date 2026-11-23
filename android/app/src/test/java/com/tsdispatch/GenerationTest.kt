package com.tsdispatch

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class GenerationTest {
    @Test
    fun onlyTheLatestTokenIsCurrent() {
        val g = Generation()
        val a = g.next()
        assertTrue(g.isCurrent(a))
        val b = g.next()
        assertFalse(g.isCurrent(a))
        assertTrue(g.isCurrent(b))
    }

    @Test
    fun invalidateDropsEveryToken() {
        val g = Generation()
        val a = g.next()
        g.invalidate()
        assertFalse(g.isCurrent(a))
    }
}
