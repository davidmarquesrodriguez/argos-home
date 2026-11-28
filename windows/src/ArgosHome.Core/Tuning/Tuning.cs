using System.Globalization;
using System.Text.Json.Serialization;

namespace ArgosHome.Core.Tuning;

/// <summary>The Velocidad and Privacidad choices. Animations is "1", "0.5" or "0".</summary>
public sealed record TuningChoice(string Animations, bool LimitAdTracking, bool NoUsageData, bool QuietNotifications)
{
    public static readonly IReadOnlyList<string> AnimationValues = ["1", "0.5", "0"];

    [JsonIgnore]
    public bool IsValid => AnimationValues.Contains(Animations);
}

/// <summary>
/// The Fire OS settings behind each choice, read on a Fire TV Stick 4K Max (Fire OS 8.1). Keys are
/// "namespace/name", as stored in backups. A null value means "remove the setting" (Android's default).
/// </summary>
public static class TuningCatalog
{
    private static readonly string[] AnimationKeys =
        ["global/window_animation_scale", "global/transition_animation_scale", "global/animator_duration_scale"];

    /// <summary>"Intereses de anuncios" in Fire TV settings, plus the advertising ID limits for Amazon and other apps.</summary>
    private static readonly (string Key, string On, string Off)[] AdTracking =
    [
        ("secure/limit_ad_tracking", "1", "0"),
        ("secure/amz_limit_ad_tracking", "1", "0"),
        ("secure/non_amz_limit_ad_tracking", "1", "0"),
        ("secure/advertisingIdApp:interestBasedAds:value", "0", "1"),
    ];

    /// <summary>"Recopilar datos de uso de apps / del dispositivo" and the metric uploads behind them.</summary>
    private static readonly (string Key, string On, string Off)[] UsageData =
    [
        ("secure/USAGE_METRICS_UPLOAD_ENABLED", "0", "1"),
        ("secure/usage_metrics_marketing_enabled", "0", "1"),
        ("secure/pact_usage_collection_enabled", "0", "1"),
        ("secure/settingsApp:appUsageData:value", "0", "1"),
        ("secure/settingsApp:deviceUsageData:value", "0", "1"),
    ];

    /// <summary>Pop-up notifications on top of what is playing.</summary>
    private const string HeadsUp = "global/heads_up_notifications_enabled";

    public static IReadOnlyList<string> Keys { get; } =
        [.. AnimationKeys, .. AdTracking.Select(a => a.Key), .. UsageData.Select(u => u.Key), HeadsUp];

    /// <summary>What the Fire Stick has now, from its current settings.</summary>
    public static TuningChoice Read(IReadOnlyDictionary<string, string?> settings)
    {
        var scale = settings.GetValueOrDefault("global/window_animation_scale");
        var animations = double.TryParse(scale, NumberStyles.Float, CultureInfo.InvariantCulture, out var s)
            ? s switch { 0 => "0", <= 0.5 => "0.5", _ => "1" }
            : "1";
        return new TuningChoice(
            animations,
            LimitAdTracking: settings.GetValueOrDefault("secure/limit_ad_tracking") == "1",
            NoUsageData: settings.GetValueOrDefault("secure/USAGE_METRICS_UPLOAD_ENABLED") == "0",
            QuietNotifications: settings.GetValueOrDefault(HeadsUp) == "0");
    }

    /// <summary>The value every managed setting must have for this choice.</summary>
    public static IReadOnlyDictionary<string, string?> Desired(TuningChoice choice)
    {
        var desired = new Dictionary<string, string?>(StringComparer.Ordinal);
        var scale = choice.Animations switch { "0" => "0.0", "0.5" => "0.5", _ => "1.0" };
        foreach (var key in AnimationKeys) desired[key] = scale;
        foreach (var (key, on, off) in AdTracking) desired[key] = choice.LimitAdTracking ? on : off;
        foreach (var (key, on, off) in UsageData) desired[key] = choice.NoUsageData ? on : off;
        desired[HeadsUp] = choice.QuietNotifications ? "0" : "1";
        return desired;
    }

    /// <summary>Short Spanish text for the review list and backup names.</summary>
    public static IEnumerable<string> Describe(TuningChoice from, TuningChoice to)
    {
        if (from.Animations != to.Animations)
            yield return "Animaciones: " + to.Animations switch { "0" => "desactivadas", "0.5" => "0,5×", _ => "normales" };
        if (from.LimitAdTracking != to.LimitAdTracking)
            yield return to.LimitAdTracking ? "Bloquear el seguimiento de anuncios" : "Permitir el seguimiento de anuncios";
        if (from.NoUsageData != to.NoUsageData)
            yield return to.NoUsageData ? "Desactivar la recogida de datos de uso" : "Activar la recogida de datos de uso";
        if (from.QuietNotifications != to.QuietNotifications)
            yield return to.QuietNotifications ? "Silenciar los avisos emergentes" : "Volver a mostrar los avisos emergentes";
    }

    /// <summary>Splits "secure/limit_ad_tracking" into the namespace and the name for <c>settings put</c>.</summary>
    public static (string Namespace, string Name) Split(string key)
    {
        var slash = key.IndexOf('/');
        return (key[..slash], key[(slash + 1)..]);
    }
}
