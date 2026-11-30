using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace BricsCadHag;

internal enum NoiseDetectionMethod
{
    Statistical,
    Radius
}

internal sealed record NoiseClassificationOptions(
    NoiseDetectionMethod Method,
    int MeanK,
    double Multiplier,
    double Radius,
    int MinimumNeighbors);

internal sealed record BuildingClassificationOptions(
    double MinimumHeight,
    int Neighbors,
    double MinimumPlanarity,
    double ClusterTolerance,
    int MinimumClusterPoints);

internal static class PdalService
{
    private const string RuntimeArchiveName = "PDAL-runtime-2.10.2.zip";
    private const string RuntimeReleaseUrl = "https://github.com/yalcinsahin53/VeriTabaniYonetimi/releases/tag/pdal-runtime-v2.10.2";
    private static readonly SemaphoreSlim RuntimeGate = new(1, 1);
    private static readonly SemaphoreSlim PdalRunGate = new(1, 1);

    private static string GetUserRuntimeDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ZumiMuhendislik", "BricsCADHAG", "PDAL-2.10.2");

    public static string PluginDirectory
    {
        get
        {
            var location = Assembly.GetExecutingAssembly().Location;
            if (!string.IsNullOrWhiteSpace(location))
            {
                var dir = Path.GetDirectoryName(location);
                if (!string.IsNullOrWhiteSpace(dir))
                    return dir;
            }
            return AppContext.BaseDirectory;
        }
    }

    public static string FindPdalExe()
    {
        string? configured = Environment.GetEnvironmentVariable("HAGTOOLS_PDAL_EXE");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;

        var pluginDir = PluginDirectory;
        string userRuntime = GetUserRuntimeDirectory();
        string[] candidates =
        {
            Path.Combine(userRuntime, "Library", "bin", "pdal.exe"),
            Path.Combine(pluginDir, "Runtime", "PDAL", "Library", "bin", "pdal.exe"),
            Path.Combine(pluginDir, "Runtime", "PDAL", "pdal.exe"),
            Path.Combine(pluginDir, "pdal.exe")
        };

        foreach (var p in candidates)
            if (File.Exists(p)) return p;

        throw new FileNotFoundException(
            "Paket içindeki portable PDAL bulunamadı.\n\n" +
            $"Eklenti klasörü: {pluginDir}\n" +
            "Aranan yollar:\n- " + string.Join("\n- ", candidates)
        );
    }

