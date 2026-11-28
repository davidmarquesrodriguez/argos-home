package app.argos.home.data

import android.content.Context
import android.content.Intent
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.net.VpnService
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.util.Locale

/** A VPN is on. [country] is where the connection comes out, in Spanish, once it is known. */
data class VpnState(val country: String?)

/**
 * Watches for any VPN (Surfshark, Proton, NordVPN…): Android marks the network of every VPN app the
 * same way. Android does not say which country the VPN uses, so on connecting one request to ipapi.co
 * (which then goes through the VPN) tells the country of the exit address.
 */
class VpnMonitor private constructor(private val context: Context) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val networks = mutableSetOf<Network>()
    private var lookup: Job? = null
    private val _state = MutableStateFlow<VpnState?>(null)

    /** Null while no VPN is on. */
    val state: StateFlow<VpnState?> = _state.asStateFlow()

    init {
        val cm = context.getSystemService(ConnectivityManager::class.java)
        val request = NetworkRequest.Builder()
            .addTransportType(NetworkCapabilities.TRANSPORT_VPN)
            .removeCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)
            .build()
        runCatching {
            cm.registerNetworkCallback(request, object : ConnectivityManager.NetworkCallback() {
                override fun onAvailable(network: Network) = changed { networks += network }
                override fun onLost(network: Network) = changed { networks -= network }
            })
        }
    }

    private fun changed(update: () -> Unit) {
        val wasOn: Boolean
        val isOn: Boolean
        synchronized(networks) {
            wasOn = networks.isNotEmpty()
            update()
            isOn = networks.isNotEmpty()
        }
        if (isOn == wasOn) return
        lookup?.cancel()
        if (!isOn) {
            _state.value = null
            return
        }
        _state.value = VpnState(country = null)
        lookup = scope.launch {
            // The VPN needs a moment before traffic flows through it.
            delay(2_000)
            val country = runCatching { countryOfExit() }.getOrNull()
            if (_state.value != null) _state.value = VpnState(country)
        }
    }

    private fun countryOfExit(): String? {
        val connection = URL("https://ipapi.co/json/").openConnection() as HttpURLConnection
        connection.connectTimeout = 8_000
        connection.readTimeout = 8_000
        connection.setRequestProperty("User-Agent", "ArgosHome")
        try {
            if (connection.responseCode !in 200..299) return null
            val code = JSONObject(connection.inputStream.bufferedReader().use { it.readText() }).optString("country_code")
            if (code.length != 2) return null
            return Locale("", code).getDisplayCountry(SPANISH).takeIf { it.isNotBlank() }
        } finally {
            connection.disconnect()
        }
    }

    /** Packages of the installed VPN apps (those that offer a VpnService). */
    fun vpnApps(): List<String> = runCatching {
        context.packageManager.queryIntentServices(Intent(VpnService.SERVICE_INTERFACE), 0)
            .map { it.serviceInfo.packageName }
            .filter { it != context.packageName }
            .distinct()
    }.getOrDefault(emptyList())

    /** The app the shield opens: the one chosen on the phone, or the only (or first) VPN app installed. */
    fun appToOpen(chosen: String?): String? {
        val apps = vpnApps()
        return chosen?.takeIf { it in apps } ?: apps.firstOrNull()
    }

    companion object {
        private val SPANISH: Locale = Locale.forLanguageTag("es-ES")

        @Volatile private var instance: VpnMonitor? = null

        fun get(context: Context): VpnMonitor =
            instance ?: synchronized(this) { instance ?: VpnMonitor(context.applicationContext).also { instance = it } }
    }
}
