namespace BricsCadCoPre360;

internal static class CrsDetector
{
    private sealed record Def(int Epsg, string Name, double Lon0, double K0, double FalseE, double FalseN, double A, double InvF);

    private static readonly Def[] Definitions =
    {
        new(5253, "TUREF / TM27", 27, 1, 500000, 0, 6378137, 298.257222101),
        new(5254, "TUREF / TM30", 30, 1, 500000, 0, 6378137, 298.257222101),
        new(5255, "TUREF / TM33", 33, 1, 500000, 0, 6378137, 298.257222101),
        new(5256, "TUREF / TM36", 36, 1, 500000, 0, 6378137, 298.257222101),
        new(5257, "TUREF / TM39", 39, 1, 500000, 0, 6378137, 298.257222101),
        new(5258, "TUREF / TM42", 42, 1, 500000, 0, 6378137, 298.257222101),
        new(5259, "TUREF / TM45", 45, 1, 500000, 0, 6378137, 298.257222101),
        new(32635, "WGS 84 / UTM zone 35N", 27, 0.9996, 500000, 0, 6378137, 298.257223563),
        new(32636, "WGS 84 / UTM zone 36N", 33, 0.9996, 500000, 0, 6378137, 298.257223563),
        new(32637, "WGS 84 / UTM zone 37N", 39, 0.9996, 500000, 0, 6378137, 298.257223563),
        new(32638, "WGS 84 / UTM zone 38N", 45, 0.9996, 500000, 0, 6378137, 298.257223563)
    };

    public static CrsCandidate? Detect(IReadOnlyList<CameraStation> stations)
    {
        var valid = stations
            .Where(s => s.Latitude is > -90 and < 90 && s.Longitude is > -180 and < 180 &&
                        double.IsFinite(s.East) && double.IsFinite(s.North) && double.IsFinite(s.Height))
            .ToList();
        if (valid.Count == 0) return null;

        // 1) CoPre bazı exportlarda East/North/Height kolon adları altında gerçekte
        // WGS84 geocentric (ECEF) X/Y/Z saklar. Bunu ilk olarak 3B doğrula.
        var ecefSamples = Sample(valid.Where(s => double.IsFinite(s.EllipsoidHeight)).ToList(), 40);
        if (ecefSamples.Count > 0)
        {
            double sum = 0, max = 0;
            foreach (var s in ecefSamples)
            {
                var p = GeodeticToEcef(s.Latitude, s.Longitude, s.EllipsoidHeight);
                double err = Math.Sqrt(Sq(s.East - p.X) + Sq(s.North - p.Y) + Sq(s.Height - p.Z));
                sum += err;
                if (err > max) max = err;
            }
            double mean = sum / ecefSamples.Count;
            if (mean <= 5.0)
            {
                string confidence = mean <= 0.10 ? "Yüksek" : mean <= 1.0 ? "Orta" : "Düşük";
                return new CrsCandidate(
                    4978,
                    "WGS 84 (geocentric / ECEF)",
                    mean,
                    max,
                    ecefSamples.Count,
                    false,
                    confidence);
            }
        }

        // 2) Coğrafi koordinatlar doğrudan East/North alanında ise EPSG:4326.
        var geoSamples = Sample(valid, 30);
        double geoErr = geoSamples.Average(s => Math.Sqrt(
            Sq(s.East - s.Longitude) + Sq(s.North - s.Latitude)));
        if (geoErr < 1e-7)
            return new CrsCandidate(4326, "WGS 84", geoErr, geoErr, geoSamples.Count, false, "Yüksek");

        // 3) Projected TM/UTM adayları.
        CrsCandidate? best = null;
        foreach (var d in Definitions)
        {
            var samples = Sample(valid.Where(s => Math.Abs(s.Longitude - d.Lon0) <= 5.0).ToList(), 40);
            if (samples.Count == 0) continue;

            var normal = Residual(samples, d, false);
            var swapped = Residual(samples, d, true);
            var r = normal.mean <= swapped.mean ? normal : swapped;
            bool axisSwapped = swapped.mean < normal.mean;
            string confidence = r.mean <= 2.0 ? "Yüksek" : r.mean <= 7.5 ? "Orta" : r.mean <= 25.0 ? "Düşük" : "Uyumsuz";

            var c = new CrsCandidate(d.Epsg, d.Name, r.mean, r.max, samples.Count, axisSwapped, confidence);
            if (best == null || c.MeanResidualMeters < best.MeanResidualMeters) best = c;
        }

        if (best == null || best.MeanResidualMeters > 25.0) return null;
        return best;
    }

