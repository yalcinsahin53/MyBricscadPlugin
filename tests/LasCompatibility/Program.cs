using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BricsCadHag;

if (args.Length == 3 && args[0] == "--repair-v160")
{
    RepairMetadata(args[1], args[2]);
    return;
}
if (args.Length == 3 && args[0] == "--make-3dsurvey-compat")
{
    Make3DSurveyCompat(args[1], args[2]);
    return;
}
if (args.Length == 2 && args[0] == "--test-pdal-noise")
{
    await VerifyPdalNoise(Path.GetFullPath(args[1]));
    await VerifyPdalBuilding(Path.GetFullPath(args[1]));
    return;
}

string root = args.Length == 1 ? Path.GetFullPath(args[0]) : Path.Combine(Path.GetTempPath(), "hag-las-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var names = new Dictionary<byte, string> { [222] = "HAG < 0.3", [223] = "0.3 ≤ HAG < 1", [224] = "1 ≤ HAG < 2", [225] = "HAG ≥ 2" };
var metadata = names.Select(p => (p.Key, p.Value, p.Value, "HAGTools_Classify_v1", 0.9)).ToList();
byte[] lookup = VlrBuilder.BuildClassificationLookup(names);
Check(lookup.Length == 8 * 16, "Classification Lookup must contain only defined classes and aliases");
var lookupNames = Enumerable.Range(0, lookup.Length / 16)
    .ToDictionary(i => lookup[i * 16], i => Encoding.ASCII.GetString(lookup, i * 16 + 1, 15).TrimEnd('\0'));
Check(lookupNames.Count == 8, "Lookup record count");
Check(lookupNames[223] == "0.3 <= HAG < 1", "ASCII lookup name");
Check(lookupNames[30] == "HAG < 0.3", "Legacy alias for class 222");
Check(lookupNames[31] == "0.3 <= HAG < 1", "Legacy alias for class 223");
Check(lookupNames[0] == "1 <= HAG < 2", "Legacy alias for class 224");
Check(lookupNames[1] == "HAG >= 2", "Legacy alias for class 225");
for (int offset = 0; offset < lookup.Length; offset += 16)
    Check(lookup.AsSpan(offset + 1, 15).ToArray().All(b => b < 128), "Lookup descriptions are ASCII");
byte[] extra = VlrBuilder.BuildExtraBytesVlr();
Check(extra.Length == 192 && extra[2] == 10, "HAG Extra Bytes descriptor");
Check((extra[3] & 1) != 0 && double.IsNaN(BitConverter.ToDouble(extra, 40)), "HAG no-data descriptor");
Check(BitConverter.ToDouble(extra, 112) == 1.0, "HAG identity scale");

foreach (int format in new[] { 0, 2, 3, 7 })
{
    int length = format switch { 0 => 20, 2 => 26, 3 => 34, _ => 36 };
    string source = Path.Combine(root, $"source-pf{format}.las");
    byte[] header = new byte[375];
    Encoding.ASCII.GetBytes("LASF").CopyTo(header, 0);
    header[24] = 1; header[25] = 4;
    W16(header, 94, 375); W32(header, 96, 375);
    header[104] = (byte)format; W16(header, 105, (ushort)length);
    W64(header, 247, 4); W64(header, 255, 4);
    foreach (int offset in new[] { 131, 139, 147 }) WD(header, offset, 0.001);
    WD(header, 179, 13); WD(header, 187, 10);
    WD(header, 195, 20); WD(header, 203, 20);
    WD(header, 211, 30); WD(header, 219, 30);
    using (var stream = File.Create(source))
    {
        stream.Write(header);
        for (int i = 0; i < 4; i++)
        {
            var record = new byte[length];
            W32(record, 0, (uint)(10000 + i * 1000)); W32(record, 4, 20000); W32(record, 8, 30000);
            W16(record, 12, 1234);
            if (format < 6)
            {
                record[14] = 0xC9; // first return of one; scan direction and edge set
                record[15] = 0xE1; // unclassified + synthetic, key point, withheld
                record[16] = 3;
                if (format == 3) WD(record, 20, 12345);
                if (format is 2 or 3) { int rgb = format == 2 ? 20 : 28; W16(record, rgb, 100); W16(record, rgb + 2, 200); W16(record, rgb + 4, 300); }
            }
            else
            {
                record[14] = 0x11; record[15] = 0xC7; record[16] = 1;
                W16(record, 18, 500); WD(record, 22, 12345);
                W16(record, 30, 100); W16(record, 32, 200); W16(record, 34, 300);
            }
            stream.Write(record);
        }
    }
    var sourceHeader = LasRawReader.ReadHeader(source);
    string output = Path.Combine(root, $"classified-pf{format}.las");
    double[] hags = { 0.1, 0.5, 1.5, 2.5 };
    using (var writer = new LasClassifiedWriter(output, sourceHeader, names, metadata))
        LasRawReader.ScanRecords(source, sourceHeader,
            (b, o, p, i) => writer.WriteClassified(b, o, hags[(int)i], (byte)(222 + i), p),
            null, 0, 100, "test", CancellationToken.None);
    var result = LasRawReader.ReadHeader(output);
    Check(result.PointCount == 4 && result.VersionMinor == 4, "Output count/version");
    Check(result.PointDataEnd == result.FileLength, "Output record length/offset");
    Check(result.PointFormat == (format == 0 ? 6 : 7), "Output point format");
    LasRawReader.ScanRecords(output, result, (b, o, p, i) =>
    {
        Check(b[o + 16] == 222 + i, "8-bit class code");
        Check((b[o + 15] & 0xC7) == 0xC7, "Legacy flags preserved");
        Check(BitConverter.ToDouble(b, o + result.PointRecordLength - 8) == hags[(int)i], "HAG metres");
        Check(BitConverter.ToDouble(b, o + 22) == (format is 0 or 2 ? 0 : 12345), "GPS time");
        if (format != 0) Check(BitConverter.ToUInt16(b, o + 30) == 100 && BitConverter.ToUInt16(b, o + 34) == 300, "RGB");
        Check(p.X == 10 + (int)i && p.Y == 20 && p.Z == 30, "XYZ");
    }, null, 0, 100, "verify", CancellationToken.None);

    var legacyNames = Enumerable.Range(0, 4)
        .ToDictionary(i => (byte)(20 + i), i => names[(byte)(222 + i)]);
    string legacyOutput = Path.Combine(root, $"classified-direct-compat-from-pf{format}.las");
    using (var writer = new Las12ClassifiedWriter(legacyOutput, source, sourceHeader, legacyNames))
        LasRawReader.ScanRecords(source, sourceHeader,
            (b, o, p, i) => writer.WriteClassified(b, o, hags[(int)i], (byte)(20 + i), p),
            null, 0, 100, "legacy writer test", CancellationToken.None);

    var legacyHeader = LasRawReader.ReadHeader(legacyOutput);
    Check(legacyHeader.VersionMinor == 2 && legacyHeader.PointFormat == 3, "Direct legacy output format");
    Check(legacyHeader.PointCount == 4 && legacyHeader.PointRecordLength == 42, "Direct legacy output size");
    LasRawReader.ScanRecords(legacyOutput, legacyHeader, (b, o, p, i) =>
    {
        Check((b[o + 15] & 0x1F) == 20 + (int)i, "Direct legacy class code");
        Check((b[o + 15] & 0xE0) == 0xE0, "Direct legacy class flags");
        Check((b[o + 14] & 0xC0) == 0xC0, "Direct legacy scan flags");
        Check(BitConverter.ToDouble(b, o + 34) == hags[(int)i], "Direct legacy HAG");
        Check(BitConverter.ToDouble(b, o + 20) == (format is 0 or 2 ? 0 : 12345), "Direct legacy GPS");
        if (format is 2 or 3 or 7)
            Check(BitConverter.ToUInt16(b, o + 28) == 100 && BitConverter.ToUInt16(b, o + 32) == 300, "Direct legacy RGB");
        else
            Check(BitConverter.ToUInt16(b, o + 28) == 0 && BitConverter.ToUInt16(b, o + 32) == 0, "Direct legacy absent RGB");
        Check(p.X == 10 + (int)i && p.Y == 20 && p.Z == 30, "Direct legacy XYZ");
    }, null, 0, 100, "legacy writer verify", CancellationToken.None);
}

VerifyHagNoise(root);

foreach (int vegetationFormat in new[] { 0, 2, 3, 7 })
{
    string vegetationFormatInput = Path.Combine(root, $"classified-pf{vegetationFormat}.las");
    string vegetationOutput = Path.Combine(root, $"vegetation-pf{vegetationFormat}.las");
    var vegetationResult = VegetationClassificationWriter.Apply(
        vegetationFormatInput, vegetationFormatInput, vegetationOutput,
        classifyLow: true, lowMinimum: 0.3, lowMaximum: 1.0,
        classifyHigh: true, highMinimum: 2.0,
        preserveExistingNonVegetationClasses: false,
        progress: null, cancellationToken: CancellationToken.None);
    Check(vegetationResult.LowCount == 1 && vegetationResult.HighCount == 1,
        $"Vegetation point counts from source PF{vegetationFormat}");
    var vegetationHeader = LasRawReader.ReadHeader(vegetationOutput);
    Check(vegetationHeader.VersionMinor == 4 && vegetationHeader.PointFormat == (vegetationFormat == 0 ? 6 : 7) && vegetationHeader.PointCount == 4,
        $"Vegetation output profile from source PF{vegetationFormat}");
    var vegetationCodes = new List<byte>();
    LasRawReader.ScanRecords(vegetationOutput, vegetationHeader, (buffer, offset, point, index) =>
    {
        vegetationCodes.Add(LasPointRecord.Classification(buffer, offset, vegetationHeader.PointFormat));
        Check(BinaryPrimitives.ReadDoubleLittleEndian(buffer.AsSpan(offset + vegetationHeader.PointRecordLength - 8, 8)) ==
            new[] { 0.1, 0.5, 1.5, 2.5 }[(int)index], $"Vegetation HAG preserved from source PF{vegetationFormat}");
        Check((buffer[offset + 15] & 0xC7) == 0xC7, $"Vegetation flags preserved from source PF{vegetationFormat}");
    }, null, 0, 100, $"vegetation PF{vegetationFormat}", CancellationToken.None);
    Check(vegetationCodes.SequenceEqual(new byte[] { 222, 3, 224, 5 }),
        $"Vegetation ranges write LAS classes 3/5 from source PF{vegetationFormat}");
}

string vegetationInput = Path.Combine(root, "classified-pf7.las");

string vegetationBase = Path.Combine(root, "vegetation-base-pf7.las");
string vegetationOnlyOutput = Path.Combine(root, "vegetation-only-pf7.las");
File.Copy(vegetationInput, vegetationBase, true);
var vegetationBaseHeader = LasRawReader.ReadHeader(vegetationBase);
using (var vegetationBaseStream = new FileStream(vegetationBase, FileMode.Open, FileAccess.Write, FileShare.None))
{
    byte[] originalClasses = { 1, 1, 2, 6 };
    for (int i = 0; i < originalClasses.Length; i++)
    {
        vegetationBaseStream.Position = vegetationBaseHeader.OffsetToPointData + (long)i * vegetationBaseHeader.PointRecordLength + 16;
        vegetationBaseStream.WriteByte(originalClasses[i]);
    }
}
VegetationClassificationWriter.Apply(
    vegetationBase, vegetationInput, vegetationOnlyOutput,
    classifyLow: true, lowMinimum: 0.3, lowMaximum: 1.0,
    classifyHigh: true, highMinimum: 2.0,
    preserveExistingNonVegetationClasses: true,
    progress: null, cancellationToken: CancellationToken.None);
var vegetationOnlyHeader = LasRawReader.ReadHeader(vegetationOnlyOutput);
var vegetationOnlyCodes = new List<byte>();
LasRawReader.ScanRecords(vegetationOnlyOutput, vegetationOnlyHeader, (buffer, offset, point, index) =>
    vegetationOnlyCodes.Add(LasPointRecord.Classification(buffer, offset, vegetationOnlyHeader.PointFormat)),
    null, 0, 100, "vegetation-only test", CancellationToken.None);
Check(vegetationOnlyCodes.SequenceEqual(new byte[] { 1, 3, 2, 6 }), "Vegetation-only preserves Ground and existing Building classes");

string noiseVegetationInput = Path.Combine(root, "vegetation-noise-base-pf7.las");
string noiseVegetationOutput = Path.Combine(root, "vegetation-noise-pf7.las");
File.Copy(vegetationBase, noiseVegetationInput, true);
var noiseBaseHeader = LasRawReader.ReadHeader(noiseVegetationInput);
using (var noiseInputStream = new FileStream(noiseVegetationInput, FileMode.Open, FileAccess.Write, FileShare.None))
{
    noiseInputStream.Position = noiseBaseHeader.OffsetToPointData + noiseBaseHeader.PointRecordLength + 16;
    noiseInputStream.WriteByte(7);
}
VegetationClassificationWriter.Apply(
    noiseVegetationInput, vegetationInput, noiseVegetationOutput,
    classifyLow: true, lowMinimum: 0.3, lowMaximum: 1.0,
    classifyHigh: true, highMinimum: 2.0,
    preserveExistingNonVegetationClasses: true,
    progress: null, cancellationToken: CancellationToken.None);
var noiseVegetationHeader = LasRawReader.ReadHeader(noiseVegetationOutput);
var noiseVegetationCodes = new List<byte>();
LasRawReader.ScanRecords(noiseVegetationOutput, noiseVegetationHeader, (buffer, offset, point, index) =>
    noiseVegetationCodes.Add(LasPointRecord.Classification(buffer, offset, noiseVegetationHeader.PointFormat)),
    null, 0, 100, "noise vegetation test", CancellationToken.None);
Check(noiseVegetationCodes.SequenceEqual(new byte[] { 1, 7, 2, 6 }), "Noise class 7 and existing classes take priority over vegetation");
foreach (bool lowOnly in new[] { true, false })
{
    string singleOutput = Path.Combine(root, lowOnly ? "vegetation-low-only.las" : "vegetation-high-only.las");
    var singleResult = VegetationClassificationWriter.Apply(
        noiseVegetationInput, vegetationInput, singleOutput,
        classifyLow: lowOnly, lowMinimum: 0.3, lowMaximum: 1.0,
        classifyHigh: !lowOnly, highMinimum: 1.5,
        preserveExistingNonVegetationClasses: false,
        progress: null, cancellationToken: CancellationToken.None);
    var singleHeader = LasRawReader.ReadHeader(singleOutput);
    var singleCodes = new List<byte>();
    LasRawReader.ScanRecords(singleOutput, singleHeader, (b, o, p, i) =>
        singleCodes.Add(LasPointRecord.Classification(b, o, singleHeader.PointFormat)),
        null, 0, 100, "single vegetation verify", CancellationToken.None);
    Check(singleCodes[1] == 7 && (lowOnly ? singleResult.LowCount == 0 : singleResult.HighCount == 1),
        "Single vegetation classifiers preserve Noise independently");
}

// Preserve the requested collision policy: occupied source codes get a free code,
// rather than silently relabelling an existing source class.
string compatibilityPath = Path.Combine(root, "compat-pf7.las");
Make3DSurveyCompat(Path.Combine(root, "classified-pf7.las"), compatibilityPath);
var compatibilityHeader = LasRawReader.ReadHeader(compatibilityPath);
Check(compatibilityHeader.VersionMinor == 2 && compatibilityHeader.PointFormat == 3, "3Dsurvey compatibility format");
Check(compatibilityHeader.PointRecordLength == 42 && compatibilityHeader.PointCount == 4, "3Dsurvey compatibility record layout");
using (var stream = File.OpenRead(compatibilityPath))
{
    stream.Position = 227;
    byte[] vlrHeader = new byte[54]; stream.ReadExactly(vlrHeader);
    Check(Encoding.ASCII.GetString(vlrHeader, 2, 16).TrimEnd('\0') == "LASF_Spec" && BitConverter.ToUInt16(vlrHeader, 18) == 0, "Compatibility classification VLR identity");
    int vlrLength = BitConverter.ToUInt16(vlrHeader, 20);
    Check(vlrLength == 64, "Compatibility lookup includes four compact records");
    byte[] data = new byte[vlrLength]; stream.ReadExactly(data);
    var compatNames = Enumerable.Range(0, vlrLength / 16)
        .ToDictionary(i => data[i * 16], i => Encoding.ASCII.GetString(data, i * 16 + 1, 15).TrimEnd('\0'));
    for (int i = 0; i < 4; i++)
        Check(compatNames[(byte)(20 + i)] == new[] { "HAG < 0.3", "0.3 <= HAG < 1", "1 <= HAG < 2", "HAG >= 2" }[i], "Compatibility class name");
}
LasRawReader.ScanRecords(compatibilityPath, compatibilityHeader, (b, o, p, i) =>
{
    Check((b[o + 15] & 0x1F) == 20 + (int)i, "Legacy 5-bit class code");
    Check((b[o + 15] & 0xE0) == 0xE0, "Legacy classification flags preserved");
    Check((b[o + 14] & 0xC0) == 0xC0, "Legacy scan flags preserved");
    Check(BitConverter.ToDouble(b, o + 34) == new[] { 0.1, 0.5, 1.5, 2.5 }[(int)i], "Compatibility HAG preserved");
    Check(BitConverter.ToDouble(b, o + 20) == 12345, "Compatibility GPS time preserved");
    Check(BitConverter.ToUInt16(b, o + 28) == 100 && BitConverter.ToUInt16(b, o + 32) == 300, "Compatibility RGB preserved");
    Check(p.X == 10 + (int)i && p.Y == 20 && p.Z == 30, "Compatibility XYZ preserved");
}, null, 0, 100, "compatibility verify", CancellationToken.None);

var manager = new ClassCodeManager(new byte[] { 222, 223 }, new Random(1));
byte assigned = manager.AssignNextCode("new band");
Check(assigned >= 224 && manager.CollisionWarnings.Count == 1, "Collision policy unchanged");
Check(manager.BuildLookup(new[] { "new band" })[assigned] == "new band", "New name linked to assigned code");
Console.WriteLine("PASS: LAS lookup, HAG units, PF0/2/3/7 conversion, legacy 3Dsurvey copy, RGB/GPS/flags, class codes, collision policy.");
Console.WriteLine("Fixtures: " + root);

static void Make3DSurveyCompat(string inputPath, string outputPath)
{
    var info = LasRawReader.ReadHeader(inputPath);
    if (info.VersionMinor != 4 || info.PointFormat != 7 || info.PointRecordLength != 44 || info.TailLength != 0)
        throw new InvalidDataException("Expected a HAG LAS 1.4 Point Format 7 file with one HAG double and no trailing data.");
    if (info.PointCount > uint.MaxValue)
        throw new InvalidDataException("LAS 1.2 cannot represent more than UInt32.MaxValue points.");
    if (StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath)))
        throw new InvalidOperationException("Input and output paths must be different.");

    using var input = File.OpenRead(inputPath);
    byte[] sourceHeader = new byte[info.HeaderSize]; input.ReadExactly(sourceHeader);
    input.Position = info.HeaderSize;
    var sourceNames = new Dictionary<byte, string>();
    bool hagDescriptorFound = false;
    for (uint i = 0; i < info.VlrCount; i++)
    {
        byte[] vlrHeader = new byte[54]; input.ReadExactly(vlrHeader);
        byte[] body = new byte[BitConverter.ToUInt16(vlrHeader, 20)]; input.ReadExactly(body);
        string userId = Encoding.ASCII.GetString(vlrHeader, 2, 16).TrimEnd('\0');
        ushort recordId = BitConverter.ToUInt16(vlrHeader, 18);
        if (userId != "LASF_Spec") continue;
        if (recordId == 0)
        {
            if (body.Length % 16 != 0) throw new InvalidDataException("Classification Lookup VLR length is not a multiple of 16.");
            for (int offset = 0; offset < body.Length; offset += 16)
                sourceNames[body[offset]] = Encoding.ASCII.GetString(body, offset + 1, 15).TrimEnd('\0');
        }
        else if (recordId == 4 && body.Length == 192 && Encoding.ASCII.GetString(body, 4, 32).TrimEnd('\0') == "HAG")
        {
            hagDescriptorFound = true;
        }
    }
    if (!hagDescriptorFound) throw new InvalidDataException("HAG Extra Bytes descriptor is missing.");

    var sourceToLegacy = new Dictionary<byte, byte>();
    var legacyNames = new SortedDictionary<byte, string>();
    foreach (var item in sourceNames.Where(x => x.Key >= 222).OrderBy(x => x.Key))
    {
        if (sourceToLegacy.Count == 12) throw new InvalidDataException("LAS 1.2 supports only 12 user class codes in the selected 20-31 range.");
        byte legacyCode = (byte)(20 + sourceToLegacy.Count);
        sourceToLegacy.Add(item.Key, legacyCode);
        legacyNames.Add(legacyCode, item.Value);
    }
    if (sourceToLegacy.Count == 0) throw new InvalidDataException("No HAG custom classes (222+) were found in the lookup VLR.");

    byte[] lookup = VlrBuilder.BuildClassificationLookup(legacyNames);
    byte[] extraBytes = VlrBuilder.BuildExtraBytesVlr();
    byte[] header = sourceHeader.AsSpan(0, 227).ToArray();
    header[24] = 1; header[25] = 2;
    W16(header, 94, 227);
    header[104] = 3;
    W16(header, 105, 42);
    W32(header, 107, (uint)info.PointCount);
    W32(header, 100, 2);

    string? outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
    if (outputDirectory != null) Directory.CreateDirectory(outputDirectory);
    string temporaryPath = outputPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        uint[] byReturn = new uint[5];
        long pointOffset;
        using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4 << 20, FileOptions.SequentialScan))
        {
            output.SetLength(227);
            long vlrPosition = 227;
            vlrPosition = VlrBuilder.WriteVlr(output, vlrPosition, "LASF_Spec", 0, lookup, "Classification Lookup");
            vlrPosition = VlrBuilder.WriteVlr(output, vlrPosition, "LASF_Spec", 4, extraBytes, "Extra Bytes (HAG)");
            pointOffset = vlrPosition;

            input.Position = info.OffsetToPointData;
            const int batchPointCount = 1 << 16;
            byte[] sourceBuffer = new byte[info.PointRecordLength * batchPointCount];
            byte[] targetBuffer = new byte[42 * batchPointCount];
            ulong pointsWritten = 0;
            while (pointsWritten < info.PointCount)
            {
                int count = (int)Math.Min((ulong)batchPointCount, info.PointCount - pointsWritten);
                int sourceBytes = count * info.PointRecordLength;
                int targetBytes = count * 42;
                input.ReadExactly(sourceBuffer.AsSpan(0, sourceBytes));
                for (int i = 0; i < count; i++)
                {
                    ReadOnlySpan<byte> src = sourceBuffer.AsSpan(i * info.PointRecordLength, info.PointRecordLength);
                    Span<byte> dst = targetBuffer.AsSpan(i * 42, 42);
                    byte pointCode = src[16];
                    if (!sourceToLegacy.TryGetValue(pointCode, out byte legacyCode))
                        throw new InvalidDataException($"Point class {pointCode} has no HAG class lookup entry.");

                    byte returnInfo = src[14];
                    byte flags = src[15];
                    int returnNumber = returnInfo & 0x0F;
                    int numberOfReturns = (returnInfo >> 4) & 0x0F;
                    if (returnNumber > 7 || numberOfReturns > 7)
                        throw new InvalidDataException("LAS 1.2 Point Format 3 cannot represent return counts above 7.");

                    src[..14].CopyTo(dst);
                    dst[14] = (byte)(returnNumber | (numberOfReturns << 3) | (flags & 0xC0));
                    dst[15] = (byte)(((flags & 0x07) << 5) | legacyCode);
                    short scanAngle = BinaryPrimitives.ReadInt16LittleEndian(src[18..20]);
                    dst[16] = unchecked((byte)(sbyte)Math.Clamp((int)Math.Round(scanAngle * 0.006), -90, 90));
                    dst[17] = src[17];
                    src[20..22].CopyTo(dst[18..20]);
                    src[22..36].CopyTo(dst[20..34]);
                    src[36..44].CopyTo(dst[34..42]);

                    if (returnNumber is >= 1 and <= 5) byReturn[returnNumber - 1]++;
                }
                output.Write(targetBuffer, 0, targetBytes);
                pointsWritten += (uint)count;
            }

            W32(header, 96, checked((uint)pointOffset));
            for (int i = 0; i < byReturn.Length; i++) W32(header, 111 + i * 4, byReturn[i]);
            output.Position = 0;
            output.Write(header);
        }

        var converted = LasRawReader.ReadHeader(temporaryPath);
        if (converted.VersionMinor != 2 || converted.PointFormat != 3 || converted.PointCount != info.PointCount || converted.PointDataEnd != converted.FileLength)
            throw new InvalidDataException("Generated LAS 1.2 compatibility file failed structural validation.");
        File.Move(temporaryPath, outputPath);
        Console.WriteLine($"PASS: {converted.PointCount:N0} points converted to LAS 1.2 PF3; custom classes mapped to 20-{19 + sourceToLegacy.Count}, HAG/RGB/GPS retained.");
        Console.WriteLine("3Dsurvey compatibility LAS: " + Path.GetFullPath(outputPath));
    }
    finally
    {
        if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
    }
}

