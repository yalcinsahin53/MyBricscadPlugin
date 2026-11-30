using SharpProj;
using SharpProj.Proj;

namespace BricsCadCoPre360;

internal static class ProjCrsEngine
{
    private static readonly int[] CommonTurkeyProjectedEpsg =
    {
        5253, 5254, 5255, 5256, 5257, 5258, 5259,
        32635, 32636, 32637, 32638
    };

    public static ProjectCrsInfo? DetectProjectCrs(string autoSolveFolder, IReadOnlyList<CameraStation> stations)
        => DetectProjectCrs(autoSolveFolder, autoSolveFolder, stations);

    public static ProjectCrsInfo? DetectProjectCrs(string selectedFolder, string autoSolveFolder, IReadOnlyList<CameraStation> stations)
    {
        // 1) E57 (legacy CoPre projects)
        var e57 = E57MetadataReader.FindProjectCrsWkt(selectedFolder, autoSolveFolder);
        if (e57 != null)
        {
            var r = ParseWktProjectCrs(e57.Value.File, e57.Value.Wkt, "E57", stations);
            if (r != null) return r;
        }

        // 2) LAS VLR (CoPre 2.x exports the projection WKT into Scanner*/Las files)
        var las = LasMetadataReader.FindProjectCrsWkt(selectedFolder, autoSolveFolder);
        if (las != null)
        {
            var r = ParseWktProjectCrs(las.Value.File, las.Value.Wkt, "LAS VLR", stations);
            if (r != null) return r;
        }

        // 3) Fallback: in CoPre 2.x the camera and project CRS share the same projection.
        var camera = CrsDetector.Detect(stations);
        if (camera != null)
            return new ProjectCrsInfo(camera.Epsg, camera.Name, $"EPSG:{camera.Epsg}", autoSolveFolder,
                "Kamera CRS'den türetildi (E57/LAS metadata bulunamadı)", camera.Confidence);

        return null;
    }

    private static ProjectCrsInfo? ParseWktProjectCrs(string file, string wkt, string sourceLabel, IReadOnlyList<CameraStation> stations)
    {
        try
        {
            using var ctx = NewContext();
            using var parsed = CoordinateReferenceSystem.CreateFromWellKnownText(wkt, ctx);
            if (parsed == null) return null;

            var direct = FindEpsgIdentifier(parsed);
            if (direct.HasValue)
            {
                using var epsgCrs = CoordinateReferenceSystem.CreateFromEpsg(direct.Value, ctx);
                return new ProjectCrsInfo(direct.Value, epsgCrs?.Name ?? parsed.Name ?? $"EPSG:{direct.Value}",
                    wkt, file, $"{sourceLabel} coordinateMetadata + doğrudan EPSG", "Yüksek");
            }

            var sample = stations.FirstOrDefault(s => s.Longitude is > -180 and < 180 && s.Latitude is > -90 and < 90);
            var exact = FindEquivalentEpsg(parsed, sample?.Longitude, sample?.Latitude, ctx);
            if (exact != null)
                return new ProjectCrsInfo(exact.Value.Code, exact.Value.Name, wkt, file,
                    $"{sourceLabel} WKT + PROJ eşdeğerlik", "Yüksek");

            var param = FindParameterEquivalentEpsg(parsed, stations, ctx);
            if (param != null)
                return new ProjectCrsInfo(param.Value.Code, param.Value.Name, wkt, file,
                    $"{sourceLabel} WKT + parametre/koordinat eşleşmesi ({param.Value.MeanDiff:0.######} m)",
                    param.Value.MeanDiff <= 0.001 ? "Yüksek" : "Orta");

            return new ProjectCrsInfo(null, parsed.Name ?? $"{sourceLabel} project CRS", wkt, file,
                $"{sourceLabel} coordinateMetadata (EPSG kodu çözümlenemedi)", "Orta");
        }
        catch { return null; }
    }

    public static IReadOnlyList<ProjectCrsInfo> GetSelectableTargets(ProjectCrsInfo detected)
    {
        var result = new List<ProjectCrsInfo>();
        void Add(ProjectCrsInfo p)
        {
            if (p.Epsg.HasValue && result.Any(x => x.Epsg == p.Epsg)) return;
            if (!p.Epsg.HasValue && result.Any(x => !x.Epsg.HasValue)) return;
            result.Add(p);
        }

        Add(detected);
        if (detected.Epsg.HasValue)
            Add(detected with { Epsg = null, Name = "Proje WKT (dosyadaki özgün tanım)", SourceKind = "Proje WKT doğrudan" });

        using var ctx = NewContext();
        foreach (var code in CommonTurkeyProjectedEpsg)
        {
            try
            {
                using var crs = CoordinateReferenceSystem.CreateFromEpsg(code, ctx);
                if (crs != null)
                    Add(new ProjectCrsInfo(code, crs.Name ?? $"EPSG:{code}", $"EPSG:{code}", detected.SourceFile,
                        "Kullanıcı seçimi", "Kullanıcı seçimi"));
            }
            catch { }
        }
        return result;
    }

