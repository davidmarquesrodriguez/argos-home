package app.argos.home.ui

import androidx.compose.foundation.Canvas
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import app.argos.home.data.Sky

/** The preview's SVG icons, drawn on a 24x24 grid scaled to the given size. */
private fun DrawScope.grid24(block: DrawScope.(Float) -> Unit) = block(size.minDimension / 24f)

private fun path(scale: Float, vararg points: Pair<Float, Float>) = Path().apply {
    points.forEachIndexed { i, (x, y) -> if (i == 0) moveTo(x * scale, y * scale) else lineTo(x * scale, y * scale) }
    close()
}

/** Settings: two sliders. */
@Composable
fun SlidersIcon(color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s ->
        val stroke = 1.6f * s
        fun line(x1: Float, y: Float, x2: Float) =
            drawLine(color, Offset(x1 * s, y * s), Offset(x2 * s, y * s), stroke, StrokeCap.Round)
        line(4f, 7f, 14f); line(18f, 7f, 20f); line(4f, 17f, 8f); line(12f, 17f, 20f)
        drawCircle(color, 2f * s, Offset(16f * s, 7f * s), style = Stroke(stroke))
        drawCircle(color, 2f * s, Offset(10f * s, 17f * s), style = Stroke(stroke))
    }
}

/** "Todas las apps": a 3x3 grid of dots. */
@Composable
fun DotsIcon(color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s ->
        for (x in listOf(6f, 12f, 18f)) for (y in listOf(6f, 12f, 18f)) drawCircle(color, 1.8f * s, Offset(x * s, y * s))
    }
}

@Composable
fun PlayIcon(color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s -> drawPath(path(s, 7f to 4f, 7f to 20f, 20f to 12f), color) }
}

@Composable
fun PauseIcon(color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s ->
        drawPath(path(s, 7f to 5f, 11f to 5f, 11f to 19f, 7f to 19f), color)
        drawPath(path(s, 13f to 5f, 17f to 5f, 17f to 19f, 13f to 19f), color)
    }
}

@Composable
fun PreviousIcon(color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s ->
        drawPath(path(s, 6f to 5f, 8f to 5f, 8f to 19f, 6f to 19f), color)
        drawPath(path(s, 20f to 5f, 20f to 19f, 9f to 12f), color)
    }
}

@Composable
fun NextIcon(color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s ->
        drawPath(path(s, 16f to 5f, 18f to 5f, 18f to 19f, 16f to 19f), color)
        drawPath(path(s, 4f to 5f, 4f to 19f, 15f to 12f), color)
    }
}

/** Music note, for the card cover when the app gives no artwork. */
@Composable
fun NoteIcon(color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s ->
        val stroke = Stroke(1.6f * s, cap = StrokeCap.Round)
        val stem = Path().apply {
            moveTo(9f * s, 18f * s); lineTo(9f * s, 5f * s); lineTo(20f * s, 3f * s); lineTo(20f * s, 16f * s)
        }
        drawPath(stem, color, style = stroke)
        drawCircle(color, 3f * s, Offset(6f * s, 18f * s), style = stroke)
        drawCircle(color, 3f * s, Offset(17f * s, 16f * s), style = stroke)
    }
}

