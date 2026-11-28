package app.argos.home.data

import android.content.Context
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

enum class NowPlayingLook(val label: String) { Minimal("Mínimo"), Card("Tarjeta"), Hidden("Oculto") }

enum class SlideEvery(val seconds: Int, val label: String) { Seconds20(20, "20 s"), Minute1(60, "1 min"), Minutes5(300, "5 min") }

// Minutes without touching the remote before the home screen turns into the screensaver.
enum class SaverAfter(val minutes: Int?, val label: String) { Minutes5(5, "A los 5 min"), Minutes15(15, "A los 15 min"), Never(null, "Nunca") }

enum class PhotoStyle(val label: String) { Polaroid("Polaroids"), Full("Pantalla completa") }

data class Place(val name: String, val latitude: Double, val longitude: Double)

/** The launcher's own settings, kept in SharedPreferences and exposed as flows for Compose. */
class LauncherPrefs private constructor(context: Context) {
    private val sp = context.getSharedPreferences("argos_home", Context.MODE_PRIVATE)

    private val _favorites = MutableStateFlow(sp.getString(KEY_FAVORITES, null)?.split(',')?.filter { it.isNotBlank() })
    private val _look = MutableStateFlow(enumOr(sp.getString(KEY_LOOK, null), NowPlayingLook.Minimal))
    private val _every = MutableStateFlow(enumOr(sp.getString(KEY_EVERY, null), SlideEvery.Seconds20))
    private val _saver = MutableStateFlow(enumOr(sp.getString(KEY_SAVER, null), SaverAfter.Minutes5))

    /** Null until the user changes the dock: then the defaults that are installed are shown. */
    val favorites: StateFlow<List<String>?> = _favorites.asStateFlow()
    val nowPlayingLook: StateFlow<NowPlayingLook> = _look.asStateFlow()
    val slideEvery: StateFlow<SlideEvery> = _every.asStateFlow()
    val saverAfter: StateFlow<SaverAfter> = _saver.asStateFlow()

    fun setFavorites(packages: List<String>) {
        _favorites.value = packages
        sp.edit().putString(KEY_FAVORITES, packages.joinToString(",")).apply()
    }

    fun setNowPlayingLook(look: NowPlayingLook) {
        _look.value = look
        sp.edit().putString(KEY_LOOK, look.name).apply()
    }

    fun setSlideEvery(every: SlideEvery) {
        _every.value = every
        sp.edit().putString(KEY_EVERY, every.name).apply()
    }

    fun setSaverAfter(after: SaverAfter) {
        _saver.value = after
        sp.edit().putString(KEY_SAVER, after.name).apply()
    }

    private val _photoStyle = MutableStateFlow(enumOr(sp.getString(KEY_PHOTO_STYLE, null), PhotoStyle.Polaroid))
    private val _showDate = MutableStateFlow(sp.getBoolean(KEY_SHOW_DATE, true))
    private val _weatherOn = MutableStateFlow(sp.getBoolean(KEY_WEATHER_ON, true))
    private val _place = MutableStateFlow(readPlace())

    val photoStyle: StateFlow<PhotoStyle> = _photoStyle.asStateFlow()
    val showDate: StateFlow<Boolean> = _showDate.asStateFlow()
    val weatherOn: StateFlow<Boolean> = _weatherOn.asStateFlow()

    /** Where the weather is for. Null in automatic mode until the location has been detected. */
    val place: StateFlow<Place?> = _place.asStateFlow()

    /** True: the place comes from the home's internet connection; false: the user chose a city. */
    val placeIsAuto: Boolean get() = sp.getBoolean(KEY_PLACE_AUTO, true)

    fun setPhotoStyle(style: PhotoStyle) {
        _photoStyle.value = style
        sp.edit().putString(KEY_PHOTO_STYLE, style.name).apply()
    }

    fun setShowDate(show: Boolean) {
        _showDate.value = show
        sp.edit().putBoolean(KEY_SHOW_DATE, show).apply()
    }

    fun setWeatherOn(on: Boolean) {
        _weatherOn.value = on
        sp.edit().putBoolean(KEY_WEATHER_ON, on).apply()
    }

