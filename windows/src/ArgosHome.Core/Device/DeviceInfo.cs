namespace ArgosHome.Core.Device;

public sealed record InstalledApp(string PackageName, string? VersionName);

public sealed record DeviceInfo(
    string Serial,
    string ModelCode,
    string ModelName,
    string Manufacturer,
    string SystemVersion,
    string AndroidVersion,
    long? RamTotalBytes,
    long? RamAvailableBytes,
    long? StorageTotalBytes,
    long? StorageAvailableBytes,
    InstalledApp? ArgosTv);
