package app.argos.home.backgrounds

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RadialGradient
import android.graphics.Shader
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.floor
import kotlin.math.sin

/**
 * The 8 drawn backgrounds shown when there are no personal photos: five landscapes and three
 * "neon tropical" scenes, interleaved. Same drawing as the approved preview, on a 1600x900 canvas.
 */
object Landscapes {
    const val COUNT = 8
    private const val W = 1600f
    private const val H = 900f

    private sealed interface Scene
    private data class Landscape(val sky: List<String>, val hills: List<String>, val sun: Sun, val water: Pair<String, String>?) : Scene
    private data class Sun(val x: Float, val y: Float, val core: String, val halo: String)
    private data class Neon(val kind: Int) : Scene

    private val landscapes = listOf(
        // Atardecer
        Landscape(listOf("#f6c8a8", "#e99a8a", "#7b6aa8"), listOf("#6e5b8f", "#4b3f6e", "#2c2546"), Sun(1100f, 420f, "#fff4d6", "rgba(255,200,150,.5)"), "#5a4b7a" to "#2a2340"),
        // Valle
        Landscape(listOf("#a9d4ec", "#d9ebf2", "#f1efe6"), listOf("#7fa7a0", "#4f7d74", "#2f564f"), Sun(400f, 260f, "#ffffff", "rgba(255,255,255,.4)"), null),
        // Lago de noche
        Landscape(listOf("#0d1b3a", "#22325e", "#4a4f7d"), listOf("#1b2442", "#121a33", "#0a1022"), Sun(1250f, 230f, "#f5f3e8", "rgba(220,225,255,.25)"), "#1a2446" to "#070b18"),
        // Amanecer en la sierra
        Landscape(listOf("#f3d1dc", "#c9b6e0", "#8fa3d6"), listOf("#eef0f7", "#a7b3cf", "#5d6c94"), Sun(300f, 330f, "#fff8ee", "rgba(255,230,230,.45)"), null),
        // Costa
        Landscape(listOf("#7ec8e3", "#bfe6ee", "#f3ecd8"), listOf("#d9c7a0", "#b89f6e"), Sun(1300f, 200f, "#ffffff", "rgba(255,255,240,.45)"), "#2f9fb3" to "#0f5866"),
    )

    /** One group: the five landscapes interleaved with the three neon scenes. */
    private val order: List<Scene> = listOf(
        landscapes[0], Neon(0), landscapes[1], Neon(1), landscapes[2], Neon(2), landscapes[3], landscapes[4],
    )

    fun render(index: Int, width: Int = 1280, height: Int = 720): Bitmap {
        val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        canvas.scale(width / W, height / H)
        when (val scene = order[index.mod(COUNT)]) {
            is Landscape -> drawLandscape(canvas, scene)
            is Neon -> drawNeon(canvas, scene.kind)
        }
        return bitmap
    }

    /** Same pseudo-random sequence as the preview, so every TV draws the same pictures. */
    private class Rng(private var seed: Long) {
        fun next(): Float {
            seed = (seed * 9301 + 49297) % 233280
            return seed / 233280f
        }
    }

    private fun drawLandscape(c: Canvas, s: Landscape) {
        val p = Paint(Paint.ANTI_ALIAS_FLAG)
        p.shader = LinearGradient(0f, 0f, 0f, H, colors(s.sky), even(s.sky.size), Shader.TileMode.CLAMP)
        c.drawRect(0f, 0f, W, H, p)

        val core = color(s.sun.core)
        p.shader = RadialGradient(s.sun.x, s.sun.y, 320f, intArrayOf(core, core, color(s.sun.halo), Color.TRANSPARENT), floatArrayOf(0f, .12f, .13f, 1f), Shader.TileMode.CLAMP)
        c.drawRect(0f, 0f, W, H, p)
        p.shader = null

        val rnd = Rng(s.sun.x.toLong())
        s.hills.forEachIndexed { k, col ->
            val base = 430f + k * 95
            val amp = 150f - k * 30
            val path = Path().apply { moveTo(0f, H) }
            var y = base
            var x = 0f
            while (x <= W) {
                y += (rnd.next() - .5f) * amp * .18f
                y = y.coerceIn(base - amp, base + amp * .4f)
                path.lineTo(x, y)
                x += 16
            }
            path.lineTo(W, H)
            path.close()
            p.color = color(col)
            c.drawPath(path, p)
        }

        s.water?.let { (top, bottom) ->
            p.shader = LinearGradient(0f, 700f, 0f, H, color(top), color(bottom), Shader.TileMode.CLAMP)
            c.drawRect(0f, 720f, W, H, p)
            p.shader = null
            p.color = color("rgba(255,255,255,.18)")
            for (i in 0 until 40) {
                val rx = s.sun.x - 120 + rnd.next() * 240
                val rw = 40 + rnd.next() * 80
                c.drawRect(rx, 735f + i * 4, rx + rw, 735f + i * 4 + 1.5f, p)
            }
        }
    }