    public static TargetCrsValidation ValidateTargetSelection(
        IReadOnlyList<CameraStation> stations, CrsCandidate cameraCrs,
        ProjectCrsInfo selectedTarget, ProjectCrsInfo originalE57Target)
    {
        var sample = Sample(stations, 20);
        var selected = TransformStations(sample, cameraCrs, selectedTarget);
        var rawE57 = originalE57Target.Epsg.HasValue
            ? originalE57Target with { Epsg = null, Name = "E57 WKT" }
            : originalE57Target;
        var reference = TransformStations(sample, cameraCrs, rawE57);

        double sum = 0, max = 0;
        for (int i = 0; i < selected.Count; i++)
        {
            double dx = selected[i].X - reference[i].X;
            double dy = selected[i].Y - reference[i].Y;
            double dz = selected[i].Z - reference[i].Z;
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            sum += d; max = Math.Max(max, d);
        }
        double mean = selected.Count == 0 ? 0 : sum / selected.Count;
        string q = mean <= 0.001 ? "Milimetre-altı / eşdeğer" : mean <= 0.01 ? "Santimetre-altı" : mean <= 0.05 ? "5 cm altı" : mean <= 1 ? "1 m altı" : "E57 ile farklı";
        TransformationCheck? rt = null;
        try { rt = ValidateTransform(sample, cameraCrs, selectedTarget); } catch { }
        var first = selected.Count > 0 ? selected[0] : null;
        return new TargetCrsValidation(rt, mean, max, selected.Count, q, first);
    }

