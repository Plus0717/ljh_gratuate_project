using System;
using System.Collections.Generic;
using UnityEngine;

namespace HangzhouBus3D
{
    [Serializable]
    public class RouteRecord
    {
        public string route_id, route_name, direction, direction_label, origin, destination;
        public string first_bus, last_bus, fare, operator_name, service_days, stop_sequence;
        public string effective_date, source_ids, accessed_at, updated_at, verification, notes, color;
        public string first_bus_status, last_bus_status, fare_status, operator_status, service_days_status;
        public string review_status, reviewed_at, review_note, field_verification_json;

        public string[] StopIds()
        {
            return (stop_sequence ?? string.Empty).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }

    [Serializable]
    public class StationRecord
    {
        public string station_id, name, routes, lat, lon, coord_system, coord_quality;
        public string type, image, intro, source_station_ids, source_ids, verification, aliases;
        public double Lat => double.TryParse(lat, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0d;
        public double Lon => double.TryParse(lon, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0d;
        public string[] RouteNames => (routes ?? string.Empty).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
    }

    [Serializable]
    public class HubRecord
    {
        public string hub_id, name, lat, lon, intro, image, source_ids, station_ids, kind;
        public double Lat => double.TryParse(lat, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0d;
        public double Lon => double.TryParse(lon, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0d;
    }

    public class GeoPoint
    {
        public double lon, lat;
        public GeoPoint(double lon, double lat) { this.lon = lon; this.lat = lat; }
    }

    public class RouteShape
    {
        public string routeId;
        public string quality;
        public List<GeoPoint> points = new List<GeoPoint>();
    }

    public class TransitDataset
    {
        public string version, asOf, accessed, areaLabel, caution;
        public double originLat, originLon;
        public List<RouteRecord> Routes = new List<RouteRecord>();
        public List<StationRecord> Stations = new List<StationRecord>();
        public List<HubRecord> Hubs = new List<HubRecord>();
        public Dictionary<string, RouteShape> Shapes = new Dictionary<string, RouteShape>();
        public string SceneGeoJson = "";
        public string AnalysisMetricsJson = "";
        public string KnowledgeJson = "";
        public string RecommendationConfigJson = "";
    }

    public class RouteModel
    {
        public string RouteId;
        public string Name;
        public Color Color;
        public List<RouteRecord> Directions = new List<RouteRecord>();
        public RouteShape Shape;
        public RouteRecord DefaultDirection
        {
            get
            {
                RouteRecord best = null;
                foreach (var d in Directions)
                    if (best == null || d.StopIds().Length > best.StopIds().Length) best = d;
                return best;
            }
        }
    }

    public class SearchHit
    {
        public bool IsRoute;
        public RouteModel Route;
        public StationRecord Station;
        public string Title;
        public string Subtitle;
    }

    public class DataValidationException : Exception
    {
        public DataValidationException(string message) : base(message) { }
    }
}
