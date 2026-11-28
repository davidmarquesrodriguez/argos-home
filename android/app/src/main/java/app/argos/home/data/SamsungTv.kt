package app.argos.home.data

import android.content.Context
import android.util.Base64
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.InetSocketAddress
import java.net.SocketTimeoutException
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager

/** The keys the inputs panel sends. */
enum class TvInput(val key: String) {
    Hdmi1("KEY_HDMI1"), Hdmi2("KEY_HDMI2"), Hdmi3("KEY_HDMI3"), Hdmi4("KEY_HDMI4"), Tv("KEY_TV"), Sources("KEY_SOURCE");

    val hdmiNumber: Int? get() = if (ordinal < 4) ordinal + 1 else null
}

sealed interface TvResult {
    data object Sent : TvResult
    data object NotFound : TvResult
    data object Denied : TvResult
    data class Failed(val why: String) : TvResult
}

/**
 * Changes the input of a Samsung TV through its local API (the one the SmartThings app uses), over
 * the home network and without internet. The first time, the TV asks "Permitir" on its own screen
 * and answers with a token that is kept for the next times.
 */
class SamsungTv private constructor(context: Context) {
    private val prefs = LauncherPrefs.get(context)
    private val random = SecureRandom()

    /** True from the moment the TV is asked for permission until it answers. */
    @Volatile var waitingForPermission = false
        private set

    suspend fun send(input: TvInput, onAskingPermission: () -> Unit = {}): TvResult = withContext(Dispatchers.IO) {
        val address = findTv() ?: return@withContext TvResult.NotFound
        val token = prefs.samsungToken
        if (token == null) {
            waitingForPermission = true
            onAskingPermission()
        }
        try {
            WebSocket.open(address, PATH + "?name=" + APP_NAME + (token?.let { "&token=$it" } ?: ""), ::checkCertificate).use { ws ->
                // Without a token the TV waits for the user to press "Permitir" (up to 30 s).
                ws.setTimeout(if (token == null) 35_000 else 6_000)
                while (true) {
                    val event = JSONObject(ws.readText() ?: return@withContext TvResult.Failed("La tele ha cerrado la conexión"))
                    when (event.optString("event")) {
                        "ms.channel.connect" -> {
                            event.optJSONObject("data")?.optString("token")?.takeIf { it.isNotBlank() }?.let { prefs.samsungToken = it }
                            break
                        }
                        "ms.channel.unauthorized" -> {
                            prefs.samsungToken = null
                            return@withContext TvResult.Denied
                        }
                        "ms.channel.timeOut" -> return@withContext TvResult.Denied
                    }
                }
                ws.sendText(
                    JSONObject().put("method", "ms.remote.control").put(
                        "params",
                        JSONObject().put("Cmd", "Click").put("DataOfCmd", input.key).put("Option", "false").put("TypeOfRemote", "SendRemoteKey"),
                    ).toString(),
                )
                // Give the TV a moment to act on the key before the connection closes.
                Thread.sleep(300)
                TvResult.Sent
            }
        } catch (e: SocketTimeoutException) {
            if (token == null) TvResult.Denied else TvResult.Failed("La tele no responde")
        } catch (e: IOException) {
            TvResult.Failed(e.message ?: "Error de red")
        } finally {
            waitingForPermission = false
        }
    }

    /** The saved address if the TV still answers there; otherwise a search of the home network. */
    private suspend fun findTv(): String? {
        prefs.samsungAddress?.let { if (isSamsung(it, timeoutMs = 1_500)) return it }
        val local = LocalNetwork.address() ?: return null
        val prefix = local.hostAddress!!.substringBeforeLast('.')
        val gate = Semaphore(48)
        val found = coroutineScope {
            (1..254).map { i ->
                async(Dispatchers.IO) { gate.withPermit { "$prefix.$i".takeIf { isSamsung(it, timeoutMs = 700) } } }
            }.awaitAll().firstOrNull { it != null }
        }
        if (found != null && found != prefs.samsungAddress) {
            prefs.samsungAddress = found
            // A different TV (or a new address) needs its own permission and certificate.
            prefs.samsungToken = null
            certificate = null
        }
        return found
    }

    /**
     * Asks http://ip:8001/api/v2/ whether there is a Samsung TV. A plain socket is used because
     * Android blocks unencrypted HTTP for HttpURLConnection, and this is the only plain request.
     */
    private fun isSamsung(ip: String, timeoutMs: Int): Boolean = runCatching {
        java.net.Socket().use { socket ->
            socket.connect(InetSocketAddress(ip, 8001), timeoutMs)
            socket.soTimeout = timeoutMs
            socket.outputStream.write("GET /api/v2/ HTTP/1.0\r\nHost: $ip:8001\r\n\r\n".toByteArray())
            socket.outputStream.flush()
            val response = socket.inputStream.readNBytesCompat(64 * 1024).toString(Charsets.UTF_8)
            if (!response.startsWith("HTTP/1.1 200") && !response.startsWith("HTTP/1.0 200")) return false
            val body = response.substringAfter("\r\n\r\n", "")
            JSONObject(body).optJSONObject("device")?.optString("type")?.contains("Samsung", ignoreCase = true) == true
        }
    }.getOrDefault(false)

    private fun InputStream.readNBytesCompat(limit: Int): ByteArray {
        val out = ByteArrayOutputStream()
        val buffer = ByteArray(8192)
        while (out.size() < limit) {
            val n = read(buffer, 0, minOf(buffer.size, limit - out.size()))
            if (n < 0) break
            out.write(buffer, 0, n)
        }
        return out.toByteArray()
    }