    public static IReadOnlyList<ProjectCameraStation> TransformStations(IReadOnlyList<CameraStation> stations, CrsCandidate cameraCrs, ProjectCrsInfo projectCrs)
    {
        using var ctx = NewContext();
        using var srcRaw = CoordinateReferenceSystem.CreateFromEpsg(cameraCrs.Epsg, ctx)
            ?? throw new InvalidOperationException($"PROJ kaynak CRS'yi açamadı: EPSG:{cameraCrs.Epsg}");
        using var dstRaw = projectCrs.Epsg.HasValue
            ? CoordinateReferenceSystem.CreateFromEpsg(projectCrs.Epsg.Value, ctx)
            : CoordinateReferenceSystem.CreateFromWellKnownText(projectCrs.Definition, ctx);
        if (dstRaw == null) throw new InvalidOperationException("PROJ proje CRS'sini açamadı.");
        using var src = srcRaw.WithNormalizedAxis(ctx);
        using var dst = dstRaw.WithNormalizedAxis(ctx);
        using var transform = CoordinateTransform.Create(src, dst)
            ?? throw new InvalidOperationException("PROJ kaynak → proje CRS dönüşümünü oluşturamadı.");

        var output = new List<ProjectCameraStation>(stations.Count);
        foreach (var s in stations)
        {
            var source = SourcePoint(s, cameraCrs);
            var p = transform.Apply(new PPoint(source.X, source.Y, source.Z));
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.Z))
                throw new InvalidOperationException($"PROJ geçersiz koordinat üretti. İstasyon: {s.Id}");
            output.Add(new ProjectCameraStation(s, p.X, p.Y, p.Z));
        }
        return output;
    }

    public static TransformationCheck ValidateTransform(IReadOnlyList<CameraStation> stations, CrsCandidate cameraCrs, ProjectCrsInfo projectCrs)
    {
        var transformed = TransformStations(Sample(stations, 20), cameraCrs, projectCrs);
        if (transformed.Count == 0) return new TransformationCheck(0, 0, 0, "Doğrulama örneği yok");
        using var ctx = NewContext();
        using var srcRaw = CoordinateReferenceSystem.CreateFromEpsg(cameraCrs.Epsg, ctx)!;
        using var dstRaw = projectCrs.Epsg.HasValue ? CoordinateReferenceSystem.CreateFromEpsg(projectCrs.Epsg.Value, ctx)! : CoordinateReferenceSystem.CreateFromWellKnownText(projectCrs.Definition, ctx)!;
        using var src = srcRaw.WithNormalizedAxis(ctx);
        using var dst = dstRaw.WithNormalizedAxis(ctx);
        using var reverse = CoordinateTransform.Create(dst, src)!;
        double sum = 0, max = 0;
        for (int i = 0; i < transformed.Count; i++)
        {
            var q = reverse.Apply(new PPoint(transformed[i].X, transformed[i].Y, transformed[i].Z));
            var original = SourcePoint(transformed[i].Source, cameraCrs);
            double err = Math.Sqrt(Sq(q.X - original.X) + Sq(q.Y - original.Y) + Sq(q.Z - original.Z));
            sum += err; max = Math.Max(max, err);
        }
        double mean = sum / transformed.Count;
        string quality = mean <= 0.001 ? "Milimetre-altı" : mean <= 0.01 ? "Santimetre-altı" : mean <= 0.05 ? "5 cm altı" : "Kontrol gerekli";
        return new TransformationCheck(mean, max, transformed.Count, quality);
    }

    private static (int Code, string Name, double MeanDiff)? FindParameterEquivalentEpsg(CoordinateReferenceSystem parsed, IReadOnlyList<CameraStation> stations, ProjContext ctx)
    {
        var valid = stations.Where(s => s.Longitude is > -180 and < 180 && s.Latitude is > -90 and < 90).ToList();
        if (valid.Count == 0) return null;
        var s0 = valid[0];
        var filter = new CoordinateReferenceSystemFilter { Authority = "EPSG", AllowDeprecated = false, CelestialBodyName = "Earth",
            CoordinateArea = new CoordinateArea(s0.Longitude - 0.1, s0.Latitude - 0.1, s0.Longitude + 0.1, s0.Latitude + 0.1) };
        filter.Types.Add(ProjType.ProjectedCrs);
        var infos = ctx.GetCoordinateReferenceSystems(filter);
        using var geoRaw = CoordinateReferenceSystem.CreateFromEpsg(4979, ctx)!;
        using var geo = geoRaw.WithNormalizedAxis(ctx);
        using var parsedNorm = parsed.WithNormalizedAxis(ctx);
        using var toParsed = CoordinateTransform.Create(geo, parsedNorm);
        if (toParsed == null) return null;
        var samples = Sample(valid, 5);
        (int Code, string Name, double Mean)? best = null;
        foreach (var info in infos)
        {
            if (!int.TryParse(info.Code, out int code)) continue;
            try
            {
                using var candRaw = info.Create(ctx);
                using var cand = candRaw.WithNormalizedAxis(ctx);
                using var toCand = CoordinateTransform.Create(geo, cand);
                if (toCand == null) continue;
                double sum = 0;
                foreach (var s in samples)
                {
                    var p = new PPoint(s.Longitude, s.Latitude, s.EllipsoidHeight);
                    var a = toParsed.Apply(p); var b = toCand.Apply(p);
                    sum += Math.Sqrt(Sq(a.X - b.X) + Sq(a.Y - b.Y));
                }
                double mean = sum / samples.Count;
                if (best == null || mean < best.Value.Mean) best = (code, info.Name, mean);
            }
            catch { }
        }
        return best.HasValue && best.Value.Mean <= 0.02 ? (best.Value.Code, best.Value.Name, best.Value.Mean) : null;
    }

    private static ProjContext NewContext() => new() { EnableNetworkConnections = false };

    private static int? FindEpsgIdentifier(CoordinateReferenceSystem crs)
    {
        try { foreach (var id in crs.Identifiers) if (string.Equals(id.Authority, "EPSG", StringComparison.OrdinalIgnoreCase) && int.TryParse(id.Code, out int code)) return code; }
        catch { }
        return null;
    }

    private static (int Code, string Name)? FindEquivalentEpsg(CoordinateReferenceSystem parsed, double? lon, double? lat, ProjContext ctx)
    {
        var filter = new CoordinateReferenceSystemFilter { Authority = "EPSG", AllowDeprecated = false, CelestialBodyName = "Earth" };
        filter.Types.Add(parsed.Type);
        if (lon.HasValue && lat.HasValue) { filter.CoordinateArea = new CoordinateArea(lon.Value - 0.05, lat.Value - 0.05, lon.Value + 0.05, lat.Value + 0.05); filter.CompletelyContainsArea = false; }
        foreach (var info in ctx.GetCoordinateReferenceSystems(filter))
        {
            if (!int.TryParse(info.Code, out int code)) continue;
            try { using var candidate = info.Create(ctx); if (candidate != null && parsed.IsEquivalentToRelaxed(candidate, ctx)) return (code, info.Name); } catch { }
        }
        return null;
    }

    private static (double X, double Y, double Z) SourcePoint(CameraStation s, CrsCandidate cameraCrs)
    {
        if (cameraCrs.Epsg == 4978) return (s.East, s.North, s.Height);
        if (cameraCrs.Epsg is 4979 or 4326) return (s.Longitude, s.Latitude, s.EllipsoidHeight);
        return cameraCrs.AxisSwapped ? (s.North, s.East, s.Height) : (s.East, s.North, s.Height);
    }

    private static List<CameraStation> Sample(IReadOnlyList<CameraStation> source, int n)
    {
        var list = new List<CameraStation>(); if (source.Count == 0) return list;
        int count = Math.Min(n, source.Count);
        for (int i = 0; i < count; i++) { int idx = count == 1 ? 0 : (int)Math.Round(i * (source.Count - 1.0) / (count - 1.0)); list.Add(source[idx]); }
        return list;
    }
    private static double Sq(double x) => x * x;
}