static void RepairMetadata(string inputPath, string outputPath)
{
    var info = LasRawReader.ReadHeader(inputPath);
    // A narrow repair for v1.6.0 output only: no point conversion, no HAG recalculation.
    if (info.VersionMinor != 4 || info.PointFormat < 6 || info.TailLength != 0)
        throw new InvalidDataException("Expected a HAG v1.6.0 LAS 1.4 file without trailing data.");
    using var input = File.OpenRead(inputPath);
    byte[] header = new byte[info.HeaderSize]; input.ReadExactly(header);
    var vlrs = new List<(byte[] Header, byte[] Body)>();
    Dictionary<byte, string>? names = null;
    for (uint i = 0; i < info.VlrCount; i++)
    {
        byte[] vh = new byte[54]; input.ReadExactly(vh);
        byte[] body = new byte[BitConverter.ToUInt16(vh, 20)]; input.ReadExactly(body);
        if (Encoding.ASCII.GetString(vh, 2, 16).TrimEnd('\0') == VlrBuilder.CustomUserId && BitConverter.ToUInt16(vh, 18) == VlrBuilder.CustomRecordId)
        {
            using var json = JsonDocument.Parse(body);
            names = json.RootElement.EnumerateArray().ToDictionary(c => c.GetProperty("Code").GetByte(), c => c.GetProperty("NameTR").GetString()!);
        }
        vlrs.Add((vh, body));
    }
    if (names == null) throw new InvalidDataException("HAGTOOLS class metadata missing.");
    bool lookupFound = false, hagFound = false;
    for (int i = 0; i < vlrs.Count; i++)
    {
        var (vh, body) = vlrs[i];
        if (Encoding.ASCII.GetString(vh, 2, 16).TrimEnd('\0') != "LASF_Spec") continue;
        ushort id = BitConverter.ToUInt16(vh, 18);
        if (id == 0) { body = VlrBuilder.BuildClassificationLookup(names); lookupFound = true; }
        if (id == 4 && body.Length == 192 && Encoding.ASCII.GetString(body, 4, 32).TrimEnd('\0') == "HAG")
        { body = VlrBuilder.BuildExtraBytesVlr(); hagFound = true; }
        W16(vh, 20, (ushort)body.Length); vlrs[i] = (vh, body);
    }
    if (!lookupFound || !hagFound) throw new InvalidDataException("Expected v1.6.0 lookup and single HAG descriptor.");
    uint offset = checked((uint)(header.Length + vlrs.Sum(v => 54 + v.Body.Length)));
    W32(header, 96, offset);
    using (var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4 << 20))
    {
        output.Write(header);
        foreach (var v in vlrs) { output.Write(v.Header); output.Write(v.Body); }
        input.Position = info.OffsetToPointData;
        input.CopyTo(output, 4 << 20);
    }
    input.Position = info.OffsetToPointData;
    byte[] before = SHA256.HashData(input);
    using var reread = File.OpenRead(outputPath); reread.Position = offset;
    byte[] after = SHA256.HashData(reread);
    Check(before.SequenceEqual(after), "All point bytes preserved by metadata repair");
    var repaired = LasRawReader.ReadHeader(outputPath);
    Check(repaired.PointCount == info.PointCount && repaired.PointDataEnd == repaired.FileLength, "Repaired count and length");
    Console.WriteLine($"PASS: {repaired.PointCount:N0} points; point data SHA256 unchanged: {Convert.ToHexString(after)}");
    Console.WriteLine("Repaired LAS: " + Path.GetFullPath(outputPath));
}

