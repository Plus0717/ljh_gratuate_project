using UnityEngine;

namespace HangzhouBus3D
{
    /// <summary>Owns camera modes and damped transitions. No legacy Input or Cinemachine dependency in P0.</summary>
    public sealed class CameraController : MonoBehaviour
    {
        private Camera cam;
        private AppEvents events;
        private TransitRepository repo;
        private WorldBuilder world;
        public CameraMode Mode { get; private set; } = CameraMode.Overview;

        private Vector3 curTarget, dstTarget;
        private float curYaw, dstYaw, curPitch, dstPitch, curDist, dstDist, curOrtho, dstOrtho;
        private bool targetOrthographic = true;
        private bool hasReturn;
        private bool hasFollowReturn;
        private Transform followTarget;
        public string FollowingRouteId { get; private set; }
        public string FollowingDirection { get; private set; }
        public string FollowingVehicleId { get; private set; }
        public int FollowingVehicleInstanceId => followTarget == null ? 0 : followTarget.GetInstanceID();
        public Transform FollowTargetForTest => followTarget;
        private const float FollowYawOffsetDegrees = 26f;
        private Vector3 exploreAnchor;
        private ReturnState returnState;
        private ReturnState followReturnState;

        private struct ReturnState
        {
            public CameraMode mode; public Vector3 target; public float yaw, pitch, distance, ortho;
        }

        public void Initialize(Camera camera, AppEvents appEvents, WorldBuilder builder, TransitRepository repository)
        {
            cam = camera; events = appEvents; world = builder; repo = repository;
            cam.orthographic = true; cam.nearClipPlane = 0.5f; cam.farClipPlane = 20000f; cam.fieldOfView = 42f;
            Mode = CameraMode.Overview;
            var center = world.NetworkBounds.Center;
            exploreAnchor = new Vector3(center.x, 18f, center.y);
            foreach (var hub in repo.Dataset.Hubs)
                if (hub.hub_id == "HZ_H01")
                {
                    var hp = repo.Projection.Project(hub.Lat, hub.Lon);
                    exploreAnchor = new Vector3(hp.x, 18f, hp.y);
                    break;
                }
            curTarget = dstTarget = new Vector3(center.x, 0f, center.y);
            curYaw = dstYaw = 0f; curPitch = dstPitch = 90f; curDist = dstDist = 3000f;
            curOrtho = dstOrtho = Mathf.Clamp(world.NetworkBounds.FitOrtho((float)Screen.width / Mathf.Max(1, Screen.height)) * 1.48f, 1200f, 3300f);
            ApplyTransform(true);
        }

        public void ShowOverview()
        {
            hasReturn = false;
            hasFollowReturn = false; followTarget = null; FollowingRouteId = null; FollowingDirection = null; FollowingVehicleId = null;
            SetMode(CameraMode.Overview);
            targetOrthographic = true;
            var b = world.NetworkBounds; var c = b.Center;
            dstTarget = new Vector3(c.x, 0f, c.y);
            dstYaw = 0f; dstPitch = 90f; dstOrtho = Mathf.Max(b.FitOrtho((float)Screen.width / Mathf.Max(1, Screen.height)) * 1.48f, 300f);
            dstOrtho = Mathf.Clamp(dstOrtho, 1200f, 3300f);
        }

        public void ShowExplore()
        {
            hasReturn = false;
            hasFollowReturn = false; followTarget = null; FollowingRouteId = null; FollowingDirection = null; FollowingVehicleId = null;
            SetMode(CameraMode.Explore);
            targetOrthographic = false;
            // Look from the east side of the lake towards the Hubin/Longxiangqiao hub.
            // Putting the camera above the route-bounds centroid often placed it over water.
            dstTarget = exploreAnchor;
            dstYaw = -65f; dstPitch = 55f; dstDist = 2100f;
        }

        public void FocusRoute(RouteModel model, bool overview)
        {
            if (model == null) return;
            if (Mode == CameraMode.FollowVehicle)
            {
                var currentVehicle = world.VehicleTransform(model.RouteId);
                if (currentVehicle != null)
                {
                    var cstateDirection = world.Fleet.ActiveDirection(model.RouteId);
                    FollowVehicle(currentVehicle, model.RouteId, cstateDirection, world.ActiveVehicleId(model.RouteId));
                    return;
                }
            }
            hasReturn = false;
            hasFollowReturn = false; followTarget = null; FollowingRouteId = null; FollowingDirection = null; FollowingVehicleId = null;
            var b = world.BoundsForRoute(model); var c = b.Center;
            if (overview && Mode == CameraMode.Overview)
            {
                targetOrthographic = true;
                dstTarget = new Vector3(c.x, 0f, c.y);
                float aspect = (float)Screen.width / Mathf.Max(1, Screen.height);
                dstOrtho = Mathf.Clamp(Mathf.Max(b.FitOrtho(aspect) * 1.48f, 620f), 650f, 2600f);
                dstYaw = 0f; dstPitch = 90f;
            }
            else
            {
                if (Mode == CameraMode.Overview || Mode == CameraMode.FocusStation || Mode == CameraMode.AreaFocus) SetMode(CameraMode.Explore);
                targetOrthographic = false;
                dstTarget = exploreAnchor;
                dstYaw = -65f; dstPitch = 55f;
                dstDist = 2200f;
            }
        }

