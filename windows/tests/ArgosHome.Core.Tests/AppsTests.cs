using System.IO.Compression;
using System.Text;
using ArgosHome.Core.Adb;
using ArgosHome.Core.Apps;
using ArgosHome.Core.Jobs;

namespace ArgosHome.Core.Tests;

public class AppsTests
{
    private const string Serial = "192.168.1.131:5555";

    // ---------- APK manifest ----------

    [Fact]
    public void Manifest_reads_package_version_label_and_min_sdk()
    {
        var xml = new Axml()
            .Element("manifest", ("package", Axml.Str("com.example.player")), ("versionCode", Axml.Int(42)), ("versionName", Axml.Str("2.1.0")))
            .Element("uses-sdk", ("minSdkVersion", Axml.Int(25)))
            .Element("application", ("label", Axml.Str("Example Player")))
            .Build();

        var info = ApkManifest.Parse(xml);

        Assert.Equal("com.example.player", info.Package);
        Assert.Equal(42, info.VersionCode);
        Assert.Equal("2.1.0", info.VersionName);
        Assert.Equal("Example Player", info.Label);
        Assert.Equal(25, info.MinSdk);
    }

    [Fact]
    public void Manifest_finds_attributes_by_resource_id_when_names_are_stripped_and_ignores_label_references()
    {
        var xml = new Axml(resourceIds: true)
            .Element("manifest", ("package", Axml.Str("com.example.shrunk")), ("", Axml.Int(7, id: 0x0101021b)), ("", Axml.Str("0.7", id: 0x0101021c)))
            .Element("application", ("", Axml.Ref(0x7f120001, id: 0x01010001)))
            .Build();

        var info = ApkManifest.Parse(xml);

        Assert.Equal("com.example.shrunk", info.Package);
        Assert.Equal(7, info.VersionCode);
        Assert.Equal("0.7", info.VersionName);
        Assert.Null(info.Label);
    }

