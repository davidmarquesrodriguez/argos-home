using System.Globalization;
using ArgosHome.Core.Adb;
using ArgosHome.Core.Backups;
using ArgosHome.Core.Jobs;
using ArgosHome.Core.Tuning;

namespace ArgosHome.Core.Cleanup;

public sealed record CleanupItemState(
    string Id,
    CleanupGroup Group,
    string Name,
    string Description,
    IReadOnlyList<string> Packages,
    // Every installed package of the item is disabled.
    bool Disabled,
    // Some, not all, of its packages are disabled (for example, Amazon protected one).
    bool PartlyDisabled,
    // RAM its processes are using right now.
    long RamBytes,
    // Whether the checkbox starts ticked.
    bool Selected,
    // Argos Home had turned it off and something (usually a Fire OS update) turned it back on.
    bool Reactivated);

/// <summary>Everything the Optimización page shows: the apps (Limpieza) and the settings (Velocidad, Privacidad).</summary>
public sealed record CleanupState(string DeviceId, bool HasBackups, IReadOnlyList<CleanupItemState> Items, TuningChoice Tuning);

public sealed record BackupSummary(string Id, DateTimeOffset CreatedAt, string Description, int Packages);

/// <summary>
/// Turns Amazon apps off and on and changes the speed and privacy settings, always saving a
/// backup on the PC first so every change can be undone.
/// </summary>
public sealed class CleanupService(AdbClient adb, BackupStore store)
{
    private static readonly TimeSpan PmTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan StateTimeout = TimeSpan.FromSeconds(40);

    /// <summary>Time given to Android to free memory after closing apps, before measuring it again.</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Time Android needs to write the new app states to disk (it waits about 10 s).</summary>
    public TimeSpan PersistDelay { get; init; } = TimeSpan.FromSeconds(12);

    private sealed record PackageSnapshot(IReadOnlySet<string> Installed, IReadOnlySet<string> Disabled)
    {
        public bool IsInstalled(string package) => Installed.Contains(package);
        public bool IsEnabled(string package) => Installed.Contains(package) && !Disabled.Contains(package);
    }

    private sealed record Change(CleanupItem Item, IReadOnlyList<string> Packages, bool Enable);

    private sealed record SettingChange(string Key, string? Value);

    /// <summary>The serial printed on the device, so backups follow the Fire Stick even if its IP changes.</summary>
    public async Task<string> GetDeviceIdAsync(string serial, CancellationToken ct = default) =>
        DeviceIdFrom(await adb.ShellAsync(serial, "getprop ro.serialno", ct), serial);

    private static string DeviceIdFrom(string answer, string serial)
    {
        var hardware = answer.Trim();
        return BackupStore.SafeDeviceId(hardware.Length > 0 ? hardware : serial);
    }

    public async Task<CleanupState> GetStateAsync(string serial, CancellationToken ct = default)
    {
        var answers = await adb.ShellAllAsync(serial, ["getprop ro.serialno", .. PackageCommands, .. SettingsCommands, "dumpsys meminfo"], ct, StateTimeout);
        var deviceId = DeviceIdFrom(answers[0], serial);
        var packages = ParsePackages(answers[1], answers[2]);
        var settings = ParseSettings([.. answers.Skip(3).Take(SettingsNamespaces.Length)]);
        var memory = AdbParsers.ParseProcessMemory(answers[^1]);
        var hasBackups = store.List(deviceId).Count > 0;
        var disabledByArgos = store.GetDevice(deviceId).DisabledByArgos.ToHashSet(StringComparer.Ordinal);

        var items = new List<CleanupItemState>();
        foreach (var item in CleanupCatalog.Items)
        {
            var installed = item.Packages.Where(packages.IsInstalled).ToList();
            if (installed.Count == 0) continue;

            var disabledCount = installed.Count(p => !packages.IsEnabled(p));
            var disabled = disabledCount == installed.Count;
            // Items Fire OS brings back at every start would raise the warning after each reboot.
            var reactivated = item.Group != CleanupGroup.Keep && !item.ReturnsOnBoot && installed.Any(p => disabledByArgos.Contains(p) && packages.IsEnabled(p));
            var ram = memory.Where(m => installed.Any(p => IsProcessOf(m.Key, p))).Sum(m => m.Value);

            // First visit: suggest the safe group. Afterwards the boxes show what the Fire Stick really has.
            var selected = item.Group != CleanupGroup.Keep
                && (disabled || disabledCount > 0 || reactivated || (!hasBackups && item.Group == CleanupGroup.Safe));

            items.Add(new CleanupItemState(item.Id, item.Group, item.Name, item.Description, installed,
                disabled, disabledCount > 0 && !disabled, ram, selected, reactivated));
        }
        return new CleanupState(deviceId, hasBackups, items, TuningCatalog.Read(settings));
    }