    /** A city chosen by hand, or the detected one when [auto] is true. Null with auto asks to detect it again. */
    fun setPlace(place: Place?, auto: Boolean) {
        sp.edit().apply {
            putBoolean(KEY_PLACE_AUTO, auto)
            if (place == null) {
                remove(KEY_PLACE_NAME); remove(KEY_PLACE_LAT); remove(KEY_PLACE_LON)
            } else {
                putString(KEY_PLACE_NAME, place.name)
                putFloat(KEY_PLACE_LAT, place.latitude.toFloat())
                putFloat(KEY_PLACE_LON, place.longitude.toFloat())
            }
        }.apply()
        _place.value = place
    }

    private fun readPlace(): Place? {
        val name = sp.getString(KEY_PLACE_NAME, null) ?: return null
        return Place(name, sp.getFloat(KEY_PLACE_LAT, 0f).toDouble(), sp.getFloat(KEY_PLACE_LON, 0f).toDouble())
    }

    /** The TV's HDMI input the Fire Stick is on (from HDMI-CEC, sent by the Windows app); 0 when unknown. */
    var fireTvHdmi: Int
        get() = sp.getInt(KEY_FIRE_TV_HDMI, 0)
        set(value) = sp.edit().putInt(KEY_FIRE_TV_HDMI, value).apply()

    /** The Samsung TV found on the home network, and the token it gave when the user pressed "Permitir". */
    var samsungAddress: String?
        get() = sp.getString(KEY_SAMSUNG_IP, null)
        set(value) = sp.edit().putString(KEY_SAMSUNG_IP, value).apply()

    var samsungToken: String?
        get() = sp.getString(KEY_SAMSUNG_TOKEN, null)
        set(value) = sp.edit().putString(KEY_SAMSUNG_TOKEN, value).apply()

    /** SHA-256 of the TV's certificate, remembered the first time it is seen. */
    var samsungCertificate: String?
        get() = sp.getString(KEY_SAMSUNG_CERT, null)
        set(value) = sp.edit().putString(KEY_SAMSUNG_CERT, value).apply()

    private val _vpnApp = MutableStateFlow(sp.getString(KEY_VPN_APP, null))

    /** The VPN app the shield opens, when more than one is installed (chosen on the phone page). */
    val vpnApp: StateFlow<String?> = _vpnApp.asStateFlow()

    fun setVpnApp(pkg: String?) {
        _vpnApp.value = pkg
        sp.edit().putString(KEY_VPN_APP, pkg).apply()
    }

    /** Until this time the Home button service lets the Amazon home stay open (the user asked for it). */
    var amazonHomeAllowedUntil: Long
        get() = sp.getLong(KEY_BYPASS, 0)
        set(value) = sp.edit().putLong(KEY_BYPASS, value).apply()

    companion object {
        const val MAX_FAVORITES = 7

        /** ARGOS TV first, then the usual streaming apps; only the installed ones are used. */
        val DEFAULT_FAVORITES = listOf(
            "app.argos.iptv",
            "com.amazon.firebat",
            "com.netflix.ninja",
            "com.amazon.firetv.youtube",
            "com.disney.disneyplus",
            "com.spotify.tv.android",
        )

        private const val KEY_FAVORITES = "favorites"
        private const val KEY_LOOK = "now_playing_look"
        private const val KEY_EVERY = "slide_every"
        private const val KEY_SAVER = "saver_after"
        private const val KEY_BYPASS = "amazon_home_until"
        private const val KEY_PHOTO_STYLE = "photo_style"
        private const val KEY_SHOW_DATE = "show_date"
        private const val KEY_WEATHER_ON = "weather_on"
        private const val KEY_PLACE_AUTO = "place_auto"
        private const val KEY_PLACE_NAME = "place_name"
        private const val KEY_PLACE_LAT = "place_lat"
        private const val KEY_PLACE_LON = "place_lon"
        private const val KEY_FIRE_TV_HDMI = "fire_tv_hdmi"
        private const val KEY_SAMSUNG_IP = "samsung_ip"
        private const val KEY_SAMSUNG_TOKEN = "samsung_token"
        private const val KEY_VPN_APP = "vpn_app"
        private const val KEY_SAMSUNG_CERT = "samsung_cert"

        @Volatile private var instance: LauncherPrefs? = null

        fun get(context: Context): LauncherPrefs =
            instance ?: synchronized(this) { instance ?: LauncherPrefs(context.applicationContext).also { instance = it } }

        private inline fun <reified T : Enum<T>> enumOr(name: String?, default: T): T =
            enumValues<T>().firstOrNull { it.name == name } ?: default
    }
}
