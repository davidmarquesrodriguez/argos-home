using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ArgosHome.Core.Apps;

/// <summary>What an APK says about itself in its AndroidManifest.xml.</summary>
public sealed record ApkManifestInfo(string Package, long VersionCode, string? VersionName, string? Label, int? MinSdk, IReadOnlyList<string> NativeAbis);

public sealed class InvalidApkException(string message) : Exception(message);

/// <summary>
/// Reads the package, version and label of an APK without any Android tools: the manifest inside the
/// APK is "binary XML" (AXML), a chunked format with a string pool and one chunk per element.
/// </summary>
public static class ApkManifest
{
    private const ushort ChunkStringPool = 0x0001;
    private const ushort ChunkXml = 0x0003;
    private const ushort ChunkResourceMap = 0x0180;
    private const ushort ChunkStartElement = 0x0102;

    private const byte TypeReference = 0x01;
    private const byte TypeString = 0x03;
    private const byte TypeIntDec = 0x10;
    private const byte TypeIntHex = 0x11;

    // Android's attribute resource ids, used when a shrunk APK leaves the attribute names empty.
    private const uint AttrLabel = 0x01010001;
    private const uint AttrVersionCode = 0x0101021b;
    private const uint AttrVersionName = 0x0101021c;
    private const uint AttrMinSdk = 0x0101020c;
    private const uint AttrVersionCodeMajor = 0x01010576;

    private const int MaxManifestBytes = 8 * 1024 * 1024;

    public static ApkManifestInfo Read(string apkPath)
    {
        ZipArchive zip;
        try
        {
            zip = ZipFile.OpenRead(apkPath);
        }
        catch (InvalidDataException)
        {
            throw new InvalidApkException("El archivo no es un APK válido.");
        }

        using (zip)
        {
            var entry = zip.GetEntry("AndroidManifest.xml") ?? throw new InvalidApkException("El archivo no es un APK: le falta el AndroidManifest.xml.");
            if (entry.Length is <= 0 or > MaxManifestBytes) throw new InvalidApkException("El manifiesto del APK no se puede leer.");

            var bytes = new byte[entry.Length];
            using (var stream = entry.Open())
            {
                stream.ReadExactly(bytes);
            }

            var abis = zip.Entries
                .Where(e => e.FullName.StartsWith("lib/", StringComparison.Ordinal) && e.FullName.EndsWith(".so", StringComparison.Ordinal))
                .Select(e => e.FullName.Split('/'))
                .Where(parts => parts.Length >= 3)
                .Select(parts => parts[1])
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToList();

            return Parse(bytes) with { NativeAbis = abis };
        }
    }

    /// <summary>Parses the binary AndroidManifest.xml.</summary>
    public static ApkManifestInfo Parse(ReadOnlySpan<byte> data)
    {
        try
        {
            return ParseCore(data);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or DecoderFallbackException)
        {
            throw new InvalidApkException("El manifiesto del APK está dañado.");
        }
    }

    private static ApkManifestInfo ParseCore(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || U16(data, 0) != ChunkXml) throw new InvalidApkException("El manifiesto del APK no tiene el formato esperado.");

        string[] strings = [];
        uint[] resourceIds = [];
        string? package = null, versionName = null, label = null;
        long versionCode = 0, versionMajor = 0;
        int? minSdk = null;