    public async Task<IReadOnlyList<BackupSummary>> ListBackupsAsync(string serial, CancellationToken ct = default)
    {
        var deviceId = await GetDeviceIdAsync(serial, ct);
        return store.List(deviceId).Select(b => new BackupSummary(b.Id, b.CreatedAt, b.Description, b.PackagesEnabled.Count)).ToList();
    }

    /// <summary>
    /// Leaves the Fire Stick matching the page: ticked apps off, unticked ones on, and the speed and
    /// privacy settings as chosen (null keeps them as they are). Keep items and unknown ids are ignored.
    /// </summary>
    public async Task ApplyAsync(string serial, IReadOnlyCollection<string> selectedIds, TuningChoice? tuning, Job job, CancellationToken ct = default)
    {
        if (tuning is { IsValid: false }) throw new ArgumentException("Valor de animaciones no válido.", nameof(tuning));

        var selected = selectedIds.ToHashSet(StringComparer.Ordinal);
        var deviceId = await GetDeviceIdAsync(serial, ct);
        job.Log("Leyendo el estado del Fire Stick…");
        var packages = await ReadPackagesAsync(serial, ct);
        var settings = await ReadSettingsAsync(serial, ct);

        var changes = new List<Change>();
        foreach (var item in CleanupCatalog.Items.Where(i => i.Group != CleanupGroup.Keep))
        {
            var want = selected.Contains(item.Id);
            var pending = item.Packages
                .Where(p => packages.IsInstalled(p) && packages.IsEnabled(p) == want)
                .ToList();
            if (pending.Count > 0) changes.Add(new Change(item, pending, Enable: !want));
        }

        var current = TuningCatalog.Read(settings);
        var settingChanges = tuning is null
            ? []
            : TuningCatalog.Desired(tuning)
                .Where(d => settings.GetValueOrDefault(d.Key) != d.Value)
                .Select(d => new SettingChange(d.Key, d.Value))
                .ToList();

        if (changes.Count == 0 && settingChanges.Count == 0)
        {
            // Unticking an app that an update turned back on means "leave it on": forget it was ours.
            SaveDisabledByArgos(deviceId, packages);
            job.Log("No hay nada que cambiar: el Fire Stick ya está así.", LogKind.Ok);
            job.Finish("No había cambios que aplicar.");
            return;
        }

        var isFirst = store.List(deviceId).Count == 0;
        var description = isFirst
            ? "Estado original del Fire Stick"
            : "Antes de: " + Describe(changes, tuning is null ? [] : TuningCatalog.Describe(current, tuning));
        store.Create(deviceId, description, SnapshotOf(packages), settings);
        job.Log("Copia de seguridad guardada en el PC.", LogKind.Ok);

        await RunChangesAsync(serial, deviceId, changes, settingChanges, job, ct);
    }