    public static (double X, double Y, double Z) ExistingCadXYZ(CameraStation station, CrsCandidate crs)
    {
        // EPSG:4978 için metadata kolonları doğrudan ECEF XYZ olarak korunur.
        if (crs.Epsg == 4978)
            return (station.East, station.North, station.Height);

        return crs.AxisSwapped
            ? (station.North, station.East, station.Height)
            : (station.East, station.North, station.Height);
    }

    public static (double X, double Y) ExistingCadXY(CameraStation station, CrsCandidate crs)
    {
        var p = ExistingCadXYZ(station, crs);
        return (p.X, p.Y);
    }

    private static (double X, double Y, double Z) GeodeticToEcef(double latDeg, double lonDeg, double h)
    {
        const double a = 6378137.0;
        const double invF = 298.257223563;
        double f = 1.0 / invF;
        double e2 = f * (2.0 - f);
        double lat = Rad(latDeg);
        double lon = Rad(lonDeg);
        double sinLat = Math.Sin(lat);
        double cosLat = Math.Cos(lat);
        double n = a / Math.Sqrt(1.0 - e2 * sinLat * sinLat);
        double x = (n + h) * cosLat * Math.Cos(lon);
        double y = (n + h) * cosLat * Math.Sin(lon);
        double z = (n * (1.0 - e2) + h) * sinLat;
        return (x, y, z);
    }

    private static (double mean, double max) Residual(List<CameraStation> samples, Def d, bool swapped)
    {
        double sum = 0, max = 0;
        foreach (var s in samples)
        {
            var p = ProjectTm(s.Latitude, s.Longitude, d);
            double observedE = swapped ? s.North : s.East;
            double observedN = swapped ? s.East : s.North;
            double e = Math.Sqrt(Sq(observedE - p.E) + Sq(observedN - p.N));
            sum += e;
            if (e > max) max = e;
        }
        return (sum / samples.Count, max);
    }

    private static List<CameraStation> Sample(IReadOnlyList<CameraStation> source, int n)
    {
        var list = new List<CameraStation>();
        if (source.Count == 0) return list;
        int count = Math.Min(n, source.Count);
        for (int i = 0; i < count; i++)
        {
            int idx = count == 1 ? 0 : (int)Math.Round(i * (source.Count - 1.0) / (count - 1.0));
            list.Add(source[idx]);
        }
        return list;
    }

    private static (double E, double N) ProjectTm(double latDeg, double lonDeg, Def d)
    {
        double f = 1.0 / d.InvF;
        double e2 = f * (2 - f);
        double ep2 = e2 / (1 - e2);
        double phi = Rad(latDeg);
        double lam = Rad(lonDeg);
        double lam0 = Rad(d.Lon0);
        double sin = Math.Sin(phi), cos = Math.Cos(phi), tan = Math.Tan(phi);
        double n = d.A / Math.Sqrt(1 - e2 * sin * sin);
        double t = tan * tan;
        double c = ep2 * cos * cos;
        double aa = cos * (lam - lam0);
        double e4 = e2 * e2;
        double e6 = e4 * e2;
        double m = d.A * (
            (1 - e2 / 4 - 3 * e4 / 64 - 5 * e6 / 256) * phi
            - (3 * e2 / 8 + 3 * e4 / 32 + 45 * e6 / 1024) * Math.Sin(2 * phi)
            + (15 * e4 / 256 + 45 * e6 / 1024) * Math.Sin(4 * phi)
            - (35 * e6 / 3072) * Math.Sin(6 * phi));

        double E = d.FalseE + d.K0 * n * (aa + (1 - t + c) * Math.Pow(aa, 3) / 6
            + (5 - 18 * t + t * t + 72 * c - 58 * ep2) * Math.Pow(aa, 5) / 120);
        double N = d.FalseN + d.K0 * (m + n * tan * (aa * aa / 2
            + (5 - t + 9 * c + 4 * c * c) * Math.Pow(aa, 4) / 24
            + (61 - 58 * t + t * t + 600 * c - 330 * ep2) * Math.Pow(aa, 6) / 720));
        return (E, N);
    }

    private static double Rad(double d) => d * Math.PI / 180.0;
    private static double Sq(double x) => x * x;
}
