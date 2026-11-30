"""Independent reader checks of output from the actual C# writer."""
import pathlib
import struct
import sys
import laspy
import numpy as np

fixtures = list(pathlib.Path(sys.argv[1]).glob("classified-pf*.las"))
assert len(fixtures) == 4
for path in fixtures:
    points = laspy.read(path)
    assert str(points.header.version) == "1.4"
    assert list(points.classification) == [222, 223, 224, 225]
    np.testing.assert_allclose(points.HAG, [0.1, 0.5, 1.5, 2.5], rtol=0, atol=0)
    np.testing.assert_allclose(points.x, [10, 11, 12, 13], rtol=0, atol=0)
    assert all(points.scan_direction_flag) and all(points.edge_of_flight_line)
    assert all(points.synthetic) and all(points.key_point) and all(points.withheld)
    lookup = next(v for v in points.header.vlrs if v.user_id == "LASF_Spec" and v.record_id == 0)
    assert len(lookup.record_data_bytes()) == 8 * 16
    # laspy intentionally filters punctuation from legacy lookup descriptions.
    # Check its parsed labels AND the exact independent raw-record representation.
    assert lookup[222] == "HAG  03"
    assert lookup[223] == "03  HAG  1"
    assert lookup[225] == "HAG  2"
    with path.open("rb") as stream:
        stream.seek(375)
        vlr_header = stream.read(54)
        assert struct.unpack_from("<H", vlr_header, 18)[0] == 0
        raw_lookup = stream.read(struct.unpack_from("<H", vlr_header, 20)[0])
        raw_names = {c: n.rstrip(b"\0").decode("ascii") for c, n in struct.iter_unpack("<B15s", raw_lookup)}
        assert raw_names[222] == "HAG < 0.3"
        assert raw_names[223] == "0.3 <= HAG < 1"
        assert raw_names[225] == "HAG >= 2"
        assert raw_names[30] == "HAG < 0.3"
        assert raw_names[31] == "0.3 <= HAG < 1"
        assert raw_names[0] == "1 <= HAG < 2"
        assert raw_names[1] == "HAG >= 2"
    if points.point_format.id == 7:
        assert list(points.red) == [100] * 4
        assert list(points.green) == [200] * 4
        assert list(points.blue) == [300] * 4
    print(f"PASS laspy: {path.name}")

compat = laspy.read(pathlib.Path(sys.argv[1]) / "compat-pf7.las")
assert str(compat.header.version) == "1.2"
assert compat.point_format.id == 3
assert list(compat.classification) == [20, 21, 22, 23]
np.testing.assert_allclose(compat.HAG, [0.1, 0.5, 1.5, 2.5], rtol=0, atol=0)
np.testing.assert_allclose(compat.gps_time, [12345] * 4, rtol=0, atol=0)
assert list(compat.red) == [100] * 4
assert list(compat.green) == [200] * 4
assert list(compat.blue) == [300] * 4
assert all(compat.synthetic) and all(compat.key_point) and all(compat.withheld)
assert all(compat.scan_direction_flag) and all(compat.edge_of_flight_line)
with (pathlib.Path(sys.argv[1]) / "compat-pf7.las").open("rb") as stream:
    stream.seek(227)
    vlr_header = stream.read(54)
    raw_lookup = stream.read(struct.unpack_from("<H", vlr_header, 20)[0])
    raw_names = {c: n.rstrip(b"\0").decode("ascii") for c, n in struct.iter_unpack("<B15s", raw_lookup)}
    assert raw_names == {20: "HAG < 0.3", 21: "0.3 <= HAG < 1", 22: "1 <= HAG < 2", 23: "HAG >= 2"}
print("PASS laspy: compat-pf7.las")

direct_fixtures = sorted(pathlib.Path(sys.argv[1]).glob("classified-direct-compat-from-pf*.las"))
assert len(direct_fixtures) == 4
for path in direct_fixtures:
    source_format = int(path.stem.rsplit("pf", 1)[1])
    direct = laspy.read(path)
    assert str(direct.header.version) == "1.2"
    assert direct.point_format.id == 3
    assert list(direct.classification) == [20, 21, 22, 23]
    np.testing.assert_allclose(direct.HAG, [0.1, 0.5, 1.5, 2.5], rtol=0, atol=0)
    expected_gps = [12345] * 4 if source_format in (1, 3, 7) else [0] * 4
    np.testing.assert_allclose(direct.gps_time, expected_gps, rtol=0, atol=0)
    expected_rgb = [100] * 4 if source_format in (2, 3, 7) else [0] * 4
    assert list(direct.red) == expected_rgb
    assert list(direct.green) == ([200] * 4 if source_format in (2, 3, 7) else [0] * 4)
    assert list(direct.blue) == ([300] * 4 if source_format in (2, 3, 7) else [0] * 4)
    assert all(direct.synthetic) and all(direct.key_point) and all(direct.withheld)
    assert all(direct.scan_direction_flag) and all(direct.edge_of_flight_line)
    print(f"PASS laspy: {path.name}")

noise_radius = laspy.read(pathlib.Path(sys.argv[1]) / "noise-radius-pf7.las")
print("PDAL radius dimensions:", noise_radius.point_format.dimension_names)
print("PDAL radius Extra Bytes VLRs:", [(vlr.user_id, vlr.record_id, len(vlr.record_data_bytes())) for vlr in noise_radius.header.vlrs if vlr.user_id == "LASF_Spec" and vlr.record_id == 4])
assert list(noise_radius.classification) == [7, 223, 224, 7]
np.testing.assert_allclose(noise_radius.HAG, [0.1, 0.5, 1.5, 2.5], rtol=0, atol=0)
noise_statistical = laspy.read(pathlib.Path(sys.argv[1]) / "noise-statistical-pf7.las")
assert list(noise_statistical.classification) == [7, 223, 224, 7]
np.testing.assert_allclose(noise_statistical.HAG, [0.1, 0.5, 1.5, 2.5], rtol=0, atol=0)
print("PASS laspy: PDAL noise classes and HAG dimension")