    /// <summary>Puts every managed package and setting back the way it was when the backup was taken.</summary>
    public async Task RestoreAsync(string serial, string backupId, Job job, CancellationToken ct = default)
    {
        var deviceId = await GetDeviceIdAsync(serial, ct);
        var backup = store.Get(deviceId, backupId)
            ?? throw new InvalidOperationException("No encuentro esa copia de seguridad para este Fire Stick.");

        job.Log("Leyendo el estado del Fire Stick…");
        var packages = await ReadPackagesAsync(serial, ct);
        var settings = await ReadSettingsAsync(serial, ct);

        var changes = new List<Change>();
        foreach (var item in CleanupCatalog.Items.Where(i => i.Group != CleanupGroup.Keep))
        {
            foreach (var group in item.Packages
                         .Where(p => backup.PackagesEnabled.ContainsKey(p) && packages.IsInstalled(p)
                                     && packages.IsEnabled(p) != backup.PackagesEnabled[p])
                         .GroupBy(p => backup.PackagesEnabled[p]))
            {
                changes.Add(new Change(item, group.ToList(), Enable: group.Key));
            }
        }

        // Only settings the app manages are restored, whatever else the file may contain.
        var settingChanges = (backup.Settings ?? new Dictionary<string, string?>())
            .Where(s => TuningCatalog.Keys.Contains(s.Key) && settings.GetValueOrDefault(s.Key) != s.Value)
            .Select(s => new SettingChange(s.Key, s.Value))
            .ToList();

        if (changes.Count == 0 && settingChanges.Count == 0)
        {
            job.Log("El Fire Stick ya está como en esa copia.", LogKind.Ok);
            job.Finish("No había nada que deshacer.");
            return;
        }

        var when = backup.CreatedAt.ToLocalTime().ToString("d 'de' MMMM, HH:mm", Spanish);
        store.Create(deviceId, $"Antes de volver al {when}", SnapshotOf(packages), settings);
        job.Log("Copia del estado actual guardada, por si quieres volver a él.", LogKind.Ok);

        await RunChangesAsync(serial, deviceId, changes, settingChanges, job, ct);
    }

    private async Task RunChangesAsync(string serial, string deviceId, IReadOnlyList<Change> changes,
        IReadOnlyList<SettingChange> settingChanges, Job job, CancellationToken ct)
    {
        var ramBefore = await ReadAvailableRamAsync(serial, ct);
        var total = changes.Sum(c => c.Packages.Count) + settingChanges.Count;
        var done = 0;
        var failedItems = 0;

        foreach (var change in changes)
        {
            var failed = new List<string>();
            foreach (var package in change.Packages)
            {
                // Packages only ever come from the catalog, never from the page.
                if (!CleanupCatalog.ManagedPackages.Contains(package)) continue;

                var command = change.Enable ? $"pm enable {package}" : $"pm disable-user --user 0 {package}";
                var result = await adb.ShellResultAsync(serial, command, ct, PmTimeout);
                if (!AdbParsers.ParsePackageStateChanged(result.AllOutput)) failed.Add(package);
                job.SetProgress(++done, total);
            }

            var verb = change.Enable ? "activada" : "desactivada";
            if (failed.Count == 0)
            {
                job.Log($"{change.Item.Name}: {verb}.", LogKind.Ok);
            }
            else
            {
                failedItems++;
                var ok = change.Packages.Count - failed.Count;
                var start = ok == 0 ? (change.Enable ? "Amazon no deja activar" : "Amazon no deja desactivar") : $"{ok} de {change.Packages.Count} hechos; Amazon protege";
                job.Log($"{change.Item.Name}: {start} {string.Join(", ", failed)}.", LogKind.Warning);
            }
        }

        if (settingChanges.Count > 0)
        {
            foreach (var setting in settingChanges)
            {
                var (ns, name) = TuningCatalog.Split(setting.Key);
                var command = setting.Value is null ? $"settings delete {ns} {name}" : $"settings put {ns} {name} {Quote(setting.Value)}";
                await adb.ShellAsync(serial, command, ct);
                job.SetProgress(++done, total);
            }
            job.Log($"Ajustes de velocidad y privacidad: {settingChanges.Count} cambiados.", LogKind.Ok);
        }

        SaveDisabledByArgos(deviceId, await ReadPackagesAsync(serial, ct));

        // Android writes app states to disk a few seconds later. Unplugging or restarting the Fire Stick
        // right away loses them (seen in testing), so the job only ends once they are saved.
        if (changes.Count > 0)
        {
            job.Log("Guardando los cambios en el Fire Stick…");
            await Task.Delay(PersistDelay, ct);
        }

        await Task.Delay(SettleDelay, ct);
        var ramAfter = await ReadAvailableRamAsync(serial, ct);

        var summary = failedItems == 0 ? "Cambios aplicados." : $"Cambios aplicados, salvo {failedItems} que Amazon no deja tocar.";
        if (ramBefore is { } b && ramAfter is { } a && changes.Count > 0)
        {
            var line = $"RAM libre: {Mb(b)} antes, {Mb(a)} ahora.";
            job.Log(line, a > b ? LogKind.Ok : LogKind.Info);
            summary += " " + line;
        }
        job.Finish(summary);
    }

