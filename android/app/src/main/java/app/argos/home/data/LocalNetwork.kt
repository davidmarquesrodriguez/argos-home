package app.argos.home.data

import java.net.Inet4Address
import java.net.NetworkInterface

object LocalNetwork {
    /**
     * The Fire Stick's address on the home network (Wi-Fi or Ethernet). VPN interfaces (tun, ppp,
     * WireGuard) are skipped: they also have private addresses, but nobody at home can reach them.
     */
    fun address(): Inet4Address? = runCatching {
        NetworkInterface.getNetworkInterfaces().toList()
            .filter { it.isUp && !it.isLoopback && !it.isVirtual && !isVpn(it.name) }
            .flatMap { it.inetAddresses.toList() }
            .filterIsInstance<Inet4Address>()
            .firstOrNull { it.isSiteLocalAddress }
    }.getOrNull()

    private fun isVpn(name: String) = VPN_PREFIXES.any { name.startsWith(it) }

    private val VPN_PREFIXES = listOf("tun", "ppp", "wg", "ipsec", "tap")
}
