namespace DataEngineering.Domain;

/// <summary>Straight-line (great-circle) geography on WGS84 latitude/longitude in degrees.</summary>
public static class Geo
{
    public const double EarthRadiusKm = 6371.0088;

    public static bool Valid(double lat, double lon) => lat is >= -90 and <= 90 && lon is >= -180 and <= 180 && !double.IsNaN(lat) && !double.IsNaN(lon);

    /// <summary>Haversine distance in kilometres.</summary>
    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        static double R(double d) => d * Math.PI / 180;
        var dLat = R(lat2 - lat1); var dLon = R(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(R(lat1)) * Math.Cos(R(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private const string Base32 = "0123456789bcdefghjkmnpqrstuvwxyz";

    /// <summary>Geohash of a point (precision 1–12 characters; 6 ≈ 1.2 km × 0.6 km cells, 7 ≈ 150 m).</summary>
    public static string Geohash(double lat, double lon, int precision = 7)
    {
        precision = Math.Clamp(precision, 1, 12);
        double latLo = -90, latHi = 90, lonLo = -180, lonHi = 180;
        var sb = new System.Text.StringBuilder(precision);
        var even = true; var bit = 0; var ch = 0;
        while (sb.Length < precision)
        {
            if (even) { var mid = (lonLo + lonHi) / 2; if (lon >= mid) { ch |= 16 >> bit; lonLo = mid; } else lonHi = mid; }
            else { var mid = (latLo + latHi) / 2; if (lat >= mid) { ch |= 16 >> bit; latLo = mid; } else latHi = mid; }
            even = !even;
            if (++bit == 5) { sb.Append(Base32[ch]); bit = 0; ch = 0; }
        }
        return sb.ToString();
    }
}

/// <summary>
/// Zones from GeoJSON (Polygon and MultiPolygon features, any nesting under a FeatureCollection) and a point-in-zone
/// test: bounding box first, then ray casting on the outer ring, excluding holes. The first zone that contains the point wins.
/// </summary>
public sealed class GeoAreas
{
    public const int MaxBytes = 20 * 1024 * 1024;

    public sealed record Zone(IReadOnlyDictionary<string, string?> Properties, List<List<(double Lon, double Lat)[]>> Polygons, double MinLon, double MinLat, double MaxLon, double MaxLat);

    public IReadOnlyList<Zone> Zones { get; }
    /// <summary>Property names found in the features (in first-seen order).</summary>
    public IReadOnlyList<string> PropertyNames { get; }

    private GeoAreas(List<Zone> zones, List<string> names) { Zones = zones; PropertyNames = names; }

    public static GeoAreas Parse(string geoJson)
    {
        if (string.IsNullOrWhiteSpace(geoJson)) throw new ArgumentException("No zones: upload a GeoJSON file.");
        if (geoJson.Length > MaxBytes) throw new ArgumentException("The GeoJSON file is larger than 20 MB; simplify the shapes first.");
        System.Text.Json.JsonDocument doc;
        try { doc = System.Text.Json.JsonDocument.Parse(geoJson); }
        catch (System.Text.Json.JsonException ex) { throw new ArgumentException($"Not valid GeoJSON: {ex.Message}"); }
        var zones = new List<Zone>(); var names = new List<string>();
        using (doc)
        {
            void Feature(System.Text.Json.JsonElement f)
            {
                var props = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                if (f.TryGetProperty("properties", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.Object)
                    foreach (var kv in p.EnumerateObject())
                    {
                        props[kv.Name] = kv.Value.ValueKind switch { System.Text.Json.JsonValueKind.String => kv.Value.GetString(), System.Text.Json.JsonValueKind.Null => null, _ => kv.Value.GetRawText() };
                        if (!names.Contains(kv.Name, StringComparer.OrdinalIgnoreCase)) names.Add(kv.Name);
                    }
                if (f.TryGetProperty("geometry", out var g) && g.ValueKind == System.Text.Json.JsonValueKind.Object) Geometry(g, props);
            }
            void Geometry(System.Text.Json.JsonElement g, Dictionary<string, string?> props)
            {
                var type = g.TryGetProperty("type", out var t) ? t.GetString() : null;
                var polys = new List<List<(double, double)[]>>();
                if (type == "Polygon") polys.Add(Rings(g.GetProperty("coordinates")));
                else if (type == "MultiPolygon") foreach (var poly in g.GetProperty("coordinates").EnumerateArray()) polys.Add(Rings(poly));
                else if (type == "GeometryCollection") { foreach (var x in g.GetProperty("geometries").EnumerateArray()) Geometry(x, props); return; }
                else return;   // points and lines are not zones
                var pts = polys.SelectMany(p => p[0]).ToList();
                if (pts.Count < 3) return;
                zones.Add(new Zone(props, polys, pts.Min(p => p.Item1), pts.Min(p => p.Item2), pts.Max(p => p.Item1), pts.Max(p => p.Item2)));
            }
            static List<(double, double)[]> Rings(System.Text.Json.JsonElement poly) =>
                poly.EnumerateArray().Select(ring => ring.EnumerateArray().Select(c => (c[0].GetDouble(), c[1].GetDouble())).ToArray()).Where(r => r.Length >= 3).ToList();
            var root = doc.RootElement;
            var kind = root.TryGetProperty("type", out var rt) ? rt.GetString() : null;
            if (kind == "FeatureCollection") foreach (var f in root.GetProperty("features").EnumerateArray()) Feature(f);
            else if (kind == "Feature") Feature(root);
            else if (kind is "Polygon" or "MultiPolygon" or "GeometryCollection") Geometry(root, new(StringComparer.OrdinalIgnoreCase));
            else throw new ArgumentException("Not GeoJSON: expected a FeatureCollection, Feature, Polygon or MultiPolygon.");
        }
        if (zones.Count == 0) throw new ArgumentException("The GeoJSON has no polygon zones.");
        return new GeoAreas(zones, names);
    }

    /// <summary>The first zone containing the point, or null.</summary>
    public Zone? Find(double lat, double lon)
    {
        foreach (var z in Zones)
        {
            if (lon < z.MinLon || lon > z.MaxLon || lat < z.MinLat || lat > z.MaxLat) continue;
            foreach (var poly in z.Polygons)
                if (Inside(poly[0], lon, lat) && !poly.Skip(1).Any(hole => Inside(hole, lon, lat))) return z;
        }
        return null;
    }

    private static bool Inside((double X, double Y)[] ring, double x, double y)
    {
        var inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            if ((ring[i].Y > y) != (ring[j].Y > y) && x < (ring[j].X - ring[i].X) * (y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                inside = !inside;
        return inside;
    }
}