static async Task VerifyPdalNoise(string fixtureDirectory)
{
    string input = Path.Combine(fixtureDirectory, "classified-pf7.las");
    string radiusOutput = Path.Combine(fixtureDirectory, "noise-radius-pf7.las");
    string statisticalOutput = Path.Combine(fixtureDirectory, "noise-statistical-pf7.las");
    await PdalService.ClassifyNoiseAsync(input, radiusOutput,
        new NoiseClassificationOptions(NoiseDetectionMethod.Radius, 8, 2.0, 1.1, 2), null, CancellationToken.None);
    await PdalService.ClassifyNoiseAsync(input, statisticalOutput,
        new NoiseClassificationOptions(NoiseDetectionMethod.Statistical, 2, 0.5, 1.0, 2), null, CancellationToken.None);

    var radiusHeader = LasRawReader.ReadHeader(radiusOutput);
    Check(radiusHeader.VersionMinor == 4 && radiusHeader.PointFormat == 7 && radiusHeader.PointCount == 4, "PDAL radius output structure");
    ulong noiseCount = 0;
    LasRawReader.ScanRecords(radiusOutput, radiusHeader, (buffer, offset, point, index) =>
    {
        if (LasPointRecord.Classification(buffer, offset, radiusHeader.PointFormat) == 7) noiseCount++;
        Check(BitConverter.ToDouble(buffer, offset + radiusHeader.PointRecordLength - 8) == new[] { 0.1, 0.5, 1.5, 2.5 }[(int)index], "PDAL radius preserves HAG");
        Check(point.X == 10 + (int)index && point.Y == 20 && point.Z == 30, "PDAL radius preserves XYZ");
    }, null, 0, 100, "PDAL radius verify", CancellationToken.None);
    Check(noiseCount == 2, "PDAL radius marks isolated endpoints with class 7");

    string existingNoiseInput = Path.Combine(fixtureDirectory, "existing-noise-pf7.las");
    string existingNoiseOutput = Path.Combine(fixtureDirectory, "existing-noise-result-pf7.las");
    File.Copy(input, existingNoiseInput, true);
    var existingHeader = LasRawReader.ReadHeader(existingNoiseInput);
    using (var stream = new FileStream(existingNoiseInput, FileMode.Open, FileAccess.Write, FileShare.None))
    {
        stream.Position = existingHeader.OffsetToPointData + 3L * existingHeader.PointRecordLength + 16;
        stream.WriteByte(7);
    }
    await PdalService.ClassifyNoiseAsync(existingNoiseInput, existingNoiseOutput,
        new NoiseClassificationOptions(NoiseDetectionMethod.Radius, 8, 2.0, 1.1, 2), null, CancellationToken.None);
    var existingOutputHeader = LasRawReader.ReadHeader(existingNoiseOutput);
    var existingClasses = new List<byte>();
    LasRawReader.ScanRecords(existingNoiseOutput, existingOutputHeader, (b, o, p, i) =>
        existingClasses.Add(LasPointRecord.Classification(b, o, existingOutputHeader.PointFormat)),
        null, 0, 100, "existing noise verify", CancellationToken.None);
    Check(existingClasses.SequenceEqual(new byte[] { 7, 223, 7, 7 }), "Existing noise must not contribute to radius neighbors");
    VerifyHagOutput(existingNoiseOutput, Path.Combine(fixtureDirectory, "noise-then-hag.las"), ClassificationExportFormat.Las14Extended, 3);

    string allNoiseInput = Path.Combine(fixtureDirectory, "all-noise-Las14Extended.las");
    string allNoiseOutput = Path.Combine(fixtureDirectory, "all-noise-pdal.las");
    await PdalService.ClassifyNoiseAsync(allNoiseInput, allNoiseOutput,
        new NoiseClassificationOptions(NoiseDetectionMethod.Radius, 8, 2.0, 1.1, 2), null, CancellationToken.None);
    Check(File.ReadAllBytes(allNoiseInput).SequenceEqual(File.ReadAllBytes(allNoiseOutput)), "All-noise Noise result is an exact copy");
    string allNoiseBuilding = Path.Combine(fixtureDirectory, "all-noise-building.las");
    string allNoiseHag = Path.Combine(fixtureDirectory, "all-noise-result-Las14Extended.las");
    ulong allNoiseBuildingCount = await PdalService.ClassifyBuildingsAsync(allNoiseInput, allNoiseHag, allNoiseBuilding,
        new BuildingClassificationOptions(2, 4, 0.9, 1.5, 4), false, null, CancellationToken.None);
    Check(allNoiseBuildingCount == 0 && File.ReadAllBytes(allNoiseInput).SequenceEqual(File.ReadAllBytes(allNoiseBuilding)),
        "All-noise Building result is an exact copy");

    var statisticalHeader = LasRawReader.ReadHeader(statisticalOutput);
    Check(statisticalHeader.VersionMinor == 4 && statisticalHeader.PointFormat == 7 && statisticalHeader.PointCount == 4, "PDAL statistical output structure");
    LasRawReader.ScanRecords(statisticalOutput, statisticalHeader, (buffer, offset, point, index) =>
    {
        byte code = LasPointRecord.Classification(buffer, offset, statisticalHeader.PointFormat);
        Check(code is 7 or >= 222 and <= 225, "PDAL statistical class code");
    }, null, 0, 100, "PDAL statistical verify", CancellationToken.None);
    Console.WriteLine("PASS: PDAL radius and statistical outlier pipelines classify noise as LAS class 7.");
}