    private async Task<PackageSnapshot> ReadPackagesAsync(string serial, CancellationToken ct)
    {
        var answers = await adb.ShellAllAsync(serial, PackageCommands, ct);
        return ParsePackages(answers[0], answers[1]);
    }

    private static readonly string[] PackageCommands = ["pm list packages", "pm list packages -d"];

    private static PackageSnapshot ParsePackages(string installed, string disabled) =>
        new(AdbParsers.ParsePackages(installed).ToHashSet(StringComparer.Ordinal), AdbParsers.ParsePackages(disabled).ToHashSet(StringComparer.Ordinal));

    private static readonly string[] SettingsNamespaces = [.. TuningCatalog.Keys.Select(k => TuningCatalog.Split(k).Namespace).Distinct()];
    private static readonly string[] SettingsCommands = [.. SettingsNamespaces.Select(ns => $"settings list {ns}")];

    /// <summary>The current value of every managed setting, or null when it does not exist.</summary>
    private async Task<IReadOnlyDictionary<string, string?>> ReadSettingsAsync(string serial, CancellationToken ct) =>
        ParseSettings(await adb.ShellAllAsync(serial, SettingsCommands, ct));

    private static IReadOnlyDictionary<string, string?> ParseSettings(IReadOnlyList<string> answers)
    {
        var lists = SettingsNamespaces.Zip(answers).ToDictionary(p => p.First, p => AdbParsers.ParseSettingsList(p.Second), StringComparer.Ordinal);
        return TuningCatalog.Keys.ToDictionary(
            k => k,
            k => { var (ns, name) = TuningCatalog.Split(k); return lists[ns].TryGetValue(name, out var v) ? v : null; },
            StringComparer.Ordinal);
    }

    private void SaveDisabledByArgos(string deviceId, PackageSnapshot packages) =>
        store.SaveDevice(deviceId, new DeviceRecord
        {
            DisabledByArgos = CleanupCatalog.ManagedPackages.Where(p => packages.IsInstalled(p) && !packages.IsEnabled(p)).Order(StringComparer.Ordinal).ToList(),
        });

    private async Task<long?> ReadAvailableRamAsync(string serial, CancellationToken ct) =>
        AdbParsers.ParseMemInfo(await adb.ShellAsync(serial, "cat /proc/meminfo", ct))?.AvailableBytes;

    private static Dictionary<string, bool> SnapshotOf(PackageSnapshot packages) =>
        CleanupCatalog.ManagedPackages.Where(packages.IsInstalled).ToDictionary(p => p, packages.IsEnabled, StringComparer.Ordinal);

    private static string Describe(IReadOnlyList<Change> changes, IEnumerable<string> tuning)
    {
        var off = changes.Where(c => !c.Enable).Select(c => c.Item.Id).Distinct().Count();
        var on = changes.Where(c => c.Enable).Select(c => c.Item.Id).Distinct().Count();
        var parts = new List<string>();
        if (off > 0) parts.Add(off == 1 ? "quitar 1 app" : $"quitar {off} apps");
        if (on > 0) parts.Add(on == 1 ? "volver a activar 1 app" : $"volver a activar {on} apps");
        parts.AddRange(tuning.Select(t => char.ToLowerInvariant(t[0]) + t[1..]));
        return string.Join(" · ", parts);
    }

    /// <summary>A process belongs to a package when it has its name or a sub-process of it (name:service).</summary>
    private static bool IsProcessOf(string process, string package) =>
        process == package || process.StartsWith(package + ":", StringComparison.Ordinal);

    /// <summary>Single quotes keep the device shell from reading a value restored from a backup file.</summary>
    private static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    private static string Mb(long bytes) => (bytes / 1024 / 1024).ToString("N0", Spanish) + " MB";

    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");
}