    public static void ValidateInput(string inputPath)
    {
        var header = LasRawReader.ReadHeader(inputPath);
        if (header.IsCompressed || !Path.GetExtension(inputPath).Equals(".las", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("PDAL sınıflandırması sıkıştırılmamış .LAS dosyası kabul eder.");
        if (header.PointFormat is 4 or 5 or 9 or 10)
            throw new NotSupportedException($"PDAL filtreleri waveform içeren Point Format {header.PointFormat} dosyalarını desteklemez.");
    }

    public static async Task ClassifyNoiseAsync(
        string inputPath,
        string outputPath,
        NoiseClassificationOptions options,
        IProgress<HagProgress>? progress,
        CancellationToken cancellationToken)
    {
        string source = Path.GetFullPath(inputPath);
        string output = Path.GetFullPath(outputPath);
        if (StringComparer.OrdinalIgnoreCase.Equals(source, output))
            throw new InvalidOperationException("Noise çıktısı kaynak dosyanın üzerine yazamaz.");

        var header = LasRawReader.ReadHeader(source);
        ValidateInput(source);
        if (options.Method == NoiseDetectionMethod.Statistical && options.MeanK < 2)
            throw new ArgumentOutOfRangeException(nameof(options.MeanK), "SOR için komşu sayısı en az 2 olmalıdır.");
        if (options.Method == NoiseDetectionMethod.Radius && (options.Radius <= 0 || options.MinimumNeighbors < 1))
            throw new ArgumentOutOfRangeException(nameof(options), "Radius yöntemi pozitif yarıçap ve en az bir komşu gerektirir.");
        ulong eligibleCount = CountNonNoise(source, header, cancellationToken);
        if (eligibleCount == 0)
        {
            File.Copy(source, output, true);
            return;
        }

        var reader = new Dictionary<string, object?>
        {
            ["type"] = "readers.las",
            ["filename"] = source,
            ["use_eb_vlr"] = true
        };
        var outlier = new Dictionary<string, object?>
        {
            ["type"] = "filters.outlier",
            ["method"] = options.Method == NoiseDetectionMethod.Statistical ? "statistical" : "radius",
            ["class"] = 7
        };
        if (options.Method == NoiseDetectionMethod.Statistical)
        {
            outlier["mean_k"] = options.MeanK;
            outlier["multiplier"] = options.Multiplier;
        }
        else
        {
            outlier["radius"] = options.Radius;
            outlier["min_k"] = options.MinimumNeighbors;
        }

        string? outputDirectory = Path.GetDirectoryName(output);
        if (!string.IsNullOrWhiteSpace(outputDirectory)) Directory.CreateDirectory(outputDirectory);
        string workingOutput = output + ".noise-working.las";
        string preservedOutput = output + ".noise-preserved.las";
        string pipelinePath = output + ".noise-pipeline.json";
        var writer = new Dictionary<string, object?>
        {
            ["type"] = "writers.las",
            ["filename"] = workingOutput,
            ["minor_version"] = header.VersionMinor,
            ["dataformat_id"] = header.PointFormat,
            ["forward"] = new[] { "header", "scale_x", "scale_y", "scale_z", "offset_x", "offset_y", "offset_z", "vlr" },
            ["extra_dims"] = "all",
            ["compression"] = false
        };

        if (!PdalRunGate.Wait(0))
            throw new InvalidOperationException("Başka bir PDAL sınıflandırması sürüyor. Aynı anda ikinci bir Noise/Building işlemi başlatmayın.");

        try
        {
            string methodDescription = options.Method == NoiseDetectionMethod.Statistical
                ? $"SOR (mean K={options.MeanK}, σ={options.Multiplier:0.##})"
                : $"yarıçap (r={options.Radius:0.##} m, min komşu={options.MinimumNeighbors})";
            var excludeNoise = new Dictionary<string, object?>
            {
                ["type"] = "filters.expression",
                ["expression"] = "Classification != 7"
            };
            await RunPipelineAsync(new object[] { reader, excludeNoise, outlier, writer }, pipelinePath,
                progress, 88,
                $"PDAL {methodDescription} ile {header.PointCount:N0} nokta inceliyor; büyük dosyalarda zaman alabilir. İptal için düğmeye basın.",
                cancellationToken);

            var result = LasRawReader.ReadHeader(workingOutput);
            if (result.PointCount != eligibleCount || result.VersionMinor != header.VersionMinor ||
                result.PointFormat != header.PointFormat || result.PointRecordLength != header.PointRecordLength)
                throw new InvalidOperationException("PDAL noise çıktısı kaynak point count/format/record length değerlerini korumadı.");

            progress?.Report(new HagProgress(94, "Kaynak LAS başlığı ve tüm metadata korunarak class 7 uygulanıyor..."));
            await CopyWithClassificationsAsync(source, workingOutput, preservedOutput, header, result, 7,
                preserveExistingClasses: false, cancellationToken);

            var preservedHeader = LasRawReader.ReadHeader(preservedOutput);
            if (preservedHeader.PointCount != header.PointCount || preservedHeader.VersionMinor != header.VersionMinor ||
                preservedHeader.PointFormat != header.PointFormat || preservedHeader.PointRecordLength != header.PointRecordLength ||
                preservedHeader.FileLength != header.FileLength)
                throw new InvalidOperationException("Noise çıktısı kaynak LAS yapısını tam olarak korumadı.");

            File.Move(preservedOutput, output, true);
        }
        finally
        {
            try
            {
                if (File.Exists(workingOutput)) File.Delete(workingOutput);
                if (File.Exists(preservedOutput)) File.Delete(preservedOutput);
                if (File.Exists(pipelinePath)) File.Delete(pipelinePath);
            }
            finally
            {
                PdalRunGate.Release();
            }
        }
    }

    public static async Task<ulong> ClassifyBuildingsAsync(
        string inputPath,
        string hagPath,
        string outputPath,
        BuildingClassificationOptions options,
        bool preserveExistingClasses,
        IProgress<HagProgress>? progress,
        CancellationToken cancellationToken)
    {
        string source = Path.GetFullPath(inputPath);
        string hagSource = Path.GetFullPath(hagPath);
        string output = Path.GetFullPath(outputPath);
        if (StringComparer.OrdinalIgnoreCase.Equals(source, output))
            throw new InvalidOperationException("Building çıktısı kaynak dosyanın üzerine yazamaz.");

        var sourceHeader = LasRawReader.ReadHeader(source);
        ValidateInput(source);
        var hagHeader = LasRawReader.ReadHeader(hagSource);
        ValidateInput(hagSource);
        if (hagHeader.PointCount != sourceHeader.PointCount)
            throw new InvalidDataException("HAG stage point count does not match Building source.");
        if (options.MinimumHeight < 0 || !double.IsFinite(options.MinimumHeight) ||
            options.Neighbors < 3 || options.MinimumPlanarity is < 0 or > 1 ||
            options.ClusterTolerance <= 0 || !double.IsFinite(options.ClusterTolerance) ||
            options.MinimumClusterPoints < 2)
            throw new ArgumentOutOfRangeException(nameof(options), "Building geometri ayarları geçersiz.");
        ulong eligibleCount = CountNonNoise(source, sourceHeader, cancellationToken);
        if (eligibleCount != CountNonNoise(hagSource, hagHeader, cancellationToken))
            throw new InvalidDataException("HAG stage ve kaynak Noise sınıfları uyuşmuyor.");
        if (eligibleCount == 0)
        {
            File.Copy(source, output, true);
            return 0;
        }

        string? outputDirectory = Path.GetDirectoryName(output);
        if (!string.IsNullOrWhiteSpace(outputDirectory)) Directory.CreateDirectory(outputDirectory);
        string workingOutput = output + ".building-working.las";
        string preservedOutput = output + ".building-preserved.las";
        string pipelinePath = output + ".building-pipeline.json";
        string minimumHeight = options.MinimumHeight.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        string minimumPlanarity = options.MinimumPlanarity.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        var pipeline = new object[]
        {
            new Dictionary<string, object?>
            {
                ["type"] = "readers.las",
                ["filename"] = hagSource,
                ["use_eb_vlr"] = true
            },
            new Dictionary<string, object?>
            {
                ["type"] = "filters.expression",
                ["expression"] = "Classification != 7"
            },
            new Dictionary<string, object?>
            {
                ["type"] = "filters.cluster",
                ["tolerance"] = options.ClusterTolerance,
                ["min_points"] = options.MinimumClusterPoints,
                ["is3d"] = true
            },
            new Dictionary<string, object?>
            {
                ["type"] = "filters.covariancefeatures",
                ["knn"] = options.Neighbors,
                ["feature_set"] = "planarity"
            },
            new Dictionary<string, object?>
            {
                ["type"] = "filters.assign",
                ["value"] = new[]
                {
                    $"Classification = 6 WHERE HAG >= {minimumHeight} && Planarity >= {minimumPlanarity} && ClusterID > 0 && Classification != 2 && Classification != 7"
                }
            },
            new Dictionary<string, object?>
            {
                ["type"] = "writers.las",
                ["filename"] = workingOutput,
                ["minor_version"] = hagHeader.VersionMinor,
                ["dataformat_id"] = hagHeader.PointFormat,
                ["forward"] = new[] { "header", "scale_x", "scale_y", "scale_z", "offset_x", "offset_y", "offset_z", "vlr" },
                ["extra_dims"] = "all",
                ["compression"] = false
            }
        };

        if (!PdalRunGate.Wait(0))
            throw new InvalidOperationException("Başka bir PDAL sınıflandırması sürüyor. Aynı anda ikinci bir Noise/Building işlemi başlatmayın.");

        try
        {
            await RunPipelineAsync(pipeline, pipelinePath, progress, 88,
                $"PDAL bina adaylarını HAG, düzlemsellik ve {options.MinimumClusterPoints:N0} noktalı kümelerle inceliyor ({sourceHeader.PointCount:N0} nokta).",
                cancellationToken);

            var result = LasRawReader.ReadHeader(workingOutput);
            if (result.PointCount != eligibleCount || result.VersionMinor != hagHeader.VersionMinor ||
                result.PointFormat != hagHeader.PointFormat)
                throw new InvalidOperationException("PDAL Building output did not preserve the HAG-stage point count/version/format.");

            progress?.Report(new HagProgress(94, "Bina adayları LAS class 6 olarak işaretleniyor; kaynak metadata korunuyor..."));
            ulong buildingCount = await CopyWithClassificationsAsync(source, workingOutput, preservedOutput,
                sourceHeader, result, 6, preserveExistingClasses, cancellationToken);

            var preservedHeader = LasRawReader.ReadHeader(preservedOutput);
            if (preservedHeader.PointCount != sourceHeader.PointCount || preservedHeader.VersionMinor != sourceHeader.VersionMinor ||
                preservedHeader.PointFormat != sourceHeader.PointFormat || preservedHeader.PointRecordLength != sourceHeader.PointRecordLength ||
                preservedHeader.FileLength != sourceHeader.FileLength)
                throw new InvalidOperationException("Building çıktısı kaynak LAS yapısını tam olarak korumadı.");

            File.Move(preservedOutput, output, true);
            return buildingCount;
        }
        finally
        {
            try
            {
                if (File.Exists(workingOutput)) File.Delete(workingOutput);
                if (File.Exists(preservedOutput)) File.Delete(preservedOutput);
                if (File.Exists(pipelinePath)) File.Delete(pipelinePath);
            }
            finally
            {
                PdalRunGate.Release();
            }
        }
    }

    private static async Task<ulong> CopyWithClassificationsAsync(
        string sourcePath,
        string classifiedPath,
        string outputPath,
        LasHeaderInfo sourceHeader,
        LasHeaderInfo classifiedHeader,
        byte targetClass,
        bool preserveExistingClasses,
        CancellationToken cancellationToken)
    {
        const int targetBlockBytes = 8 * 1024 * 1024;
        int sourceRecordLength = sourceHeader.PointRecordLength;
        int classifiedRecordLength = classifiedHeader.PointRecordLength;
        int recordsPerBlock = Math.Max(1, targetBlockBytes / Math.Max(sourceRecordLength, classifiedRecordLength));
        byte[] sourceBlock = new byte[checked(recordsPerBlock * sourceRecordLength)];
        byte[] classifiedBlock = new byte[checked(recordsPerBlock * classifiedRecordLength)];
        byte[] copyBuffer = new byte[4 << 20];
        int classOffset = sourceHeader.PointFormat <= 5 ? 15 : 16;
        ulong newlyClassified = 0;

        await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            4 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var classified = new FileStream(classifiedPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            4 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None,
            4 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);

        long headerBytesRemaining = sourceHeader.OffsetToPointData;
        while (headerBytesRemaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int bytesToCopy = (int)Math.Min(copyBuffer.Length, headerBytesRemaining);
            await source.ReadExactlyAsync(copyBuffer.AsMemory(0, bytesToCopy), cancellationToken);
            await output.WriteAsync(copyBuffer.AsMemory(0, bytesToCopy), cancellationToken);
            headerBytesRemaining -= bytesToCopy;
        }

        classified.Position = classifiedHeader.OffsetToPointData;
        ulong index = 0;
        while (index < sourceHeader.PointCount)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int records = (int)Math.Min((ulong)recordsPerBlock, sourceHeader.PointCount - index);
            int sourceBytes = checked(records * sourceRecordLength);
            await source.ReadExactlyAsync(sourceBlock.AsMemory(0, sourceBytes), cancellationToken);
            int eligibleRecords = 0;
            for (int record = 0; record < records; record++)
                if (LasPointRecord.Classification(sourceBlock, record * sourceRecordLength, sourceHeader.PointFormat) != 7)
                    eligibleRecords++;
            int classifiedBytes = checked(eligibleRecords * classifiedRecordLength);
            await classified.ReadExactlyAsync(classifiedBlock.AsMemory(0, classifiedBytes), cancellationToken);

            int eligibleIndex = 0;
            for (int record = 0; record < records; record++)
            {
                int sourceOffset = record * sourceRecordLength;
                byte existingClass = LasPointRecord.Classification(sourceBlock, sourceOffset, sourceHeader.PointFormat);
                if (existingClass == 7) continue;
                int classifiedOffset = eligibleIndex++ * classifiedRecordLength;
                if (!sourceBlock.AsSpan(sourceOffset, 12).SequenceEqual(classifiedBlock.AsSpan(classifiedOffset, 12)))
                    throw new InvalidDataException("PDAL çıktı nokta sırası veya koordinatları kaynakla uyuşmuyor.");
                if (LasPointRecord.Classification(classifiedBlock, classifiedOffset, classifiedHeader.PointFormat) != targetClass)
                    continue;

                if (targetClass == 6 &&
                    preserveExistingClasses && existingClass is not (0 or 1))
                    continue;
                if (existingClass != targetClass) newlyClassified++;
                if (sourceHeader.PointFormat <= 5)
                    sourceBlock[sourceOffset + classOffset] = (byte)((sourceBlock[sourceOffset + classOffset] & 0xE0) | targetClass);
                else
                    sourceBlock[sourceOffset + classOffset] = targetClass;
            }

            await output.WriteAsync(sourceBlock.AsMemory(0, sourceBytes), cancellationToken);
            index += (uint)records;
        }

        int bytesRead;
        while ((bytesRead = await source.ReadAsync(copyBuffer, cancellationToken)) > 0)
            await output.WriteAsync(copyBuffer.AsMemory(0, bytesRead), cancellationToken);

        return newlyClassified;
    }

    private static ulong CountNonNoise(string path, LasHeaderInfo header, CancellationToken cancellationToken)
    {
        ulong count = 0;
        LasRawReader.ScanRecords(path, header, (buffer, offset, point, index) =>
        {
            if (LasPointRecord.Classification(buffer, offset, header.PointFormat) != 7) count++;
        }, null, 0, 0, "Noise dışındaki noktalar sayılıyor", cancellationToken);
        return count;
    }

    public static async Task<string> VersionAsync(CancellationToken ct)
    {
        var result = await RunAsync(new[] { "--version" }, null, ct);
        if (result.ExitCode != 0)
            throw new InvalidOperationException("Portable PDAL çalıştırılamadı.\n" + result.StdErr);
        return result.StdOut.Trim();
    }

    public static async Task RunPipelineAsync(
        object pipeline,
        string pipelinePath,
        IProgress<HagProgress>? progress,
        int progressPercent,
        string message,
        CancellationToken ct,
        string? metadataPath = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(pipelinePath)!);
        var json = JsonSerializer.Serialize(pipeline, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(pipelinePath, json, new UTF8Encoding(false), ct);

        progress?.Report(new HagProgress(progressPercent, message));

        var args = new List<string> { "pipeline", pipelinePath };
        if (!string.IsNullOrWhiteSpace(metadataPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(metadataPath)!);
            if (File.Exists(metadataPath)) File.Delete(metadataPath);
            args.Add("--metadata");
            args.Add(metadataPath);
        }

        var result = await RunAsync(args, null, ct);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"PDAL pipeline başarısız. ExitCode={result.ExitCode}\n\n" +
                result.StdErr + "\n" + result.StdOut
            );
        }
    }

    private static async Task<ProcessResult> RunAsync(
        IReadOnlyList<string> args,
        string? workingDirectory,
        CancellationToken ct)
    {
        await EnsureRuntimeReadyAsync(ct);
        string exe = FindPdalExe();
        string exeDir = Path.GetDirectoryName(exe)!;

        string prefix;
        if (exeDir.EndsWith(Path.Combine("Library", "bin"), StringComparison.OrdinalIgnoreCase))
        {
            var libraryDir = Directory.GetParent(exeDir)
                ?? throw new InvalidOperationException("PDAL Library klasörü çözümlenemedi.");
            prefix = libraryDir.Parent?.FullName
                ?? throw new InvalidOperationException("PDAL prefix klasörü çözümlenemedi.");
        }
        else
        {
            prefix = exeDir;
        }

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory ?? exeDir
        };

        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        var bin = Path.Combine(prefix, "Library", "bin");
        var usrBin = Path.Combine(prefix, "Library", "usr", "bin");
        var scripts = Path.Combine(prefix, "Scripts");
        psi.Environment["PATH"] = string.Join(';', new[]
        {
            bin, usrBin, scripts, prefix,
            Environment.GetEnvironmentVariable("PATH") ?? ""
        });
        psi.Environment["GDAL_DATA"] = Path.Combine(prefix, "Library", "share", "gdal");
        psi.Environment["PROJ_DATA"] = Path.Combine(prefix, "Library", "share", "proj");
        psi.Environment["PROJ_LIB"] = Path.Combine(prefix, "Library", "share", "proj");
        psi.Environment["CONDA_PREFIX"] = prefix;

        using var process = new Process { StartInfo = psi };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        process.OutputDataReceived += (_, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };

        if (!process.Start())
            throw new InvalidOperationException("PDAL işlemi başlatılamadı.");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    private static async Task EnsureRuntimeReadyAsync(CancellationToken ct)
    {
        string? configured = Environment.GetEnvironmentVariable("HAGTOOLS_PDAL_EXE");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return;

        string userRuntime = GetUserRuntimeDirectory();
        string pdalExe = Path.Combine(userRuntime, "Library", "bin", "pdal.exe");
        string readyMarker = Path.Combine(userRuntime, ".conda-unpacked");
        if (File.Exists(readyMarker) && File.Exists(pdalExe)) return;

        await RuntimeGate.WaitAsync(ct);
        try
        {
            if (File.Exists(readyMarker) && File.Exists(pdalExe)) return;
            string downloadDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ZumiMuhendislik", "BricsCADHAG");
            string downloadsDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            string? configuredArchive = Environment.GetEnvironmentVariable("HAGTOOLS_PDAL_RUNTIME_ARCHIVE");
            string? archive = new[]
            {
                configuredArchive,
                Path.Combine(downloadDirectory, RuntimeArchiveName),
                Path.Combine(downloadsDirectory, RuntimeArchiveName),
                Path.Combine(PluginDirectory, "Runtime", RuntimeArchiveName)
            }.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
            if (archive == null)
                throw new FileNotFoundException(
                    "Portable PDAL runtime bulunamadı. PDAL-runtime-2.10.2.zip dosyasını bir kez indirip " +
                    $"'{Path.Combine(downloadDirectory, RuntimeArchiveName)}' konumuna kaydedin veya " +
                    "HAGTOOLS_PDAL_RUNTIME_ARCHIVE ortam değişkenini ayarlayın. " + RuntimeReleaseUrl,
                    Path.Combine(downloadDirectory, RuntimeArchiveName));

            string parent = Path.GetDirectoryName(userRuntime)!;
            Directory.CreateDirectory(parent);
            string staging = userRuntime + ".extract-" + Guid.NewGuid().ToString("N");
            try
            {
                ZipFile.ExtractToDirectory(archive, staging);
                string stagedUnpacker = Path.Combine(staging, "Scripts", "conda-unpack.exe");
                if (!File.Exists(stagedUnpacker))
                    throw new FileNotFoundException("PDAL runtime içinde conda-unpack bulunamadı.", stagedUnpacker);
                if (Directory.Exists(userRuntime)) Directory.Delete(userRuntime, true);
                Directory.Move(staging, userRuntime);

                await RunCondaUnpackAsync(userRuntime, ct);
                if (!File.Exists(pdalExe)) throw new FileNotFoundException("PDAL runtime çıkarıldı ancak pdal.exe bulunamadı.", pdalExe);
                await File.WriteAllTextAsync(readyMarker, "2.10.2", ct);
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }
        finally
        {
            RuntimeGate.Release();
        }
    }

    private static async Task RunCondaUnpackAsync(string runtimeRoot, CancellationToken ct)
    {
        string unpacker = Path.Combine(runtimeRoot, "Scripts", "conda-unpack.exe");
        var psi = new ProcessStartInfo
        {
            FileName = unpacker,
            WorkingDirectory = runtimeRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        AddRuntimeEnvironment(psi, runtimeRoot);
        using var process = new Process { StartInfo = psi };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };
        if (!process.Start()) throw new InvalidOperationException("PDAL runtime conda-unpack başlatılamadı.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            throw;
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException("PDAL runtime ilk kullanım hazırlığı başarısız oldu.\n" + stderr + stdout);
    }

    private static void AddRuntimeEnvironment(ProcessStartInfo psi, string runtimeRoot)
    {
        string bin = Path.Combine(runtimeRoot, "Library", "bin");
        string usrBin = Path.Combine(runtimeRoot, "Library", "usr", "bin");
        string scripts = Path.Combine(runtimeRoot, "Scripts");
        psi.Environment["PATH"] = string.Join(';', new[] { bin, usrBin, scripts, runtimeRoot, Environment.GetEnvironmentVariable("PATH") ?? "" });
        psi.Environment["CONDA_PREFIX"] = runtimeRoot;
        psi.Environment["GDAL_DATA"] = Path.Combine(runtimeRoot, "Library", "share", "gdal");
        psi.Environment["PROJ_DATA"] = Path.Combine(runtimeRoot, "Library", "share", "proj");
        psi.Environment["PROJ_LIB"] = Path.Combine(runtimeRoot, "Library", "share", "proj");
    }

    private sealed record ProcessResult(int ExitCode, string StdOut, string StdErr);
}