    /**
     * The TV uses a self-signed certificate. It is accepted the first time and remembered; later
     * connections must show the same one, so another device on the network cannot pose as the TV.
     */
    private var certificate: String?
        get() = prefs.samsungCertificate
        set(value) { prefs.samsungCertificate = value }

    private fun checkCertificate(cert: X509Certificate) {
        val fingerprint = MessageDigest.getInstance("SHA-256").digest(cert.encoded).joinToString("") { "%02x".format(it) }
        val known = certificate
        when {
            known == null -> certificate = fingerprint
            known != fingerprint -> {
                // The TV may have been reset; it will ask for permission again.
                certificate = fingerprint
                prefs.samsungToken = null
            }
        }
    }

    /** Just enough of a WebSocket client (RFC 6455) for the TV's text messages. */
    private class WebSocket private constructor(private val socket: SSLSocket) : AutoCloseable {
        private val input: InputStream = socket.inputStream
        private val output: OutputStream = socket.outputStream

        fun setTimeout(ms: Int) {
            socket.soTimeout = ms
        }

        fun sendText(text: String) = writeFrame(0x1, text.toByteArray())

        /** The next text message, answering pings on the way. Null when the TV closes the connection. */
        fun readText(): String? {
            while (true) {
                val b0 = input.read()
                val b1 = input.read()
                if (b0 < 0 || b1 < 0) return null
                val opcode = b0 and 0x0F
                var length = (b1 and 0x7F).toLong()
                if (length == 126L) length = ((input.read() shl 8) or input.read()).toLong()
                else if (length == 127L) length = (0 until 8).fold(0L) { acc, _ -> (acc shl 8) or input.read().toLong() }
                if (length > MAX_MESSAGE) throw IOException("Mensaje demasiado grande")
                val mask = if (b1 and 0x80 != 0) ByteArray(4).also { readFully(it) } else null
                val payload = ByteArray(length.toInt()).also { readFully(it) }
                if (mask != null) for (i in payload.indices) payload[i] = (payload[i].toInt() xor mask[i % 4].toInt()).toByte()
                when (opcode) {
                    0x1 -> return String(payload)
                    0x8 -> return null
                    0x9 -> writeFrame(0xA, payload)
                }
            }
        }

        private fun readFully(buffer: ByteArray) {
            var read = 0
            while (read < buffer.size) {
                val n = input.read(buffer, read, buffer.size - read)
                if (n < 0) throw IOException("Conexión cerrada")
                read += n
            }
        }

        private fun writeFrame(opcode: Int, payload: ByteArray) {
            val frame = ByteArrayOutputStream()
            frame.write(0x80 or opcode)
            when {
                payload.size < 126 -> frame.write(0x80 or payload.size)
                payload.size < 65_536 -> { frame.write(0x80 or 126); frame.write(payload.size shr 8); frame.write(payload.size and 0xFF) }
                else -> throw IOException("Mensaje demasiado grande")
            }
            // Client frames are always masked.
            val mask = ByteArray(4).also { SecureRandom().nextBytes(it) }
            frame.write(mask)
            payload.forEachIndexed { i, b -> frame.write(b.toInt() xor mask[i % 4].toInt()) }
            output.write(frame.toByteArray())
            output.flush()
        }

        override fun close() {
            runCatching { writeFrame(0x8, ByteArray(0)) }
            runCatching { socket.close() }
        }

        companion object {
            private const val MAX_MESSAGE = 1L shl 20

            fun open(host: String, path: String, checkCertificate: (X509Certificate) -> Unit): WebSocket {
                // Trust is decided by checkCertificate (pinned on first use), not by a certificate authority.
                val trust = object : X509TrustManager {
                    override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) = throw java.security.cert.CertificateException()
                    override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
                        if (chain.isEmpty()) throw java.security.cert.CertificateException("Sin certificado")
                        checkCertificate(chain[0])
                    }
                    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
                }
                val ssl = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), SecureRandom()) }
                val socket = ssl.socketFactory.createSocket() as SSLSocket
                socket.connect(InetSocketAddress(host, 8002), 4_000)
                socket.soTimeout = 6_000
                socket.startHandshake()

                val key = Base64.encodeToString(ByteArray(16).also { SecureRandom().nextBytes(it) }, Base64.NO_WRAP)
                val request = "GET $path HTTP/1.1\r\nHost: $host:8002\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                    "Sec-WebSocket-Key: $key\r\nSec-WebSocket-Version: 13\r\n\r\n"
                socket.outputStream.write(request.toByteArray())
                socket.outputStream.flush()

                val head = StringBuilder()
                while (!head.endsWith("\r\n\r\n")) {
                    val c = socket.inputStream.read()
                    if (c < 0 || head.length > 8_192) throw IOException("Respuesta no válida de la tele")
                    head.append(c.toChar())
                }
                if (!head.startsWith("HTTP/1.1 101")) {
                    socket.close()
                    throw IOException("La tele no acepta la conexión")
                }
                return WebSocket(socket)
            }
        }
    }

    companion object {
        private const val PATH = "/api/v2/channels/samsung.remote.control"

        /** "Argos Home" in Base64: the name the TV shows when it asks for permission. */
        private val APP_NAME = java.net.URLEncoder.encode(Base64.encodeToString("Argos Home".toByteArray(), Base64.NO_WRAP), "UTF-8")

        @Volatile private var instance: SamsungTv? = null

        fun get(context: Context): SamsungTv =
            instance ?: synchronized(this) { instance ?: SamsungTv(context.applicationContext).also { instance = it } }
    }
}
