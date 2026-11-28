namespace ArgosHome.Core.Device;

/// <summary>
/// Friendly names for Fire TV model codes (<c>ro.product.model</c>).
/// Only codes whose model is well known are listed; any other code is shown as is.
/// </summary>
public static class FireTvModels
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AFTKRT"] = "Fire TV Stick 4K Max (2.ª generación)",
        ["AFTKM"] = "Fire TV Stick 4K (2.ª generación)",
        ["AFTKA"] = "Fire TV Stick 4K Max (1.ª generación)",
        ["AFTMM"] = "Fire TV Stick 4K (1.ª generación)",
        ["AFTSSS"] = "Fire TV Stick (3.ª generación)",
        ["AFTSS"] = "Fire TV Stick Lite",
    };

    public static string NameFor(string modelCode) =>
        Names.TryGetValue(modelCode, out var name) ? name : modelCode;
}