        public void FocusStation(StationRecord station)
        {
            if (station == null) return;
            if (Mode == CameraMode.FollowVehicle)
            {
                hasFollowReturn = false; followTarget = null; FollowingRouteId = null; FollowingDirection = null; FollowingVehicleId = null;
                targetOrthographic = false; Mode = CameraMode.Explore;
            }
            if (Mode != CameraMode.FocusStation)
            {
                returnState = new ReturnState { mode = Mode, target = dstTarget, yaw = dstYaw, pitch = dstPitch, distance = dstDist, ortho = dstOrtho };
                hasReturn = true;
            }
            SetMode(CameraMode.FocusStation);
            targetOrthographic = false;
            var p = repo.StationPosition(station);
            dstTarget = new Vector3(p.x, 14f, p.z);
            // Near top-down: at this scale the OSM massing can fill a low oblique view.
            // Looking down from ~230 m keeps the station, shelter and bus visible from above.
            dstYaw = -22f; dstPitch = 75f; dstDist = 230f;
        }

        /// <summary>M2 display-area focus: a local overview centered on one hubs.csv station aggregate.</summary>
        public void FocusHub(HubRecord hub)
        {
            if (hub == null) return;
            hasReturn = false; hasFollowReturn = false; followTarget = null; FollowingRouteId = null; FollowingDirection = null; FollowingVehicleId = null;
            SetMode(CameraMode.AreaFocus); targetOrthographic = false;
            // Display props are placed along the nearest estimated street to the hub anchor; frame that row.
            var street = world.HubStreetCenter(hub);
            dstTarget = new Vector3(street.x, 14f, street.y);
            dstYaw = -38f; dstPitch = 52f; dstDist = 215f;
        }

        public bool ReturnFromFocus()
        {
            if (Mode != CameraMode.FocusStation || !hasReturn) return false;
            hasReturn = false;
            SetMode(returnState.mode);
            targetOrthographic = returnState.mode == CameraMode.Overview;
            dstTarget = returnState.target; dstYaw = returnState.yaw; dstPitch = returnState.pitch;
            dstDist = returnState.distance;
            return true;
        }

        public bool ReturnToOverview()
        {
            hasReturn = false;
            hasFollowReturn = false; followTarget = null; FollowingRouteId = null; FollowingDirection = null; FollowingVehicleId = null;
            SetMode(CameraMode.Overview);
            targetOrthographic = true;
            var b = world.NetworkBounds; var c = b.Center;
            dstTarget = new Vector3(c.x, 0f, c.y); dstYaw = 0f; dstPitch = 90f;
            dstOrtho = Mathf.Clamp(b.FitOrtho((float)Screen.width / Mathf.Max(1, Screen.height)) * 1.2f, 1100f, 3000f);
            return true;
        }

        /// <summary>M4 follow view: the camera tracks behind a display-only bus at a fixed oblique angle.</summary>
        public void FollowVehicle(Transform vehicle, string routeId, string direction, string vehicleId)
        {
            if (vehicle == null) return;
            bool wasFollowing = Mode == CameraMode.FollowVehicle;
            bool targetChanged = followTarget != null && followTarget != vehicle;
            if (!wasFollowing)
            {
                followReturnState = new ReturnState { mode = Mode, target = dstTarget, yaw = dstYaw, pitch = dstPitch, distance = dstDist, ortho = dstOrtho };
                hasFollowReturn = true;
                SetMode(CameraMode.FollowVehicle);
            }
            hasReturn = false; followTarget = vehicle; FollowingRouteId = routeId;
            FollowingDirection = direction ?? ""; FollowingVehicleId = vehicleId ?? ""; targetOrthographic = false;
            float heading = world != null && world.Fleet != null ? world.Fleet.GetHeading(routeId) : 0f;
            dstTarget = vehicle.position + Vector3.up * 4f;
            dstYaw = heading + FollowYawOffsetDegrees;
            dstPitch = 43f; dstDist = 68f;
            if (!wasFollowing || targetChanged)
            {
                // Snap when moving to another direction/route instance: never linger looking at the old bus.
                curTarget = dstTarget; curYaw = dstYaw; curPitch = dstPitch; curDist = dstDist;
            }
            SyncFollowHighlight();
            if (world != null && world.Fleet != null && world.Fleet.TryGetStateByVehicleId(vehicleId, out var followState))
                Debug.Log("[FollowHighlight] vehicleId=" + vehicleId + " routeId=" + routeId + " direction=" + direction +
                          " t=" + followState.progress01.ToString("F5") + " FollowTarget=" + vehicle.name + "#" + vehicle.GetInstanceID() +
                          " highlightedVehicleId=" + world.Fleet.HighlightedVehicleId);
        }

        private void SyncFollowHighlight()
        {
            if (world == null || world.Fleet == null) return;
            bool on = Mode == CameraMode.FollowVehicle && followTarget != null && !string.IsNullOrEmpty(FollowingVehicleId);
            world.Fleet.SetFollowHighlight(on ? FollowingVehicleId : null, on ? followTarget : null);
        }