    private fun drawNeon(c: Canvas, kind: Int) {
        val rnd = Rng(kind * 977L + 131)
        val hz = H * 0.64f
        val p = Paint(Paint.ANTI_ALIAS_FLAG)

        fun fill(color: Int, alpha: Float = 1f) {
            p.shader = null
            p.style = Paint.Style.FILL
            p.color = color
            p.alpha = (Color.alpha(color) * alpha).toInt().coerceIn(0, 255)
        }

        fun sky(stops: List<String>) {
            p.shader = LinearGradient(0f, 0f, 0f, hz, colors(stops), even(stops.size), Shader.TileMode.CLAMP)
            p.alpha = 255
            c.drawRect(0f, 0f, W, hz + 2, p)
        }

        fun glow(x: Float, y: Float, r: Float, col: String) {
            p.alpha = 255
            p.shader = RadialGradient(x, y, r, color(col), Color.TRANSPARENT, Shader.TileMode.CLAMP)
            c.drawRect(x - r, y - r, x + r, y + r, p)
        }

        fun sun(x: Float, y: Float, r: Float, c1: String, c2: String, band: String) {
            glow(x, y, r * 2.6f, "rgba(255,110,150,.35)")
            c.save()
            c.clipPath(Path().apply { addCircle(x, y, r, Path.Direction.CW) })
            p.alpha = 255
            p.shader = LinearGradient(0f, y - r, 0f, y + r, color(c1), color(c2), Shader.TileMode.CLAMP)
            c.drawRect(x - r, y - r, x + r, y + r, p)
            fill(color(band))
            for (i in 0 until 7) {
                val top = y + r * 0.12f + i * r * 0.13f
                c.drawRect(x - r, top, x + r, top + 3 + i * 2.4f, p)
            }
            c.restore()
        }

        fun water(top: String, bottom: String, reflX: Float = 0f, reflW: Float = 0f, reflCol: String? = null) {
            p.alpha = 255
            p.shader = LinearGradient(0f, hz, 0f, H, color(top), color(bottom), Shader.TileMode.CLAMP)
            c.drawRect(0f, hz, W, H, p)
            if (reflCol != null) {
                for (i in 0 until 46) {
                    val y = hz + 6 + i * i * 0.14f
                    val w = reflW * (1 - i / 60f) * (0.6f + rnd.next() * 0.6f)
                    fill(color(reflCol), 0.55f - i * 0.01f)
                    val left = reflX - w / 2 + (rnd.next() - .5f) * 40
                    c.drawRect(left, y, left + w, y + 2 + i * 0.12f, p)
                }
            }
        }

        fun palm(x: Float, base: Float, h: Float, lean: Float, col: String) {
            val tx = x + lean
            val ty = base - h
            val colour = color(col)
            p.shader = null
            p.color = colour
            p.style = Paint.Style.STROKE
            p.strokeCap = Paint.Cap.ROUND
            for (s in 0 until 12) {
                val t0 = s / 12f
                val t1 = (s + 1) / 12f
                p.strokeWidth = h * 0.05f * (1 - t0 * 0.55f)
                c.drawLine(x + lean * t0 * t0, base - h * t0, x + lean * t1 * t1, base - h * t1, p)
            }
            fill(colour)
            for (k in 0 until 9) {
                val ang = -PI.toFloat() + k * (PI.toFloat() / 8) + (rnd.next() - .5f) * 0.25f
                val len = h * (0.42f + rnd.next() * 0.16f)
                val ex = tx + cos(ang) * len
                val ey = ty + sin(ang) * len * 0.55f + len * 0.32f
                val mx = tx + cos(ang) * len * 0.5f
                val my = ty + sin(ang) * len * 0.5f - len * 0.12f
                val leaf = Path().apply {
                    moveTo(tx, ty)
                    quadTo(mx, my - len * 0.08f, ex, ey)
                    quadTo(mx, my + len * 0.12f, tx, ty)
                }
                c.drawPath(leaf, p)
            }
            c.drawCircle(tx, ty, h * 0.035f, p)
        }

        fun skyline(base: Float, col: String, minH: Float, maxH: Float, windows: List<String>?): List<FloatArray> {
            val tops = mutableListOf<FloatArray>()
            var x = -20f
            while (x < W + 20) {
                val w = 40 + rnd.next() * 110
                val h = minH + rnd.next() * (maxH - minH)
                fill(color(col))
                c.drawRect(x, base - h, x + w, base, p)
                tops += floatArrayOf(x, base - h, w)
                if (windows != null) {
                    var wy = base - h + 14
                    while (wy < base - 10) {
                        var wx = x + 8
                        while (wx < x + w - 8) {
                            if (rnd.next() < 0.35f) {
                                val wc = windows[floor(rnd.next() * windows.size).toInt().coerceAtMost(windows.size - 1)]
                                fill(color(wc), 0.35f + rnd.next() * 0.5f)
                                c.drawRect(wx, wy, wx + 6, wy + 9, p)
                            }
                            wx += 14
                        }
                        wy += 18
                    }
                }
                x += w + 2 + rnd.next() * 6
            }
            return tops
        }

        fun neonLine(x1: Float, y1: Float, x2: Float, y2: Float, col: String, width: Float) {
            val glowPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                style = Paint.Style.STROKE
                strokeWidth = width
                color = color(col)
                setShadowLayer(14f, 0f, 0f, color(col))
            }
            c.drawLine(x1, y1, x2, y2, glowPaint)
        }

