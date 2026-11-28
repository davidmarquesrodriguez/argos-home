package app.argos.home.data

import android.content.Context
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import kotlin.math.roundToInt

enum class Sky { Clear, PartlyCloudy, Cloudy, Fog, Rain, Snow, Storm }

data class Weather(val place: String, val temperature: Int, val sky: Sky, val text: String, val isDay: Boolean)

data class PlaceResult(val name: String, val region: String, val latitude: Double, val longitude: Double)

/**
 * Current weather from Open-Meteo, refreshed every 30 minutes. In automatic mode the place is
 * worked out once from the home's internet connection (ipapi.co) and then kept. With a VPN on it
 * waits: ipapi.co would see the VPN server's city. A city chosen on the phone is always used.
 */
class WeatherRepository private constructor(context: Context) {
    private val prefs = LauncherPrefs.get(context)
    private val vpn = VpnMonitor.get(context)
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val _weather = MutableStateFlow<Weather?>(null)
    private var loop: Job? = null

    val weather: StateFlow<Weather?> = _weather.asStateFlow()

    init {
        scope.launch {
            combine(prefs.weatherOn, prefs.place, vpn.state) { on, place, vpnState -> Triple(on, place, vpnState != null) }
                .distinctUntilChanged()
                .collect { (on, _, _) ->
                    loop?.cancel()
                    if (!on) {
                        _weather.value = null
                        return@collect
                    }
                    loop = scope.launch {
                        while (true) {
                            refresh()
                            delay(30 * 60_000L)
                        }
                    }
                }
        }
    }

    private suspend fun refresh() {
        val canDetect = prefs.placeIsAuto && vpn.state.value == null
        val place = prefs.place.value ?: if (canDetect) detect()?.also { prefs.setPlace(it, auto = true) } else null
        if (place == null) return
        runCatching {
            val url = "https://api.open-meteo.com/v1/forecast?latitude=${place.latitude}&longitude=${place.longitude}" +
                "&current=temperature_2m,weather_code,is_day&timezone=auto"
            val current = JSONObject(get(url)).getJSONObject("current")
            val (sky, text) = describe(current.getInt("weather_code"))
            _weather.value = Weather(place.name, current.getDouble("temperature_2m").roundToInt(), sky, text, current.optInt("is_day", 1) == 1)
        }
    }

    /** One request to ipapi.co: it sees the home's public IP and answers with the city. */
    private suspend fun detect(): Place? = runCatching {
        val json = JSONObject(get("https://ipapi.co/json/"))
        Place(json.getString("city"), json.getDouble("latitude"), json.getDouble("longitude"))
    }.getOrNull()

    /** Cities for the phone page's search box (Open-Meteo geocoding, in Spanish). */
    suspend fun search(query: String): List<PlaceResult> {
        if (query.isBlank()) return emptyList()
        val url = "https://geocoding-api.open-meteo.com/v1/search?count=8&language=es&format=json&name=" +
            URLEncoder.encode(query.trim().take(60), "UTF-8")
        val results = JSONObject(get(url)).optJSONArray("results") ?: return emptyList()
        return (0 until results.length()).map { i ->
            val r = results.getJSONObject(i)
            PlaceResult(
                name = r.getString("name"),
                region = listOfNotNull(r.optString("admin1").takeIf { it.isNotBlank() }, r.optString("country").takeIf { it.isNotBlank() }).joinToString(", "),
                latitude = r.getDouble("latitude"),
                longitude = r.getDouble("longitude"),
            )
        }
    }

    private suspend fun get(url: String): String = withContext(Dispatchers.IO) {
        val connection = URL(url).openConnection() as HttpURLConnection
        connection.connectTimeout = 8_000
        connection.readTimeout = 8_000
        connection.setRequestProperty("User-Agent", "ArgosHome")
        try {
            if (connection.responseCode !in 200..299) error("HTTP ${connection.responseCode}")
            connection.inputStream.bufferedReader().use { it.readText() }
        } finally {
            connection.disconnect()
        }
    }

    companion object {
        /** WMO weather codes, as Open-Meteo returns them. */
        fun describe(code: Int): Pair<Sky, String> = when (code) {
            0 -> Sky.Clear to "Despejado"
            1 -> Sky.Clear to "Casi despejado"
            2 -> Sky.PartlyCloudy to "Parcialmente nuboso"
            3 -> Sky.Cloudy to "Nublado"
            45, 48 -> Sky.Fog to "Niebla"
            51, 53, 55, 56, 57 -> Sky.Rain to "Llovizna"
            61, 63, 66, 80, 81 -> Sky.Rain to "Lluvia"
            65, 67, 82 -> Sky.Rain to "Lluvia fuerte"
            71, 73, 75, 77, 85, 86 -> Sky.Snow to "Nieve"
            95, 96, 99 -> Sky.Storm to "Tormenta"
            else -> Sky.Cloudy to "Nublado"
        }

        @Volatile private var instance: WeatherRepository? = null

        fun get(context: Context): WeatherRepository =
            instance ?: synchronized(this) { instance ?: WeatherRepository(context.applicationContext).also { instance = it } }
    }
}
