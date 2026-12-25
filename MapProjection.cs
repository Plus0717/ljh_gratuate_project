using System;
using UnityEngine;

namespace HangzhouBus3D
{
    /// <summary>WGS84 local tangent-plane projection. +X east, +Z north, +Y up, units metres.</summary>
    public sealed class MapProjection
    {
        private const double A = 6378137.0;
        private const double E2 = 0.0066943799901413165;
        private readonly double lat0, lon0, sinPhi, rn, rm;
        public double OriginLat => lat0;
        public double OriginLon => lon0;

        public MapProjection(double originLat, double originLon)
        {
            lat0 = originLat; lon0 = originLon;
            double phi = originLat * Math.PI / 180.0;
            sinPhi = Math.Sin(phi);
            double w = Math.Sqrt(1.0 - E2 * sinPhi * sinPhi);
            rn = A / w;
            rm = A * (1.0 - E2) / (w * w * w);
        }

        public Vector2 Project(double lat, double lon)
        {
            double dLon = (lon - lon0) * Math.PI / 180.0;
            double dLat = (lat - lat0) * Math.PI / 180.0;
            return new Vector2((float)(rn * Math.Cos(lat0 * Math.PI / 180.0) * dLon), (float)(rm * dLat));
        }

        public Vector3 Project3(double lat, double lon, float y)
        {
            var p = Project(lat, lon);
            return new Vector3(p.x, y, p.y);
        }

        public GeoPoint UnprojectLocal(Vector2 xz)
        {
            double dLon = xz.x / (rn * Math.Cos(lat0 * Math.PI / 180.0));
            double dLat = xz.y / rm;
            return new GeoPoint(lon0 + dLon * 180.0 / Math.PI, lat0 + dLat * 180.0 / Math.PI);
        }
    }
}