    [Fact]
    public void Manifest_rejects_files_that_are_not_apks()
    {
        Assert.Throws<InvalidApkException>(() => ApkManifest.Parse(Encoding.UTF8.GetBytes("<manifest/>")));

        var path = Path.Combine(Path.GetTempPath(), $"argoshome-test-{Guid.NewGuid():N}.apk");
        File.WriteAllText(path, "not a zip");
        try
        {
            Assert.Throws<InvalidApkException>(() => ApkManifest.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Manifest_reads_native_abis_from_the_apk()
    {
        var path = WriteApk(new Axml().Element("manifest", ("package", Axml.Str("com.example.native")), ("versionCode", Axml.Int(1))).Build(),
            "lib/arm64-v8a/libplayer.so", "lib/armeabi-v7a/libplayer.so");
        try
        {
            var info = ApkManifest.Read(path);
            Assert.Equal(["arm64-v8a", "armeabi-v7a"], info.NativeAbis);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Manifest_reads_the_real_launcher_apk_when_it_has_been_built()
    {
        var apk = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArgosHome.Windows", "launcher", "argos-home.apk"));
        if (!File.Exists(apk)) return; // Built by the Android project; not present on every machine.

        var info = ApkManifest.Read(apk);

        Assert.Equal("app.argos.home", info.Package);
        Assert.True(info.VersionCode > 0);
        Assert.False(string.IsNullOrEmpty(info.VersionName));
    }

    // ---------- Install rules ----------

    private static ApkManifestInfo Apk(long code, string name = "2.0", string package = "com.example.app", int? minSdk = null, params string[] abis) =>
        new(package, code, name, null, minSdk, abis);

    private static readonly string[] FireStickAbis = ["armeabi-v7a", "armeabi"];

    [Fact]
    public void Decide_installs_new_apps_and_updates_older_ones()
    {
        Assert.Equal(ApkVerdict.Install, AppsService.Decide(Apk(20), "App", null, null, FireStickAbis, 30).Verdict);
        Assert.Equal(ApkVerdict.Update, AppsService.Decide(Apk(20), "App", "1.0", 10, FireStickAbis, 30).Verdict);
    }

    [Fact]
    public void Decide_never_downgrades_and_skips_the_same_version()
    {
        var (verdict, message) = AppsService.Decide(Apk(10, "1.13.0"), "ARGOS TV", "1.14.0", 20, FireStickAbis, 30);
        Assert.Equal(ApkVerdict.Older, verdict);
        Assert.Contains("1.14.0", message);

        Assert.Equal(ApkVerdict.SameVersion, AppsService.Decide(Apk(20), "App", "2.0", 20, FireStickAbis, 30).Verdict);
    }

    [Fact]
    public void Decide_refuses_argos_home_wrong_processor_and_too_new_android()
    {
        Assert.Equal(ApkVerdict.IsLauncher, AppsService.Decide(Apk(9, package: "app.argos.home"), "Argos Home", null, null, FireStickAbis, 30).Verdict);
        Assert.Equal(ApkVerdict.WrongProcessor, AppsService.Decide(Apk(1, abis: ["arm64-v8a"]), "App", null, null, FireStickAbis, 30).Verdict);
        Assert.Equal(ApkVerdict.Install, AppsService.Decide(Apk(1, abis: ["arm64-v8a", "armeabi-v7a"]), "App", null, null, FireStickAbis, 30).Verdict);
        Assert.Equal(ApkVerdict.AndroidTooOld, AppsService.Decide(Apk(1, minSdk: 34), "App", null, null, FireStickAbis, 30).Verdict);
    }

    [Theory]
    [InlineData("Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: ...]", "firmada")]
    [InlineData("Failure [INSTALL_FAILED_NO_MATCHING_ABIS]", "procesador")]
    [InlineData("Failure [INSTALL_FAILED_INSUFFICIENT_STORAGE]", "espacio")]
    [InlineData("Failure [SOMETHING_ELSE]", "No se ha podido instalar")]
    public void Install_errors_are_explained(string output, string expected) =>
        Assert.Contains(expected, AppsService.InstallError(output, "App"));

    // ---------- Listing ----------

    [Fact]
    public void Labels_use_known_names_then_the_manifest_then_the_package()
    {
        Assert.Equal("Netflix", AppLabels.For("com.netflix.ninja"));
        Assert.Equal("Mi App", AppLabels.For("com.example.whatever", "Mi App"));
        Assert.Equal("Coolplayer", AppLabels.For("com.example.coolplayer.tv"));
    }

    [Fact]
    public void Listed_apps_leave_out_overlays_argos_home_and_argos_tv()
    {
        Assert.True(AppsService.IsListed("com.netflix.ninja"));
        Assert.False(AppsService.IsListed("com.amazon.tv.settings.v2.overlay.localisation.common"));
        Assert.False(AppsService.IsListed("app.argos.home"));
        Assert.False(AppsService.IsListed("app.argos.iptv"));
    }

    [Fact]
    public void Disk_stats_add_code_data_and_cache_per_app()
    {
        const string output = """
            Latency: 1ms [512B Data Write]
            Package Names: ["com.netflix.ninja","com.android.shell"]
            App Sizes: [100,5]
            App Data Sizes: [20,1]
            Cache Sizes: [3,0]
            """;

        var sizes = AppsService.ParseDiskStats(output);

        Assert.Equal(123, sizes["com.netflix.ninja"]);
        Assert.Equal(6, sizes["com.android.shell"]);
        Assert.Empty(AppsService.ParseDiskStats("Package Names: [broken"));
    }

    [Fact]
    public async Task List_reads_versions_and_sizes_of_the_users_apps_sorted_by_name()
    {
        var runner = new FakeProcessRunner()
            .On($"-s {Serial} shell pm list packages -3", "package:com.netflix.ninja\npackage:app.argos.home\npackage:tv.twitch.android.viewer\npackage:com.amazon.tv.legal.notices.overlay.localisation.common\n")
            .OnPrefix($"-s {Serial} shell echo @com.netflix.ninja", "@com.netflix.ninja\n    versionCode=28901 minSdk=24 targetSdk=36\n    versionName=13.2.4\n@tv.twitch.android.viewer\n    versionCode=1100000020 minSdk=21\n    versionName=13.0.0.4\n")
            .On($"-s {Serial} shell dumpsys diskstats", "Package Names: [\"com.netflix.ninja\"]\nApp Sizes: [1000]\nApp Data Sizes: [24]\nCache Sizes: [0]\n");
        var service = new AppsService(new AdbClient(runner, () => "adb.exe"));

        var apps = await service.ListAsync(Serial);

        Assert.Equal(["Netflix", "Twitch"], apps.Select(a => a.Label));
        Assert.Equal(new UserApp("com.netflix.ninja", "Netflix", "13.2.4", 28901, 1024), apps[0]);
        Assert.Null(apps[1].SizeBytes);
    }

    [Fact]
    public async Task Uninstall_only_touches_listed_apps()
    {
        var runner = new FakeProcessRunner()
            .On($"-s {Serial} shell pm list packages -3", "package:com.netflix.ninja\npackage:app.argos.home\n")
            .On($"-s {Serial} shell pm uninstall com.netflix.ninja", "Success\n");
        var service = new AppsService(new AdbClient(runner, () => "adb.exe"));

        var ok = new Job("1", "t", TimeProvider.System);
        await service.UninstallAsync(Serial, "com.netflix.ninja", ok);
        Assert.Equal(JobState.Done, ok.Snapshot(0).State);

        var refused = new Job("2", "t", TimeProvider.System);
        await service.UninstallAsync(Serial, "app.argos.home", refused);
        Assert.Equal(JobState.Failed, refused.Snapshot(0).State);
        Assert.DoesNotContain(runner.Calls, c => c.Contains("uninstall app.argos.home"));
    }

    // ---------- Helpers ----------

    private static string WriteApk(byte[] manifest, params string[] extraEntries)
    {
        var path = Path.Combine(Path.GetTempPath(), $"argoshome-test-{Guid.NewGuid():N}.apk");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var s = zip.CreateEntry("AndroidManifest.xml").Open()) s.Write(manifest);
        foreach (var e in extraEntries) zip.CreateEntry(e);
        return path;
    }

    /// <summary>Writes a minimal binary AndroidManifest.xml (UTF-16 string pool), like aapt2 does.</summary>
    private sealed class Axml(bool resourceIds = false)
    {
        public readonly record struct Value(byte Type, string? Text, uint Data, uint Id);

        public static Value Str(string text, uint id = 0) => new(0x03, text, 0, id);
        public static Value Int(uint n, uint id = 0) => new(0x10, null, n, id);
        public static Value Ref(uint res, uint id = 0) => new(0x01, null, res, id);

        private readonly List<string> _strings = [];
        private readonly List<uint> _ids = [];
        private readonly List<(string Name, (string Name, Value Value)[] Attrs)> _elements = [];

        public Axml Element(string name, params (string Name, Value Value)[] attrs)
        {
            _elements.Add((name, attrs));
            return this;
        }

        public byte[] Build()
        {
            // Attribute names come first in the pool so the resource map lines up with them.
            foreach (var (_, attrs) in _elements)
                foreach (var (n, v) in attrs)
                {
                    _strings.Add(n);
                    _ids.Add(v.Id);
                }

            var body = new MemoryStream();
            var w = new BinaryWriter(body);
            var attrIndex = 0;
            var elements = new List<byte[]>();
            foreach (var (name, attrs) in _elements)
            {
                var el = new MemoryStream();
                var ew = new BinaryWriter(el);
                ew.Write((ushort)0x0102); ew.Write((ushort)16); ew.Write(36 + attrs.Length * 20);
                ew.Write(1); ew.Write(-1);
                ew.Write(-1); ew.Write(Index(name)); ew.Write((ushort)20); ew.Write((ushort)20); ew.Write((ushort)attrs.Length);
                ew.Write((ushort)0); ew.Write((ushort)0); ew.Write((ushort)0);
                foreach (var (_, v) in attrs)
                {
                    var nameIdx = attrIndex++;
                    var textIdx = v.Text is null ? -1 : Index(v.Text);
                    ew.Write(-1); ew.Write(nameIdx); ew.Write(textIdx);
                    ew.Write((ushort)8); ew.Write((byte)0); ew.Write(v.Type);
                    ew.Write(v.Type == 0x03 ? (uint)textIdx : v.Data);
                }
                elements.Add(el.ToArray());
            }

            var pool = StringPool();
            w.Write(pool);
            if (resourceIds)
            {
                w.Write((ushort)0x0180); w.Write((ushort)8); w.Write(8 + _ids.Count * 4);
                foreach (var id in _ids) w.Write(id);
            }
            foreach (var e in elements) w.Write(e);

            var all = new MemoryStream();
            var aw = new BinaryWriter(all);
            aw.Write((ushort)0x0003); aw.Write((ushort)8); aw.Write(8 + (int)body.Length);
            aw.Write(body.ToArray());
            return all.ToArray();
        }

        private int Index(string s)
        {
            var i = _strings.IndexOf(s, _ids.Count);
            if (i >= 0) return i;
            _strings.Add(s);
            return _strings.Count - 1;
        }

        private byte[] StringPool()
        {
            var data = new MemoryStream();
            var offsets = new List<int>();
            foreach (var s in _strings)
            {
                offsets.Add((int)data.Length);
                data.Write(BitConverter.GetBytes((ushort)s.Length));
                data.Write(Encoding.Unicode.GetBytes(s));
                data.Write(new byte[2]);
            }
            while (data.Length % 4 != 0) data.WriteByte(0);

            var header = 28;
            var start = header + offsets.Count * 4;
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write((ushort)0x0001); w.Write((ushort)header); w.Write(start + (int)data.Length);
            w.Write(offsets.Count); w.Write(0); w.Write(0); w.Write(start); w.Write(0);
            foreach (var o in offsets) w.Write(o);
            w.Write(data.ToArray());
            return ms.ToArray();
        }
    }
}