/** Weather: sun, cloud, or a cloud with rain, snow or a bolt, drawn with thin strokes like the preview. */
@Composable
fun WeatherIcon(sky: Sky, color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s ->
        val stroke = Stroke(1.6f * s, cap = StrokeCap.Round)
        fun sun(cx: Float, cy: Float, r: Float, rays: Boolean) {
            drawCircle(color, r * s, Offset(cx * s, cy * s), style = stroke)
            if (rays) for (i in 0 until 8) {
                val a = i * Math.PI.toFloat() / 4
                val c = kotlin.math.cos(a); val n = kotlin.math.sin(a)
                drawLine(color, Offset((cx + c * (r + 2f)) * s, (cy + n * (r + 2f)) * s), Offset((cx + c * (r + 4f)) * s, (cy + n * (r + 4f)) * s), 1.6f * s, StrokeCap.Round)
            }
        }
        fun cloud(dy: Float = 0f) {
            val p = Path().apply {
                moveTo(7f * s, (19f + dy) * s); lineTo(17f * s, (19f + dy) * s)
                cubicTo(19.2f * s, (19f + dy) * s, 21f * s, (17.2f + dy) * s, 21f * s, (15f + dy) * s)
                cubicTo(21f * s, (12.8f + dy) * s, 19.2f * s, (11f + dy) * s, 17f * s, (11f + dy) * s)
                cubicTo(16.2f * s, (8f + dy) * s, 13.6f * s, (6f + dy) * s, 11.2f * s, (6.2f + dy) * s)
                cubicTo(8.4f * s, (6.4f + dy) * s, 6.2f * s, (8.8f + dy) * s, 6.4f * s, (13f + dy) * s)
                cubicTo(4.6f * s, (13.2f + dy) * s, 4f * s, (14.6f + dy) * s, 4f * s, (16f + dy) * s)
                cubicTo(4f * s, (17.7f + dy) * s, 5.3f * s, (19f + dy) * s, 7f * s, (19f + dy) * s)
            }
            drawPath(p, color, style = stroke)
        }
        when (sky) {
            Sky.Clear -> sun(12f, 12f, 4.5f, rays = true)
            Sky.PartlyCloudy -> { sun(8f, 8f, 3f, rays = false); cloud(dy = 1f) }
            Sky.Cloudy, Sky.Fog -> cloud()
            Sky.Rain -> {
                cloud(dy = -3f)
                for (x in listOf(8f, 12f, 16f)) drawLine(color, Offset(x * s, 18.5f * s), Offset((x - 1f) * s, 21.5f * s), 1.6f * s, StrokeCap.Round)
            }
            Sky.Snow -> {
                cloud(dy = -3f)
                for (x in listOf(8f, 12f, 16f)) drawCircle(color, 0.9f * s, Offset(x * s, 20f * s))
            }
            Sky.Storm -> {
                cloud(dy = -3f)
                drawPath(Path().apply { moveTo(13f * s, 16.5f * s); lineTo(10.5f * s, 20f * s); lineTo(13f * s, 20f * s); lineTo(11f * s, 23f * s) }, color, style = stroke)
            }
        }
    }
}

/** VPN: a shield with a tick. */
@Composable
fun ShieldIcon(color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s ->
        val stroke = Stroke(1.7f * s, cap = StrokeCap.Round, join = androidx.compose.ui.graphics.StrokeJoin.Round)
        val shield = Path().apply {
            moveTo(12f * s, 3f * s); lineTo(5f * s, 6f * s); lineTo(5f * s, 11.5f * s)
            cubicTo(5f * s, 15.7f * s, 7.9f * s, 19.5f * s, 12f * s, 21f * s)
            cubicTo(16.1f * s, 19.5f * s, 19f * s, 15.7f * s, 19f * s, 11.5f * s)
            lineTo(19f * s, 6f * s); close()
        }
        drawPath(shield, color, style = stroke)
        drawPath(Path().apply { moveTo(9f * s, 12f * s); lineTo(11f * s, 14f * s); lineTo(15f * s, 10f * s) }, color, style = stroke)
    }
}

/** A TV input: an HDMI plug. */
@Composable
fun HdmiIcon(color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s ->
        val stroke = Stroke(1.7f * s, cap = StrokeCap.Round, join = androidx.compose.ui.graphics.StrokeJoin.Round)
        val plug = Path().apply {
            moveTo(3f * s, 8f * s); lineTo(21f * s, 8f * s); lineTo(21f * s, 13f * s)
            lineTo(18f * s, 16f * s); lineTo(6f * s, 16f * s); lineTo(3f * s, 13f * s); close()
        }
        drawPath(plug, color, style = stroke)
        drawLine(color, Offset(7f * s, 11f * s), Offset(17f * s, 11f * s), 1.7f * s, StrokeCap.Round)
    }
}

/** The TV's own tuner (aerial). */
@Composable
fun TvIcon(color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s ->
        val stroke = Stroke(1.7f * s, cap = StrokeCap.Round, join = androidx.compose.ui.graphics.StrokeJoin.Round)
        drawRoundRect(color, Offset(3f * s, 7f * s), androidx.compose.ui.geometry.Size(18f * s, 12f * s), androidx.compose.ui.geometry.CornerRadius(2f * s), style = stroke)
        drawPath(Path().apply { moveTo(8f * s, 3f * s); lineTo(12f * s, 7f * s); lineTo(16f * s, 3f * s) }, color, style = stroke)
    }
}

/** "Fuentes de la tele…": a list. */
@Composable
fun ListIcon(color: Color, modifier: Modifier) = Canvas(modifier) {
    grid24 { s ->
        for ((y, end) in listOf(7f to 20f, 12f to 20f, 17f to 14f)) drawLine(color, Offset(4f * s, y * s), Offset(end * s, y * s), 1.7f * s, StrokeCap.Round)
    }
}
