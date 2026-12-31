package app.bd.brand

import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.withStyle
import kotlin.test.Test
import kotlin.test.assertEquals

class WrappedImageTest {
    private val text = "one two three four"
    private val ends = listOf(8, 14, 18)

    private fun split(height: Float, lines: Int = 3) =
        splitWrappedText(text, lines, top = { it * 20f }, end = { ends[it] }, height = height)

    @Test
    fun `lines that start beside the picture stay, the rest go under it`() {
        assertEquals("one two three" to "four", split(30f))
        assertEquals("one two" to "three four", split(20f))
    }

    @Test
    fun `text shorter than the picture stays beside it`() {
        assertEquals(text to "", split(100f))
        assertEquals(text to "", split(30f, lines = 0))
    }

    @Test
    fun `words with their own looks keep them on both sides of the break`() {
        val bold = SpanStyle(fontWeight = FontWeight.Bold)
        val styled = buildAnnotatedString {
            append("one two ")
            withStyle(bold) { append("three four") }
        }
        val (beside, below) = splitWrappedText(styled, 3, top = { it * 20f }, end = { ends[it] }, height = 30f)
        assertEquals("one two three" to "four", beside.text to below.text)
        assertEquals(listOf(bold), beside.spanStyles.map { it.item })
        assertEquals(8 until 13, beside.spanStyles.single().let { it.start until it.end })
        assertEquals(0 until 4, below.spanStyles.single().let { it.start until it.end })
    }
}