        when (kind) {
            0 -> { // sunset beach
                sky(listOf("#24104f", "#6d2a7f", "#e2507f", "#ffb066"))
                sun(W * 0.52f, hz - 40, 190f, "#ffe8a3", "#ff4f8b", "#ff9a6e")
                water("#5a2a6e", "#160b26", W * 0.52f, 420f, "#ffb38a")
                fill(color("#120822")); c.drawRect(0f, H - 70, W, H, p)
                palm(150f, H - 40, 560f, 90f, "#120822")
                palm(330f, H - 50, 420f, -40f, "#120822")
                palm(1420f, H - 30, 620f, -120f, "#120822")
                palm(1260f, H - 60, 380f, 50f, "#120822")
            }
            1 -> { // neon city at night
                sky(listOf("#07031a", "#1d0b3d", "#4a1660", "#a3306f"))
                glow(W * 0.5f, hz, 700f, "rgba(255,60,140,.25)")
                skyline(hz + 10, "#1a0f35", 120f, 330f, null)
                val tops = skyline(hz + 30, "#0d0822", 80f, 240f, listOf("#ff4fa3", "#4fe3ff", "#ffd36b", "#b48cff"))
                tops.filterIndexed { i, _ -> i % 3 == 1 }.forEachIndexed { i, (x, y, w) ->
                    neonLine(x + 4, y + 4, x + w - 4, y + 4, if (i % 2 == 1) "#4fe3ff" else "#ff4fa3", 4f)
                }
                p.alpha = 255
                p.shader = LinearGradient(0f, hz + 30, 0f, H, color("#1a0c2c"), color("#05030c"), Shader.TileMode.CLAMP)
                c.drawRect(0f, hz + 30, W, H, p)
                for (i in 0 until 70) {
                    val col = if (rnd.next() < .5f) "#ff4fa3" else "#4fe3ff"
                    fill(color(col), 0.08f + rnd.next() * 0.22f)
                    val sx = rnd.next() * W
                    val sy = hz + 40 + rnd.next() * (H - hz - 60)
                    val sw = 2 + rnd.next() * 3
                    val sh = 20 + rnd.next() * 120
                    c.drawRect(sx, sy, sx + sw, sy + sh, p)
                }
                palm(120f, H, 520f, 70f, "#05030c")
                palm(1500f, H, 580f, -90f, "#05030c")
                palm(1330f, H, 400f, 40f, "#05030c")
            }
            else -> { // ocean boulevard at dusk
                sky(listOf("#16346a", "#5a3c8f", "#d9628f", "#ffc38a"))
                sun(W * 0.7f, hz - 10, 120f, "#fff0b8", "#ff7a8a", "#f39b8c")
                water("#4a3c7a", "#1a1636", W * 0.7f, 260f, "#ffc0a0")
                val base = H - 110
                fill(color("#1d1534")); c.drawRect(0f, base, W, H, p)
                var x = -10f
                val cols = listOf("#ff6fb5", "#5ff0e0", "#ffd36b", "#8fb4ff")
                var k = 0
                while (x < W) {
                    val w = 150 + rnd.next() * 130
                    val h = 110 + rnd.next() * 120
                    fill(color("#241a40")); c.drawRect(x, base - h, x + w, base, p)
                    neonLine(x + 10, base - h + 12, x + w - 10, base - h + 12, cols[k % 4], 4f)
                    if (rnd.next() < .6f) neonLine(x + w / 2 - 30, base - h - 26, x + w / 2 + 30, base - h - 26, cols[(k + 1) % 4], 3f)
                    var wy = base - h + 34
                    while (wy < base - 14) {
                        var wx = x + 16
                        while (wx < x + w - 16) {
                            if (rnd.next() < .45f) {
                                fill(color("#ffe7b0"), .25f + rnd.next() * .4f)
                                c.drawRect(wx, wy, wx + 12, wy + 14, p)
                            }
                            wx += 28
                        }
                        wy += 26
                    }
                    x += w + 18
                    k++
                }
                for (i in 0 until 6) palm(80 + i * 290 + rnd.next() * 40, H - 20, 300 + rnd.next() * 140, (rnd.next() - .5f) * 90, "#0c0818")
            }
        }
    }

    private fun even(n: Int) = FloatArray(n) { i -> if (n == 1) 0f else i / (n - 1f) }

    private fun colors(list: List<String>) = list.map(::color).toIntArray()

    /** Accepts "#rrggbb" and "rgba(r,g,b,a)", the two forms the preview uses. */
    private fun color(s: String): Int {
        if (s.startsWith("#")) return Color.parseColor(s)
        val parts = s.substringAfter('(').substringBefore(')').split(',').map { it.trim() }
        val alpha = if (parts.size > 3) (parts[3].toFloat() * 255).toInt() else 255
        return Color.argb(alpha, parts[0].toInt(), parts[1].toInt(), parts[2].toInt())
    }
}
