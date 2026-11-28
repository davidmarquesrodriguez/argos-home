package app.argos.home.phone

import android.content.Context
import android.graphics.Bitmap
import androidx.compose.ui.graphics.asAndroidBitmap
import app.argos.home.data.AppsRepository
import app.argos.home.data.LauncherPrefs
import app.argos.home.data.LocalNetwork
import app.argos.home.data.NowPlayingLook
import app.argos.home.data.PhotoStore
import app.argos.home.data.PhotoStyle
import app.argos.home.data.Place
import app.argos.home.data.SaverAfter
import app.argos.home.data.SlideEvery
import app.argos.home.data.VpnMonitor
import app.argos.home.data.WeatherRepository
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.runBlocking
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.security.SecureRandom

/**
 * "Configurar desde el móvil": serves the phone page on the home network while the pairing screen
 * is open. The phone must type the PIN shown on the TV; five wrong tries change the PIN.
 */
class PhoneServer(private val context: Context) {
    private val prefs = LauncherPrefs.get(context)
    private val photos = PhotoStore.get(context)
    private val apps = AppsRepository.get(context)
    private val weather = WeatherRepository.get(context)
    private val vpn = VpnMonitor.get(context)
    private val random = SecureRandom()
    private val sessions = mutableSetOf<String>()
    private var failures = 0
    private var server: MiniHttpServer? = null

    private val _pin = MutableStateFlow(newPin())
    private val _phoneConnected = MutableStateFlow(false)
    private val _address = MutableStateFlow<String?>(null)

    val pin: StateFlow<String> = _pin.asStateFlow()
    val phoneConnected: StateFlow<Boolean> = _phoneConnected.asStateFlow()

    /** "http://192.168.1.131:8080", or null when the TV has no network address. */
    val address: StateFlow<String?> = _address.asStateFlow()

    fun start() {
        val ip = LocalNetwork.address()?.hostAddress ?: return
        val s = MiniHttpServer(::handle)
        s.start()
        server = s
        _address.value = "http://$ip:${s.port}"
    }

    fun stop() {
        server?.stop()
        server = null
        synchronized(sessions) { sessions.clear() }
    }

    private fun handle(r: HttpRequest): HttpResponse {
        if (r.method == "GET" && (r.path == "/" || r.path == "/index.html")) {
            val page = context.assets.open("phone/index.html").use { it.readBytes() }
            return HttpResponse(200, "text/html; charset=utf-8", page, headers = mapOf(
                "Content-Security-Policy" to "default-src 'self'; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'",
            ))
        }
        if (r.method == "POST" && r.path == "/api/login") return login(r)

        val session = r.cookie(COOKIE)
        if (session == null || synchronized(sessions) { session !in sessions }) throw HttpError(401, "Escribe el PIN que ves en la tele")

        return when {
            r.method == "GET" && r.path == "/api/state" -> ok(state())
            r.method == "GET" && r.path.startsWith("/photos/") && r.path.endsWith("/thumb") -> {
                val file = photos.thumb(r.path.removePrefix("/photos/").removeSuffix("/thumb")) ?: throw HttpError(404, "No existe")
                HttpResponse(200, "image/jpeg", file = file)
            }
            r.method == "GET" && r.path == "/apps/icon" -> appIcon(r.query["pkg"].orEmpty())
            r.method == "POST" && r.path == "/api/photos" -> addPhoto(r)
            r.method == "POST" && r.path == "/api/photos/delete" -> {
                val ids = JSONObject(r.bodyText()).getJSONArray("ids")
                val n = photos.delete((0 until ids.length()).map { ids.getString(it) })
                ok(JSONObject().put("deleted", n))
            }
            r.method == "PUT" && r.path == "/api/favorites" -> {
                val list = JSONObject(r.bodyText()).getJSONArray("packages")
                val installed = apps.apps.value.orEmpty().map { it.packageName }.toSet()
                prefs.setFavorites((0 until list.length()).map { list.getString(it) }.filter { it in installed }.distinct().take(LauncherPrefs.MAX_FAVORITES))
                ok(state())
            }
            r.method == "PUT" && r.path == "/api/settings" -> {
                applySettings(JSONObject(r.bodyText()))
                ok(state())
            }
            r.method == "GET" && r.path == "/api/weather/search" -> {
                val results = runCatching { runBlocking { weather.search(r.query["q"].orEmpty()) } }
                    .getOrElse { throw HttpError(502, "No se puede buscar ahora. Prueba otra vez.") }
                ok(JSONObject().put("results", JSONArray(results.map {
                    JSONObject().put("name", it.name).put("region", it.region).put("latitude", it.latitude).put("longitude", it.longitude)
                })))
            }
            r.method == "PUT" && r.path == "/api/weather/place" -> {
                val body = JSONObject(r.bodyText())
                if (body.optBoolean("auto")) {
                    prefs.setPlace(null, auto = true)
                } else {
                    val lat = body.getDouble("latitude")
                    val lon = body.getDouble("longitude")
                    if (lat !in -90.0..90.0 || lon !in -180.0..180.0) throw HttpError(400, "Ubicación no válida")
                    prefs.setPlace(Place(body.getString("name").take(80), lat, lon), auto = false)
                }
                ok(state())
            }
            else -> throw HttpError(404, "No existe")
        }
    }

