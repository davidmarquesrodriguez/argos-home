package app.argos.home.phone

import java.io.BufferedInputStream
import java.io.File
import java.io.InputStream
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketException
import java.net.URLDecoder
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

class HttpRequest(
    val method: String,
    val path: String,
    val query: Map<String, String>,
    /** Header names in lower case. */
    val headers: Map<String, String>,
    val contentLength: Long,
    /** Exactly [contentLength] bytes can be read from it. */
    val body: InputStream,
    val remote: InetAddress,
) {
    fun cookie(name: String): String? = headers["cookie"]
        ?.split(';')
        ?.map { it.trim() }
        ?.firstOrNull { it.startsWith("$name=") }
        ?.substringAfter('=')

    fun bodyText(max: Int = 64 * 1024): String {
        if (contentLength > max) throw HttpError(413, "Demasiado grande")
        return String(body.readNBytesCompat(contentLength.toInt()), Charsets.UTF_8)
    }
}

class HttpResponse(
    val status: Int,
    val contentType: String,
    val bytes: ByteArray? = null,
    val file: File? = null,
    val headers: Map<String, String> = emptyMap(),
)

class HttpError(val status: Int, message: String) : Exception(message)

/**
 * A very small HTTP/1.1 server for the phone page: one request per connection, a few at a time,
 * with limits on header size and time. It only lives while the pairing screen is open.
 */
class MiniHttpServer(private val handler: (HttpRequest) -> HttpResponse) {
    private val running = AtomicBoolean(false)
    private val pool = Executors.newFixedThreadPool(4)
    private var socket: ServerSocket? = null

    val port: Int get() = socket?.localPort ?: -1

    /** Tries 8080 first, then the next few ports. */
    fun start() {
        for (candidate in 8080..8089) {
            try {
                socket = ServerSocket(candidate, 16)
                break
            } catch (e: SocketException) {
                continue
            } catch (e: java.io.IOException) {
                continue
            }
        }
        val server = socket ?: error("No hay ningún puerto libre")
        running.set(true)
        Thread({
            while (running.get()) {
                val client = try {
                    server.accept()
                } catch (e: Exception) {
                    break
                }
                pool.execute { serve(client) }
            }
        }, "phone-http").start()
    }

    fun stop() {
        running.set(false)
        runCatching { socket?.close() }
        pool.shutdownNow()
    }

    private fun serve(client: Socket) {
        client.use { s ->
            s.soTimeout = 20_000
            val input = BufferedInputStream(s.getInputStream())
            val out = s.getOutputStream()
            val response = try {
                handler(read(input, s.inetAddress))
            } catch (e: HttpError) {
                json(e.status, """{"error":${quote(e.message ?: "")}}""")
            } catch (e: Exception) {
                json(500, """{"error":"Algo ha fallado en la tele"}""")
            }
            write(out, response)
        }
    }

    private fun read(input: InputStream, remote: InetAddress): HttpRequest {
        val requestLine = readLine(input) ?: throw HttpError(400, "Petición vacía")
        val parts = requestLine.split(' ')
        if (parts.size < 3) throw HttpError(400, "Petición no válida")
        val headers = HashMap<String, String>()
        while (true) {
            val line = readLine(input) ?: break
            if (line.isEmpty()) break
            if (headers.size > 50) throw HttpError(431, "Demasiadas cabeceras")
            val colon = line.indexOf(':')
            if (colon > 0) headers[line.substring(0, colon).trim().lowercase()] = line.substring(colon + 1).trim()
        }
        val target = parts[1]
        val path = URLDecoder.decode(target.substringBefore('?'), "UTF-8")
        val query = target.substringAfter('?', "").split('&').filter { it.contains('=') }.associate {
            URLDecoder.decode(it.substringBefore('='), "UTF-8") to URLDecoder.decode(it.substringAfter('='), "UTF-8")
        }
        val length = headers["content-length"]?.toLongOrNull() ?: 0L
        if (length < 0) throw HttpError(400, "Longitud no válida")
        return HttpRequest(parts[0].uppercase(), path, query, headers, length, BoundedStream(input, length), remote)
    }

    /** Reads one CRLF-terminated line of at most 8 KB. */
    private fun readLine(input: InputStream): String? {
        val buffer = java.io.ByteArrayOutputStream()
        while (true) {
            val b = input.read()
            if (b < 0) return if (buffer.size() == 0) null else buffer.toString("UTF-8")
            if (b == '\n'.code) return buffer.toString("UTF-8").trimEnd('\r')
            if (buffer.size() >= 8192) throw HttpError(431, "Línea demasiado larga")
            buffer.write(b)
        }
    }

    private fun write(out: java.io.OutputStream, r: HttpResponse) {
        val length = r.bytes?.size?.toLong() ?: r.file?.length() ?: 0L
        val head = StringBuilder()
            .append("HTTP/1.1 ").append(r.status).append(' ').append(reason(r.status)).append("\r\n")
            .append("Content-Type: ").append(r.contentType).append("\r\n")
            .append("Content-Length: ").append(length).append("\r\n")
            .append("Connection: close\r\n")
            .apply { if ("Cache-Control" !in r.headers) append("Cache-Control: no-store\r\n") }
            .append("X-Content-Type-Options: nosniff\r\n")
        r.headers.forEach { (k, v) -> head.append(k).append(": ").append(v).append("\r\n") }
        head.append("\r\n")
        out.write(head.toString().toByteArray(Charsets.UTF_8))
        r.bytes?.let(out::write)
        r.file?.inputStream()?.use { it.copyTo(out) }
        out.flush()
    }

    private fun reason(status: Int) = when (status) {
        200 -> "OK"; 204 -> "No Content"; 400 -> "Bad Request"; 401 -> "Unauthorized"; 403 -> "Forbidden"
        404 -> "Not Found"; 405 -> "Method Not Allowed"; 413 -> "Payload Too Large"; 429 -> "Too Many Requests"
        else -> "Error"
    }

    /** Never lets a handler read past the request's body. */
    private class BoundedStream(private val inner: InputStream, private var left: Long) : InputStream() {
        override fun read(): Int {
            if (left <= 0) return -1
            val b = inner.read()
            if (b >= 0) left--
            return b
        }

        override fun read(b: ByteArray, off: Int, len: Int): Int {
            if (left <= 0) return -1
            val n = inner.read(b, off, minOf(len.toLong(), left).toInt())
            if (n > 0) left -= n
            return n
        }
    }

    companion object {
        fun json(status: Int, body: String, headers: Map<String, String> = emptyMap()) =
            HttpResponse(status, "application/json; charset=utf-8", body.toByteArray(Charsets.UTF_8), headers = headers)

        fun quote(s: String) = org.json.JSONObject.quote(s)
    }
}

/** InputStream.readNBytes only exists from Android 13. */
fun InputStream.readNBytesCompat(n: Int): ByteArray {
    val out = ByteArray(n)
    var read = 0
    while (read < n) {
        val r = read(out, read, n - read)
        if (r < 0) break
        read += r
    }
    return if (read == n) out else out.copyOf(read)
}
