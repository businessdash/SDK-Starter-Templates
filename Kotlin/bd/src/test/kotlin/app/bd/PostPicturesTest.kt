package app.bd

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.double
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlin.math.abs
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertIs
import kotlin.test.assertTrue

/**
 * A post's pictures at the writer's width and side. `wrapped-image-parity.json`
 * holds the SDK's answers; the Swift, Flutter, React Native and Windows apps
 * replay the same file.
 */
class PostPicturesTest {
    private val answers = Json.parseToJsonElement(
        PostPicturesTest::class.java.getResource("/wrapped-image-parity.json")!!.readText(),
    ).jsonObject

    private fun layout(json: JsonObject) = PostPictureLayout(
        PostPictureLayout.Size.entries.first { it.css == json.getValue("size").jsonPrimitive.content },
        side(json),
    )

    private fun side(json: JsonObject) =
        PostPictureLayout.Side.valueOf(json.getValue("side").jsonPrimitive.content.replaceFirstChar { it.uppercase() })

    @Test
    fun `reads a picture's width and side as the SDK does`() {
        assertEquals(PostPictureLayout.COLLAPSE_BELOW, answers.getValue("collapseBelow").jsonPrimitive.double)
        val cases = answers.getValue("classes").jsonArray
        assertTrue(cases.size >= 16)
        val misses = cases.map { it.jsonObject }.mapNotNull { case ->
            val input = case.getValue("classes").let { if (it is JsonNull) null else it.jsonPrimitive.content }
            val want = case.getValue("layout").let { if (it is JsonNull) null else layout(it.jsonObject) }
            val got = PostPictureLayout.fromClasses(input)
            if (got == want) null else "$input: want $want, got $got"
        }
        assertEquals(emptyList(), misses)
    }

    @Test
    fun `puts a picture in a column as the SDK does`() {
        val cases = answers.getValue("fits").jsonArray
        assertTrue(cases.size >= 12)
        val misses = cases.map { it.jsonObject }.mapNotNull { case ->
            val want = case.getValue("fit").jsonObject
            val got = layout(case).fit(
                case.getValue("column").jsonPrimitive.double,
                case.getValue("collapseBelow").jsonPrimitive.double,
            )
            val same = abs(got.width - want.getValue("width").jsonPrimitive.double) < 1e-9 &&
                got.side == side(want) &&
                got.wraps == want.getValue("wraps").jsonPrimitive.boolean
            if (same) null else "$case: got $got"
        }
        assertEquals(emptyList(), misses)
    }

    @Test
    fun `a post's pictures carry their layout`() {
        val blocks = PostBlocks.from(
            """<img src="https://img.example/a.jpg" alt="Oven" class="bd-img-third bd-img-left">""" +
                """<img src="https://img.example/b.jpg" class="bd-img-full"><img src="https://img.example/c.jpg">""",
        )
        assertEquals(
            listOf(
                PostBlock.Image(
                    "https://img.example/a.jpg", "Oven",
                    PostPictureLayout(PostPictureLayout.Size.Third, PostPictureLayout.Side.Left),
                ),
                PostBlock.Image("https://img.example/b.jpg", "", PostPictureLayout.Whole),
                PostBlock.Image("https://img.example/c.jpg", ""),
            ),
            blocks,
        )
    }

    private fun rows(html: String) = PostLayout.rows(PostBlocks.from(html))

    private val picture = """<img src="https://img.example/a.jpg" alt="Oven" class="bd-img-half bd-img-left">"""

    @Test
    fun `text, smaller headings and lists sit beside the picture`() {
        val rows = rows(
            """<figure>$picture<figcaption>Our oven</figcaption></figure><p>One</p><h3>Small</h3>""" +
                """<ul><li>A</li></ul><p>Two</p><h2>Next</h2><p>Three</p>""",
        )
        assertEquals(3, rows.size)
        val first = assertIs<PostRow.Picture>(rows[0])
        assertEquals(PostPictureLayout(PostPictureLayout.Size.Half, PostPictureLayout.Side.Left), first.layout)
        assertEquals("Our oven", first.caption?.text?.plainText())
        assertEquals(
            listOf(PostBlock.Paragraph::class, PostBlock.Heading::class, PostBlock.ItemList::class, PostBlock.Paragraph::class),
            first.beside.map { it::class },
        )
        // A section heading starts below it, and so does everything after.
        assertIs<PostBlock.Heading>(assertIs<PostRow.One>(rows[1]).block)
        assertIs<PostBlock.Paragraph>(assertIs<PostRow.One>(rows[2]).block)
    }

    @Test
    fun `a quote, code, a table, a line, a form or another picture starts below it`() {
        for (next in listOf(
            "<blockquote>Q</blockquote>",
            "<pre>code</pre>",
            "<table><tr><td>1</td></tr></table>",
            "<hr>",
            """<div class="bd-form-embed bd-form--x"><a href="https://acme.example/f/x">X</a></div>""",
            """<img src="https://img.example/b.jpg" class="bd-img-third bd-img-left">""",
        )) {
            val rows = rows("$picture$next<p>After</p>")
            assertEquals(emptyList(), assertIs<PostRow.Picture>(rows[0]).beside, next)
            assertTrue(rows.size >= 2, next)
        }
    }

    @Test
    fun `a picture on a line of its own has nothing beside it`() {
        for (classes in listOf("bd-img-full", "bd-img-half bd-img-center", "bd-img-third")) {
            val rows = rows("""<img src="https://img.example/a.jpg" class="$classes"><p>After</p>""")
            assertEquals(emptyList(), assertIs<PostRow.Picture>(rows[0]).beside, classes)
            assertIs<PostRow.One>(rows[1])
        }
    }

    @Test
    fun `two pictures share a row as the SDK says`() {
        val cases = answers.getValue("pairs").jsonArray.map { it.jsonObject }
        assertTrue(cases.size >= 10)
        for (case in cases) {
            val (first, second) = listOf("first", "second").map {
                PostPictureLayout.fromClasses(case.getValue(it).jsonPrimitive.content)!!
            }
            assertEquals(case.getValue("shareRow").jsonPrimitive.boolean, first.sharesRow(second), "$case")
        }
        val rows = rows(
            """<img src="https://img.example/a.jpg" class="bd-img-quarter bd-img-left"><img src="https://img.example/b.jpg" class="bd-img-three-quarters bd-img-right"><p>After</p>""",
        )
        assertEquals(2, rows.size)
        val pair = assertIs<PostRow.Pair>(rows[0])
        assertEquals(PostPictureLayout.Size.Quarter, pair.left.layout.size)
        assertEquals(PostPictureLayout.Size.ThreeQuarters, pair.right.layout.size)
        assertIs<PostRow.One>(rows[1])
    }

    @Test
    fun `a picture from before the choice is a row like any other`() {
        val rows = rows("""<img src="https://img.example/a.jpg" alt="Old"><p>After</p>""")
        assertEquals(PostBlock.Image("https://img.example/a.jpg", "Old"), assertIs<PostRow.One>(rows[0]).block)
        assertIs<PostRow.One>(rows[1])
    }
}