        int offset = U16(data, 2);
        while (offset + 8 <= data.Length)
        {
            var type = U16(data, offset);
            var headerSize = U16(data, offset + 2);
            var size = (int)U32(data, offset + 4);
            if (size < 8 || offset + size > data.Length) break;
            var chunk = data.Slice(offset, size);

            switch (type)
            {
                case ChunkStringPool:
                    strings = ReadStringPool(chunk);
                    break;
                case ChunkResourceMap:
                    resourceIds = new uint[(size - headerSize) / 4];
                    for (var i = 0; i < resourceIds.Length; i++) resourceIds[i] = U32(chunk, headerSize + i * 4);
                    break;
                case ChunkStartElement:
                {
                    var ext = headerSize;
                    var name = StringAt(strings, (int)U32(chunk, ext + 4));
                    if (name is not ("manifest" or "application" or "uses-sdk")) break;

                    var attrStart = U16(chunk, ext + 8);
                    var attrSize = U16(chunk, ext + 10);
                    var attrCount = U16(chunk, ext + 12);
                    for (var i = 0; i < attrCount; i++)
                    {
                        var a = ext + attrStart + i * attrSize;
                        var nameIndex = (int)U32(chunk, a + 4);
                        var rawIndex = (int)U32(chunk, a + 8);
                        var dataType = chunk[a + 15];
                        var value = U32(chunk, a + 16);
                        var attr = StringAt(strings, nameIndex);
                        var id = nameIndex >= 0 && nameIndex < resourceIds.Length ? resourceIds[nameIndex] : 0u;

                        string? text = dataType == TypeString ? StringAt(strings, (int)value) : StringAt(strings, rawIndex);
                        bool isInt = dataType is TypeIntDec or TypeIntHex;

                        switch (name)
                        {
                            case "manifest" when attr == "package":
                                package = text;
                                break;
                            case "manifest" when attr == "versionCode" || id == AttrVersionCode:
                                if (isInt) versionCode = value;
                                break;
                            case "manifest" when attr == "versionCodeMajor" || id == AttrVersionCodeMajor:
                                if (isInt) versionMajor = value;
                                break;
                            case "manifest" when attr == "versionName" || id == AttrVersionName:
                                versionName = text;
                                break;
                            case "application" when attr == "label" || id == AttrLabel:
                                // A reference points into resources.arsc; only a literal label is used.
                                if (dataType != TypeReference) label = text;
                                break;
                            case "uses-sdk" when attr == "minSdkVersion" || id == AttrMinSdk:
                                if (isInt) minSdk = (int)value;
                                break;
                        }
                    }
                    break;
                }
            }
            offset += size;
        }

        if (string.IsNullOrWhiteSpace(package)) throw new InvalidApkException("El APK no dice qué app es.");
        return new ApkManifestInfo(package, (versionMajor << 32) | versionCode, versionName, string.IsNullOrWhiteSpace(label) ? null : label, minSdk, []);
    }

    private static string[] ReadStringPool(ReadOnlySpan<byte> chunk)
    {
        var count = (int)U32(chunk, 8);
        var flags = U32(chunk, 16);
        var stringsStart = (int)U32(chunk, 20);
        var utf8 = (flags & 0x100) != 0;
        var headerSize = U16(chunk, 2);

        var result = new string[count];
        for (var i = 0; i < count; i++)
        {
            var at = stringsStart + (int)U32(chunk, headerSize + i * 4);
            result[i] = utf8 ? ReadUtf8(chunk, at) : ReadUtf16(chunk, at);
        }
        return result;
    }

    private static string ReadUtf16(ReadOnlySpan<byte> chunk, int at)
    {
        int length = U16(chunk, at);
        at += 2;
        if ((length & 0x8000) != 0)
        {
            length = ((length & 0x7FFF) << 16) | U16(chunk, at);
            at += 2;
        }
        return Encoding.Unicode.GetString(chunk.Slice(at, length * 2));
    }

    private static string ReadUtf8(ReadOnlySpan<byte> chunk, int at)
    {
        // Character count first (unused), then the byte count; each is 1 or 2 bytes long.
        at += (chunk[at] & 0x80) != 0 ? 2 : 1;
        int length = chunk[at];
        if ((length & 0x80) != 0)
        {
            length = ((length & 0x7F) << 8) | chunk[at + 1];
            at += 2;
        }
        else
        {
            at += 1;
        }
        return Encoding.UTF8.GetString(chunk.Slice(at, length));
    }

    private static string? StringAt(string[] strings, int index) =>
        index >= 0 && index < strings.Length ? strings[index] : null;

    private static ushort U16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);

    private static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
}
