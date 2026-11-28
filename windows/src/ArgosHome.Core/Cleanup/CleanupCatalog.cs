namespace ArgosHome.Core.Cleanup;

public enum CleanupGroup
{
    /// <summary>Safe to turn off for almost everyone. Ticked by default the first time.</summary>
    Safe,
    /// <summary>Has a side effect the user should know about. Never ticked by default.</summary>
    Check,
    /// <summary>Shown so the user knows it stays; the app never touches it.</summary>
    Keep,
}

/// <summary>One line of the Limpieza list. A line can cover several Android packages.</summary>
/// <param name="ReturnsOnBoot">Fire OS turns some of its packages back on at every start (seen with Alexa on Fire OS 8.1).</param>
public sealed record CleanupItem(string Id, CleanupGroup Group, string Name, string Description, IReadOnlyList<string> Packages, bool ReturnsOnBoot = false);

/// <summary>
/// Amazon apps and services the app can turn off. They are disabled with <c>pm disable-user</c>, never removed,
/// so they can always be turned back on. Package names come from a Fire TV Stick 4K Max (Fire OS 8.1);
/// packages a device does not have are simply skipped.
/// </summary>
public static class CleanupCatalog
{
    public static IReadOnlyList<CleanupItem> Items { get; } =
    [
        new("photos", CleanupGroup.Safe, "Amazon Photos", "Fotos en la nube de Amazon. Tu launcher muestra tus fotos sin ella.",
            ["com.amazon.bueller.photos"]),
        new("music", CleanupGroup.Safe, "Amazon Music", "Si usas Spotify u otra app de música, no la necesitas.",
            ["com.amazon.bueller.music"]),
        new("kindle", CleanupGroup.Safe, "Kindle", "Libros electrónicos; casi nadie los lee en la tele.",
            ["com.amazon.ods.kindleconnect"]),
        new("shop", CleanupGroup.Safe, "Compras en la tele", "Alexa Shopping: comprar en Amazon desde la tele.",
            ["com.amazon.shoptv.client", "com.amazon.shoptv.firetv.client"]),
        new("promo", CleanupGroup.Safe, "Vídeos promocionales del inicio", "Los avances que se reproducen solos en el inicio de Amazon.",
            ["com.amazon.sneakpeek", "com.amazon.ftvads.deeplinking"]),
        new("telemetry", CleanupGroup.Safe, "Telemetría y registros", "Seis servicios que envían a Amazon métricas, registros y fallos.",
            ["com.amazon.device.metrics", "com.amazon.device.telemetry.emitter", "com.amazon.wirelessmetrics.service",
             "com.amazon.dp.logger", "com.amazon.device.logmanager", "com.amazon.device.crashmanager"]),
        new("acr", CleanupGroup.Safe, "Reconocimiento de lo que ves", "ACR: identifica lo que aparece en pantalla para personalizar anuncios.",
            ["com.amazon.tv.acr"]),
        new("games", CleanupGroup.Safe, "Juegos de Amazon", "El centro de juegos de Amazon.",
            ["com.amazon.gamehub"]),
        new("minitv", CleanupGroup.Safe, "Amazon miniTV", "Servicio de vídeo que solo funciona en India.",
            ["com.amazon.minitv.android.app"]),
        new("tutorials", CleanupGroup.Safe, "Tutoriales, novedades y Early Access", "Guías de bienvenida, notas de versión y programa de pruebas.",
            ["com.amazon.storm.lightning.tutorial", "com.amazon.tmm.tutorial", "com.amazon.tv.releasenotes", "com.amazon.tv.earlyaccess"]),

        new("alexa", CleanupGroup.Check, "Alexa por voz", "Si la quitas, el botón de voz del mando deja de funcionar. Fire OS vuelve a activar parte de ella en cada reinicio.",
            ["com.amazon.vizzini", "com.amazon.tv.alexaalerts", "com.amazon.tv.alexanotifications"], ReturnsOnBoot: true),
        new("silk", CleanupGroup.Check, "Navegador Silk", "Algunas apps lo usan para iniciar sesión.",
            ["com.amazon.cloud9"]),
        // On the 4K Max the screensaver is the Ambient service, and Fire OS accepts no other. Argos Home shows its own
        // while it is open; elsewhere, without Ambient, Fire OS turns the screen off after 5 minutes.
        new("ambient", CleanupGroup.Check, "Salvapantallas (modo Ambiente)", "Gasta mucha RAM. Sin él, Argos Home muestra su salvapantallas en el inicio, pero dentro de otras apps la pantalla se apaga a los 5 minutos.",
            ["com.amazon.tv.ftvambient", "com.amazon.ftv.screensaver"]),
        new("recommendations", CleanupGroup.Check, "Recomendaciones del inicio", "Puede afectar a la fila «Seguir viendo» del inicio de Amazon.",
            ["com.amazon.media.recommendations"]),
        new("ota", CleanupGroup.Check, "Actualizaciones del sistema", "Evita que Amazon deshaga los cambios, pero dejas de recibir parches de seguridad.",
            ["com.amazon.device.software.ota", "com.amazon.device.software.ota.override", "com.amazon.tv.forcedotaupdater.v2"]),

        new("prime", CleanupGroup.Keep, "Prime Video", "La usas.", ["com.amazon.firebat"]),
        new("home", CleanupGroup.Keep, "Inicio de Amazon", "Necesario: Argos Home se abre encima de él al pulsar Inicio.", ["com.amazon.tv.launcher"]),
        new("settings", CleanupGroup.Keep, "Ajustes de Fire TV", "Necesarios para el sistema.", ["com.amazon.tv.settings.v2", "com.amazon.tv.settings.core"]),
        new("store", CleanupGroup.Keep, "Appstore", "Para instalar y actualizar apps.", ["com.amazon.venezia"]),
        new("keyboard", CleanupGroup.Keep, "Teclado", "Necesario para escribir.", ["com.amazon.tv.ime"]),
    ];

    /// <summary>Every package the app may turn off or on. Keep items are excluded on purpose.</summary>
    public static IReadOnlySet<string> ManagedPackages { get; } =
        Items.Where(i => i.Group != CleanupGroup.Keep).SelectMany(i => i.Packages).ToHashSet(StringComparer.Ordinal);
}