    private fun login(r: HttpRequest): HttpResponse {
        val pin = runCatching { JSONObject(r.bodyText(1024)).getString("pin") }.getOrDefault("")
        synchronized(sessions) {
            if (pin != _pin.value) {
                failures++
                if (failures >= MAX_TRIES) {
                    // Guessing is pointless: after five tries the TV shows a new PIN.
                    failures = 0
                    _pin.value = newPin()
                    throw HttpError(429, "Demasiados intentos. Mira el PIN nuevo en la tele.")
                }
                throw HttpError(401, "PIN incorrecto. Mira el que aparece en la tele.")
            }
            failures = 0
            val token = ByteArray(24).also(random::nextBytes).joinToString("") { "%02x".format(it) }
            sessions += token
            _phoneConnected.value = true
            return MiniHttpServer.json(200, "{}", mapOf("Set-Cookie" to "$COOKIE=$token; HttpOnly; SameSite=Strict; Path=/"))
        }
    }

    private fun addPhoto(r: HttpRequest): HttpResponse {
        if (r.headers["content-type"]?.startsWith("image/jpeg") != true) throw HttpError(400, "Solo fotos JPEG")
        if (photos.photos.value.size >= PhotoStore.MAX_PHOTOS) throw HttpError(400, "Ya hay ${PhotoStore.MAX_PHOTOS} fotos en la tele")
        if (r.contentLength > PhotoStore.MAX_BYTES) throw HttpError(413, "La foto es demasiado grande")
        if (photos.freeBytes - r.contentLength < MIN_FREE) throw HttpError(400, "No queda espacio en la tele")
        val photo = photos.add(r.body, r.contentLength, r.headers["x-photo-date"]) ?: throw HttpError(400, "No es una foto válida")
        return ok(JSONObject().put("id", photo.id))
    }

    private fun applySettings(body: JSONObject) {
        body.optString("style").let { v -> PhotoStyle.entries.firstOrNull { it.name == v }?.let(prefs::setPhotoStyle) }
        body.optString("every").let { v -> SlideEvery.entries.firstOrNull { it.name == v }?.let(prefs::setSlideEvery) }
        body.optString("saver").let { v -> SaverAfter.entries.firstOrNull { it.name == v }?.let(prefs::setSaverAfter) }
        body.optString("nowPlaying").let { v -> NowPlayingLook.entries.firstOrNull { it.name == v }?.let(prefs::setNowPlayingLook) }
        if (body.has("showDate")) prefs.setShowDate(body.getBoolean("showDate"))
        if (body.has("weather")) prefs.setWeatherOn(body.getBoolean("weather"))
        if (body.has("vpnApp")) body.optString("vpnApp").takeIf { it in vpn.vpnApps() }?.let(prefs::setVpnApp)
    }

    private fun state(): JSONObject {
        val all = apps.apps.value.orEmpty()
        val favorites = (prefs.favorites.value ?: LauncherPrefs.DEFAULT_FAVORITES).filter { p -> all.any { it.packageName == p } }
        val w = weather.weather.value
        return JSONObject()
            .put("photos", JSONArray(photos.photos.value.map { JSONObject().put("id", it.id).put("date", it.date ?: JSONObject.NULL).put("bytes", it.bytes) }))
            .put("freeBytes", photos.freeBytes)
            .put("maxPhotos", PhotoStore.MAX_PHOTOS)
            .put("favorites", JSONArray(favorites))
            .put("apps", JSONArray(all.map { JSONObject().put("package", it.packageName).put("label", it.label) }))
            .put("vpnApps", JSONArray(vpn.vpnApps().map { pkg ->
                JSONObject().put("package", pkg).put("label", all.firstOrNull { it.packageName == pkg }?.label ?: pkg)
            }))
            .put("vpnApp", vpn.appToOpen(prefs.vpnApp.value) ?: JSONObject.NULL)
            .put("vpnOn", vpn.state.value != null)
            .put("settings", JSONObject()
                .put("style", prefs.photoStyle.value.name)
                .put("every", prefs.slideEvery.value.name)
                .put("saver", prefs.saverAfter.value.name)
                .put("nowPlaying", prefs.nowPlayingLook.value.name)
                .put("showDate", prefs.showDate.value)
                .put("weather", prefs.weatherOn.value))
            .put("weather", JSONObject()
                .put("auto", prefs.placeIsAuto)
                .put("place", prefs.place.value?.name ?: JSONObject.NULL)
                .put("temperature", w?.temperature ?: JSONObject.NULL)
                .put("text", w?.text ?: JSONObject.NULL))
    }

    private fun appIcon(pkg: String): HttpResponse {
        val icon = apps.apps.value.orEmpty().firstOrNull { it.packageName == pkg }?.icon ?: throw HttpError(404, "Sin icono")
        val png = ByteArrayOutputStream().also { icon.asAndroidBitmap().compress(Bitmap.CompressFormat.PNG, 100, it) }.toByteArray()
        return HttpResponse(200, "image/png", png, headers = mapOf("Cache-Control" to "max-age=3600"))
    }

    private fun ok(json: JSONObject) = MiniHttpServer.json(200, json.toString())

    private fun newPin() = "%04d".format(random.nextInt(10_000))

    private companion object {
        const val COOKIE = "ah_session"
        const val MAX_TRIES = 5
        /** Keeps at least 500 MB free on the Fire Stick for its own updates and apps. */
        const val MIN_FREE = 500L * 1024 * 1024
    }
}