static void VerifyHagNoise(string root)
{
    foreach (var format in new[] { ClassificationExportFormat.Las14Extended, ClassificationExportFormat.Las12Legacy })
    {
        string input = Path.Combine(root, $"hag-noise-{format}.las");
        File.Copy(Path.Combine(root, "source-pf7.las"), input, true);
        var header = LasRawReader.ReadHeader(input);
        using (var stream = new FileStream(input, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            stream.Position = 187;
            stream.Write(BitConverter.GetBytes(-100.0));
            stream.Position = header.OffsetToPointData;
            stream.Write(BitConverter.GetBytes(-100000));
            stream.Position = header.OffsetToPointData + 8;
            byte[] negativeZ = BitConverter.GetBytes(-10000);
            stream.Write(negativeZ);
            stream.Position = header.OffsetToPointData + 16;
            stream.WriteByte(7);
        }
        VerifyHagOutput(input, Path.Combine(root, $"hag-noise-result-{format}.las"), format, 1);
        string allNoise = Path.Combine(root, $"all-noise-{format}.las");
        File.Copy(input, allNoise, true);
        using (var stream = new FileStream(allNoise, FileMode.Open, FileAccess.Write, FileShare.None))
            for (int i = 0; i < 4; i++)
            {
                stream.Position = header.OffsetToPointData + (long)i * header.PointRecordLength + 16;
                stream.WriteByte(7);
            }
        VerifyHagOutput(allNoise, Path.Combine(root, $"all-noise-result-{format}.las"), format, 4);
    }
    Console.WriteLine("PASS: HAG excludes existing noise from ground calculations and preserves class 7 in LAS 1.2/1.4.");
}

static void VerifyHagOutput(string input, string output, ClassificationExportFormat format, int expectedNoise)
{
    var options = new HagOptions(input, 100, 0.1, 0.3, 1, 1,
        LasReadVersionPreference.Auto, LasWriteVersionPreference.SameAsSource);
    var result = HagEngineClassify.Process(options, new double[] { 0.3, 1, 2 }, output, format);
    Check(result.SourcePointCount == 4 && result.Classes.Sum(c => (long)c.PointCount) == 4 - expectedNoise, "HAG excludes noise from counts");
    var header = LasRawReader.ReadHeader(output);
    int noiseCount = 0;
    LasRawReader.ScanRecords(output, header, (b, o, p, i) =>
    {
        byte code = LasPointRecord.Classification(b, o, header.PointFormat);
        double hag = BitConverter.ToDouble(b, o + header.PointRecordLength - 8);
        if (code == 7) { noiseCount++; Check(double.IsNaN(hag), "Noise HAG must be no-data"); }
        else Check(Math.Abs(hag) < 1e-8, "Noise must not change ground height");
    }, null, 0, 100, "HAG noise verify", CancellationToken.None);
    Check(noiseCount == expectedNoise, "HAG preserves all noise classes");
    Check(expectedNoise != 4 || double.IsNaN(result.MeanHag), "All-noise HAG statistics must be no-data");
}

static async Task VerifyPdalBuilding(string fixtureDirectory)
{
    string source = Path.Combine(fixtureDirectory, "classified-pf7.las");
    string roofInput = Path.Combine(fixtureDirectory, "building-roof-pf7.las");
    string output = Path.Combine(fixtureDirectory, "building-classified-pf7.las");
    File.Copy(source, roofInput, true);

    var sourceHeader = LasRawReader.ReadHeader(roofInput);
    int[] x = { 0, 250, 0, 250 };
    int[] y = { 0, 0, 250, 250 };
    int[] z = { 0, 0, 0, 0 };
    byte[] hagBytes = new byte[sizeof(double)];
    WD(hagBytes, 0, 2.5);
    using (var stream = new FileStream(roofInput, FileMode.Open, FileAccess.Write, FileShare.None))
    {
        for (int point = 0; point < x.Length; point++)
        {
            long pointOffset = sourceHeader.OffsetToPointData + (long)point * sourceHeader.PointRecordLength;
            byte[] xyz = new byte[12];
            W32(xyz, 0, (uint)x[point]);
            W32(xyz, 4, (uint)y[point]);
            W32(xyz, 8, (uint)z[point]);
            stream.Position = pointOffset;
            stream.Write(xyz);
            stream.Position = pointOffset + sourceHeader.PointRecordLength - sizeof(double);
            stream.Write(hagBytes);
        }
    }

    ulong buildingCount = await PdalService.ClassifyBuildingsAsync(roofInput, roofInput, output,
        new BuildingClassificationOptions(2.0, 4, 0.9, 1.5, 4),
        preserveExistingClasses: false, null, CancellationToken.None);
    Check(buildingCount == 4, "PDAL planarity/cluster classifier detects all synthetic roof points");

    var outputHeader = LasRawReader.ReadHeader(output);
    Check(outputHeader.PointCount == sourceHeader.PointCount && outputHeader.PointFormat == sourceHeader.PointFormat &&
        outputHeader.PointRecordLength == sourceHeader.PointRecordLength && outputHeader.FileLength == sourceHeader.FileLength,
        "Building classifier preserves the source LAS profile");
    LasRawReader.ScanRecords(output, outputHeader, (buffer, offset, point, index) =>
    {
        Check(LasPointRecord.Classification(buffer, offset, outputHeader.PointFormat) == 6, "PDAL building class code");
        Check(BitConverter.ToDouble(buffer, offset + outputHeader.PointRecordLength - sizeof(double)) == 2.5,
            "PDAL building classifier preserves HAG");
        Check((buffer[offset + 15] & 0xC7) == 0xC7, "PDAL building classifier preserves point flags");
    }, null, 0, 100, "building verify", CancellationToken.None);

    string protectedInput = Path.Combine(fixtureDirectory, "building-protected-source-pf7.las");
    string protectedOutput = Path.Combine(fixtureDirectory, "building-protected-output-pf7.las");
    File.Copy(roofInput, protectedInput, true);
    using (var stream = new FileStream(protectedInput, FileMode.Open, FileAccess.Write, FileShare.None))
    {
        byte[] existingClasses = { 1, 2, 7, 1 };
        for (int point = 0; point < existingClasses.Length; point++)
        {
            stream.Position = sourceHeader.OffsetToPointData + (long)point * sourceHeader.PointRecordLength + 16;
            stream.WriteByte(existingClasses[point]);
        }
    }
    ulong unclassifiedBuildingCount = await PdalService.ClassifyBuildingsAsync(
        protectedInput, protectedInput, protectedOutput,
        new BuildingClassificationOptions(2.0, 4, 0.9, 1.5, 4),
        preserveExistingClasses: true, null, CancellationToken.None);
    Check(unclassifiedBuildingCount == 0, "Noise exclusion prevents a four-point cluster from forming");
    var protectedHeader = LasRawReader.ReadHeader(protectedOutput);
    var protectedClasses = new List<byte>();
    LasRawReader.ScanRecords(protectedOutput, protectedHeader, (buffer, offset, point, index) =>
        protectedClasses.Add(LasPointRecord.Classification(buffer, offset, protectedHeader.PointFormat)),
        null, 0, 100, "building protected verify", CancellationToken.None);
    Check(protectedClasses.SequenceEqual(new byte[] { 1, 2, 7, 1 }), "Noise does not contribute to building geometry");
    Console.WriteLine("PASS: PDAL planarity/cluster building pipeline assigns LAS class 6 and preserves HAG/source format.");
}

static void Check(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
static void W16(byte[] b, int o, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o, 2), v);
static void W32(byte[] b, int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o, 4), v);
static void W64(byte[] b, int o, ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(o, 8), v);
static void WD(byte[] b, int o, double v) => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(o, 8), BitConverter.DoubleToInt64Bits(v));
