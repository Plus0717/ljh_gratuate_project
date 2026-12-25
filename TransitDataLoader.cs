using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace HangzhouBus3D
{
    /// <summary>Small, allocation-light CSV reader. Handles UTF-8 BOM, quotes and embedded newlines.</summary>
    public static class CsvUtil
    {
        public static List<Dictionary<string, string>> Parse(string text)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var field = new StringBuilder();
            bool quoted = false;
            if (!string.IsNullOrEmpty(text) && text[0] == '\uFEFF') text = text.Substring(1);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else quoted = false;
                    }
                    else field.Append(c);
                }
                else if (c == '"') quoted = true;
                else if (c == ',') { row.Add(field.ToString()); field.Length = 0; }
                else if (c == '\n')
                {
                    row.Add(field.ToString()); field.Length = 0;
                    if (row.Count > 1 || !string.IsNullOrEmpty(row[0])) rows.Add(row);
                    row = new List<string>();
                }
                else if (c != '\r') field.Append(c);
            }
            if (field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString());
                if (row.Count > 1 || !string.IsNullOrEmpty(row[0])) rows.Add(row);
            }
            var result = new List<Dictionary<string, string>>();
            if (rows.Count == 0) return result;
            var header = rows[0].Select(h => h.Trim()).ToArray();
            for (int r = 1; r < rows.Count; r++)
            {
                var d = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int c = 0; c < header.Length; c++)
                    d[header[c]] = c < rows[r].Count ? rows[r][c] : string.Empty;
                result.Add(d);
            }
            return result;
        }
    }

    /// <summary>Validates shapes, foreign keys and the P1 6–8 route / 60–80 station target before anything is drawn.</summary>
    public static class DataValidator
    {
        public static void Validate(TransitDataset ds)
        {
            var errors = new List<string>();
            if (ds.Stations.Count < 60 || ds.Stations.Count > 80) errors.Add($"站点数 {ds.Stations.Count} 不在 P1 的 60–80 范围");
            var ids = new HashSet<string>();
            var names = new HashSet<string>();
            foreach (var s in ds.Stations)
            {
                if (string.IsNullOrWhiteSpace(s.station_id) || !ids.Add(s.station_id)) errors.Add("站点 ID 为空或重复：" + s.station_id);
                if (string.IsNullOrWhiteSpace(s.name) || !names.Add(s.name)) errors.Add("站点名称为空或重复：" + s.name);
                if (s.Lat < 29.0 || s.Lat > 31.0 || s.Lon < 119.0 || s.Lon > 121.0) errors.Add("站点坐标超出杭州合理范围：" + s.name);
            }
            var routeIds = new HashSet<string>();
            foreach (var r in ds.Routes)
            {
                if (string.IsNullOrWhiteSpace(r.route_id) || string.IsNullOrWhiteSpace(r.route_name)) errors.Add("线路存在空字段");
                else routeIds.Add(r.route_id);
                var seq = r.StopIds();
                if (seq.Length < 2) errors.Add($"线路 {r.route_name} 缺少站点序列");
                foreach (var sid in seq)
                    if (!ids.Contains(sid)) errors.Add($"线路 {r.route_name} 引用了不存在的站点 {sid}");
            }
            if (routeIds.Count < 6 || routeIds.Count > 8) errors.Add($"线路数 {routeIds.Count} 不在 P1 的 6–8 范围");
            if (ds.Routes.Count == 0) errors.Add("routes.csv 没有方向记录");
            if (ds.Shapes.Count > 0)
            {
                foreach (var rid in routeIds)
                    if (!ds.Shapes.ContainsKey(rid) || ds.Shapes[rid].points.Count < 2) errors.Add($"线路 {rid} 缺少几何线形");
            }
            if (errors.Count > 0)
                throw new DataValidationException("数据校验失败：" + string.Join("；", errors.Take(6)));
        }
    }

    public class TransitDataLoader
    {
        public IEnumerator LoadRoutine(string dataFolder, Action<float, string> progress, Action<TransitDataset> success, Action<Exception> failure)
        {
            string[] names = { "data_manifest.json", "routes.csv", "stations.csv", "hubs.csv", "analysis_metrics.json", "knowledge.json", "recommendation_config.json", "geometry/sample_route_geometry.geojson", "geometry/scene_snapshot.geojson" };
            string[] labels = { "基础数据清单", "线路与方向", "站点资料", "片区导览", "线路指标", "周边知识", "出行推荐规则", "线路走向", "道路与建筑" };
            var texts = new Dictionary<string, string>();
            Exception firstError = null;
            for (int i = 0; i < names.Length; i++)
            {
                progress?.Invoke((float)i / names.Length * 0.42f, "正在读取 " + labels[i] + "（" + (i + 1) + "/" + names.Length + "）");
                string body = null;
                Exception err = null;
                yield return ReadText(Path.Combine(dataFolder, names[i]).Replace('\\', '/'),
                    (value, e) => { body = value; err = e; });
                if (err != null) { firstError = err; break; }
                texts[names[i]] = body;
            }
            if (firstError != null) { failure?.Invoke(firstError); yield break; }
            TransitDataset ds = null;
            Exception parseError = null;
            progress?.Invoke(0.46f, "正在校验站点与线路对应关系");
            yield return null;
            try
            {
                progress?.Invoke(0.48f, "正在核对站点与线路资料");
                ds = Build(texts["data_manifest.json"], texts["routes.csv"], texts["stations.csv"], texts["hubs.csv"],
                    texts["geometry/sample_route_geometry.geojson"]);
                ds.SceneGeoJson = texts["geometry/scene_snapshot.geojson"];
                ds.AnalysisMetricsJson = texts["analysis_metrics.json"];
                ds.KnowledgeJson = texts["knowledge.json"];
                ds.RecommendationConfigJson = texts["recommendation_config.json"];
                DataValidator.Validate(ds);
            }
            catch (Exception e) { parseError = e; }
            if (parseError != null) { failure?.Invoke(parseError); yield break; }
            yield return null;
            progress?.Invoke(0.54f, "数据校验通过");
            yield return null;
            progress?.Invoke(0.55f, "准备三维场景");
            yield return null;
            success?.Invoke(ds);
        }

        private static IEnumerator ReadText(string path, Action<string, Exception> done)
        {
            string uri = path.Contains("://") ? path : "file:///" + path.Replace(" ", "%20");
            using (var req = UnityWebRequest.Get(uri))
            {
                req.timeout = 20;
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                    done(null, new IOException($"无法读取 {Path.GetFileName(path)}（HTTP/传输错误：{req.error}）"));
                else done(req.downloadHandler.text, null);
            }
        }

        private static TransitDataset Build(string manifestText, string routesCsv, string stationsCsv, string hubsCsv, string geometryJson)
        {
            var ds = new TransitDataset();
            var manifest = JObject.Parse(manifestText);
            ds.version = (string)manifest["dataset_version"] ?? "";
            ds.asOf = (string)manifest["as_of"] ?? "";
            ds.accessed = (string)manifest["accessed"] ?? "";
            ds.areaLabel = (string)manifest["area_label"] ?? "西湖—湖滨—吴山片区";
            ds.caution = (string)manifest["caution"] ?? "";
            ds.originLat = (double?)manifest["origin_lat"] ?? 30.25;
            ds.originLon = (double?)manifest["origin_lon"] ?? 120.145;

            foreach (var d in CsvUtil.Parse(routesCsv)) ds.Routes.Add(new RouteRecord
            {
                route_id = d.GetValueOrDefault("route_id"), route_name = d.GetValueOrDefault("route_name"),
                direction = d.GetValueOrDefault("direction"), direction_label = d.GetValueOrDefault("direction_label"),
                origin = d.GetValueOrDefault("origin"), destination = d.GetValueOrDefault("destination"),
                first_bus = d.GetValueOrDefault("first_bus"), last_bus = d.GetValueOrDefault("last_bus"),
                fare = d.GetValueOrDefault("fare"), operator_name = d.GetValueOrDefault("operator"),
                service_days = d.GetValueOrDefault("service_days"), stop_sequence = d.GetValueOrDefault("stop_sequence"),
                effective_date = d.GetValueOrDefault("effective_date"), source_ids = d.GetValueOrDefault("source_ids"),
                accessed_at = d.GetValueOrDefault("accessed_at"), updated_at = d.GetValueOrDefault("updated_at"),
                verification = d.GetValueOrDefault("verification"), notes = d.GetValueOrDefault("notes"), color = d.GetValueOrDefault("color"),
                first_bus_status = d.GetValueOrDefault("first_bus_status"), last_bus_status = d.GetValueOrDefault("last_bus_status"),
                fare_status = d.GetValueOrDefault("fare_status"), operator_status = d.GetValueOrDefault("operator_status"),
                service_days_status = d.GetValueOrDefault("service_days_status"), review_status = d.GetValueOrDefault("review_status"),
                reviewed_at = d.GetValueOrDefault("reviewed_at"), review_note = d.GetValueOrDefault("review_note"),
                field_verification_json = d.GetValueOrDefault("field_verification_json")
            });
            foreach (var d in CsvUtil.Parse(stationsCsv)) ds.Stations.Add(new StationRecord
            {
                station_id = d.GetValueOrDefault("station_id"), name = d.GetValueOrDefault("name"),
                routes = d.GetValueOrDefault("routes"), lat = d.GetValueOrDefault("lat"), lon = d.GetValueOrDefault("lon"),
                coord_system = d.GetValueOrDefault("coord_system"), coord_quality = d.GetValueOrDefault("coord_quality"),
                type = d.GetValueOrDefault("type"), image = d.GetValueOrDefault("image"), intro = d.GetValueOrDefault("intro"),
                source_station_ids = d.GetValueOrDefault("source_station_ids"), source_ids = d.GetValueOrDefault("source_ids"),
                verification = d.GetValueOrDefault("verification"), aliases = d.GetValueOrDefault("aliases")
            });
            foreach (var d in CsvUtil.Parse(hubsCsv)) ds.Hubs.Add(new HubRecord
            {
                hub_id = d.GetValueOrDefault("hub_id"), name = d.GetValueOrDefault("name"), lat = d.GetValueOrDefault("lat"),
                lon = d.GetValueOrDefault("lon"), intro = d.GetValueOrDefault("intro"), image = d.GetValueOrDefault("image"),
                source_ids = d.GetValueOrDefault("source_ids"), station_ids = d.GetValueOrDefault("station_ids"), kind = d.GetValueOrDefault("kind")
            });
            var geo = JObject.Parse(geometryJson);
            foreach (JObject f in geo["features"])
            {
                var props = (JObject)f["properties"];
                var geom = f["geometry"];
                if ((string)geom["type"] != "LineString") continue;
                var shape = new RouteShape { routeId = (string)props["route_id"], quality = (string)props["quality"] ?? "estimated" };
                foreach (JArray c in geom["coordinates"])
                    shape.points.Add(new GeoPoint((double)c[0], (double)c[1]));
                ds.Shapes[shape.routeId] = shape;
            }
            return ds;
        }
    }
}
