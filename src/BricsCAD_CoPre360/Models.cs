namespace BricsCadCoPre360;

internal sealed record CameraChannel(
    string Name,
    string Folder,
    string ImageFolder,
    string? ParamFile,
    string CameraType,
    int ImageCount,
    int ImageWidth,
    int ImageHeight,
    bool IsPanorama
);

internal sealed record CameraStation(
    string Id,
    double GpsTime,
    double East,
    double North,
    double Height,
    double Longitude,
    double Latitude,
    double EllipsoidHeight,
    double Heading,
    double Pitch,
    double Roll,
    string ImagePath
);

internal sealed record CrsCandidate(
    int Epsg,
    string Name,
    double MeanResidualMeters,
    double MaxResidualMeters,
    int Samples,
    bool AxisSwapped,
    string Confidence
)
{
    public string Display => $"{Name} (EPSG:{Epsg})";
}

internal sealed record ProjectCrsInfo(
    int? Epsg,
    string Name,
    string Definition,
    string SourceFile,
    string SourceKind,
    string Confidence
)
{
    public string Display => Epsg.HasValue ? $"{Name} (EPSG:{Epsg.Value})" : $"{Name} (E57 WKT)";
}

internal sealed record ProjectCameraStation(
    CameraStation Source,
    double X,
    double Y,
    double Z
);

internal sealed record TransformationCheck(
    double MeanRoundTripMeters,
    double MaxRoundTripMeters,
    int Samples,
    string Quality
);

internal sealed record TargetCrsValidation(
    TransformationCheck? RoundTrip,
    double MeanDifferenceFromE57Meters,
    double MaxDifferenceFromE57Meters,
    int Samples,
    string E57MatchQuality,
    ProjectCameraStation? FirstProjected
);

internal sealed record CoPreProject(
    string AutoSolveFolder,
    CameraChannel PanoramaChannel,
    string PoseSource,
    IReadOnlyList<CameraStation> Stations,
    CrsCandidate? CameraCrs,
    ProjectCrsInfo? ProjectCrs,
    TransformationCheck? TransformCheck,
    string DiagnosticSummary
);

internal sealed record ProjectOverlayInfo(
    Guid Id,
    string Name,
    string Folder,
    int StationCount,
    string CameraCrs,
    string TargetCrs,
    bool Visible,
    int ColorIndex
);

internal sealed record StationEntityData(
    string AutoSolveFolder,
    string ImagePath,
    string StationId,
    double GpsTime,
    double Heading,
    int SourceEpsg,
    int TargetEpsg,
    string TargetCrsName
);