        public bool ReturnFromFollow()
        {
            if (Mode != CameraMode.FollowVehicle || !hasFollowReturn) return false;
            hasFollowReturn = false; followTarget = null; FollowingRouteId = null; FollowingDirection = null; FollowingVehicleId = null;
            SetMode(followReturnState.mode);
            targetOrthographic = followReturnState.mode == CameraMode.Overview;
            dstTarget = followReturnState.target; dstYaw = followReturnState.yaw; dstPitch = followReturnState.pitch; dstDist = followReturnState.distance;
            return true;
        }

        private void SetMode(CameraMode m)
        {
            Mode = m;
            events?.RaiseMode(m);
        }

        public void Zoom(float scroll)
        {
            if (Mathf.Abs(scroll) < 0.001f) return;
            if (targetOrthographic)
            {
                dstOrtho = Mathf.Clamp(dstOrtho * (1f - scroll * 0.11f), 240f, 3600f);
            }
            else dstDist = Mathf.Clamp(dstDist * (1f - scroll * 0.11f), 75f, 4200f);
        }

        public void Orbit(Vector2 deltaPixels)
        {
            if (Mode == CameraMode.Overview || Mode == CameraMode.FollowVehicle) return;
            dstYaw += deltaPixels.x * 0.22f;
            dstPitch = Mathf.Clamp(dstPitch + deltaPixels.y * 0.16f, 12f, 82f);
        }

        public void Pan(Vector2 deltaPixels)
        {
            if (Mode == CameraMode.FollowVehicle) return;
            float wpp;
            Vector3 right, forward;
            if (Mode == CameraMode.Overview)
            {
                wpp = dstOrtho * 2f / Mathf.Max(1, Screen.height);
                right = Vector3.right; forward = Vector3.forward;
            }
            else
            {
                wpp = dstDist * 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, Screen.height);
                right = Vector3.ProjectOnPlane(cam.transform.right, Vector3.up).normalized;
                forward = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            }
            dstTarget -= right * deltaPixels.x * wpp + forward * deltaPixels.y * wpp;
            ClampTarget();
        }

        public void Move(Vector2 axes, float dt)
        {
            if (Mode == CameraMode.FollowVehicle) return;
            if (axes.sqrMagnitude < 0.001f) return;
            float speed = Mode == CameraMode.Overview ? dstOrtho * 1.25f : dstDist * 0.65f;
            Vector3 right, forward;
            if (Mode == CameraMode.Overview) { right = Vector3.right; forward = Vector3.forward; }
            else
            {
                right = Vector3.ProjectOnPlane(cam.transform.right, Vector3.up).normalized;
                forward = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            }
            dstTarget += (right * axes.x + forward * axes.y) * speed * dt;
            ClampTarget();
        }

        public void Rotate(float direction, float dt)
        {
            if (Mode == CameraMode.Explore) dstYaw += direction * 80f * dt;
        }

        private void ClampTarget()
        {
            var b = world.NetworkBounds;
            float pad = 700f;
            dstTarget.x = Mathf.Clamp(dstTarget.x, b.minX - pad, b.maxX + pad);
            dstTarget.z = Mathf.Clamp(dstTarget.z, b.minZ - pad, b.maxZ + pad);
        }

        private void LateUpdate()
        {
            if (cam == null) return;
            SyncFollowHighlight();
            if (Mode == CameraMode.FollowVehicle && followTarget != null)
            {
                dstTarget = followTarget.position + Vector3.up * 4f;
                dstYaw = (world != null && world.Fleet != null ? world.Fleet.GetHeading(FollowingRouteId) : 0f) + FollowYawOffsetDegrees;
            }
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float k = 1f - Mathf.Exp(-6.5f * dt);
            curTarget = Vector3.Lerp(curTarget, dstTarget, k);
            curYaw = Mathf.LerpAngle(curYaw, dstYaw, k);
            curPitch = Mathf.Lerp(curPitch, dstPitch, k);
            curDist = Mathf.Lerp(curDist, dstDist, k);
            curOrtho = Mathf.Lerp(curOrtho, dstOrtho, k);
            cam.orthographic = targetOrthographic && Mode == CameraMode.Overview;
            ApplyTransform(false);
        }

        private void ApplyTransform(bool snap)
        {
            if (snap) { curTarget = dstTarget; curYaw = dstYaw; curPitch = dstPitch; curDist = dstDist; curOrtho = dstOrtho; }
            if (cam.orthographic)
            {
                cam.transform.SetPositionAndRotation(new Vector3(curTarget.x, 5000f, curTarget.z), Quaternion.Euler(90f, 0f, 0f));
                cam.orthographicSize = curOrtho;
            }
            else
            {
                var rot = Quaternion.Euler(curPitch, curYaw, 0f);
                cam.transform.SetPositionAndRotation(curTarget - rot * Vector3.forward * curDist, rot);
            }
        }

        public float CurrentDistance { get { return cam != null && cam.orthographic ? cam.orthographicSize : curDist; } }
    }
}
