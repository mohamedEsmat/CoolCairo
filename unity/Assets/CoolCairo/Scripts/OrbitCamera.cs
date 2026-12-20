using UnityEngine;

namespace CoolCairo
{
    // Orbit / pan / zoom around the district. While DragMoves is on, left-drag moves the map and
    // right-drag turns it; otherwise those buttons paint. Always: middle mouse or Alt+left drags orbit, Q / E rotate,
    // Shift+middle pans, WASD pans, scroll zooms. Left alone for a few seconds, the camera
    // drifts slowly around the district, like a satellite pass; any input stops it.
    public class OrbitCamera : MonoBehaviour
    {
        [SerializeField] DistrictView district;
        [SerializeField] float distance = 2200f;
        [SerializeField] float minDistance = 150f, maxDistance = 5000f;
        [SerializeField] float yaw = 20f, pitch = 55f;
        [SerializeField] float orbitSpeed = 4f, panSpeed = 1.2f, zoomSpeed = 0.12f;
        [SerializeField] float idleSeconds = 6f, driftDegreesPerSecond = 2.5f;
        [SerializeField] float keyTurnDegreesPerSecond = 60f;

        // True: the left mouse drags the map. False: it paints (or draws, in Plan Review). Set by the
        // dock's MOUSE DRAG button, by opening PAINT and by Plan Review.
        public static bool DragMoves { get; set; } = true;
        // Another tool is using the mouse (lasso, present mode, spot check).
        public System.Func<bool> DragBlocked { get; set; }
        bool _turning;
        Vector3? _grab;   // the ground point under the mouse when the drag began

        Vector3 _target;
        float _lastInput, _drift;
        Vector3 _lastMouse;

        public bool Drifting => _drift > 0.01f;

        // Fly-to (the plan panel's riskiest-blocks list): target and distance glide to a goal.
        Vector3 _flyFrom, _flyTo;
        float _flyFromDist, _flyToDist, _flyT = 1f;
        const float FlySeconds = 0.9f;

        // Camera presets (v1.6): the start view, straight down with north up, and a low angle.
        public enum Preset { Overview, Top, Low }
        public Preset? Current { get; private set; } = Preset.Overview;
        float _startYaw, _startPitch, _startDistance;
        public float StartPitch => _startPitch;
        public float StartDistance => _startDistance;
        float _flyFromYaw, _flyToYaw, _flyFromPitch, _flyToPitch;
        bool _flyAngles;

        public void GoTo(Preset preset)
        {
            var d = district.Data;
            var centre = new Vector3(d.cols * d.blockSize / 2f, 0f, d.rows * d.blockSize / 2f);
            switch (preset)
            {
                // Aimed a little north of the centre, so the district sits below the header and the cards.
                case Preset.Top: Glide(centre + Vector3.forward * 0.08f * d.rows * d.blockSize, 0f, 89f,
                                       FitDistance(d.cols * d.blockSize, d.rows * d.blockSize)); break;
                case Preset.Low: Glide(centre, _startYaw + 25f, 24f, _startDistance * 0.62f); break;
                default: Glide(centre, _startYaw, _startPitch, _startDistance); break;
            }
            Current = preset;
        }

        // How far a straight-down camera must be to show a w x h metre district whole, with a margin.
        float FitDistance(float w, float h)
        {
            var cam = GetComponent<Camera>();
            float vfov = (cam != null ? cam.fieldOfView : 60f) * Mathf.Deg2Rad;
            float aspect = cam != null ? cam.aspect : 16f / 9f;
            float hfov = 2f * Mathf.Atan(Mathf.Tan(vfov / 2f) * aspect);
            float need = Mathf.Max(h / 2f / Mathf.Tan(vfov / 2f), w / 2f / Mathf.Tan(hfov / 2f));
            return Mathf.Clamp(need * 1.5f, minDistance, maxDistance);   // room for the header, the cards and the ticker
        }

        void Glide(Vector3 target, float toYaw, float toPitch, float toDistance)
        {
            FocusOn(target, toDistance);
            _flyFromYaw = yaw;
            _flyToYaw = _flyFromYaw + Mathf.DeltaAngle(_flyFromYaw, toYaw);   // the short way round
            _flyFromPitch = pitch;
            _flyToPitch = Mathf.Clamp(toPitch, 15f, 89f);
            _flyAngles = true;
        }

        public Vector3 Target => _target;
        public float Yaw => yaw;
        public float Pitch => pitch;
        public float Distance => distance;

        // Jump to a saved view (a plan file): no glide, no idle drift right after.
        public void SetView(Vector3 target, float yawDegrees, float pitchDegrees, float viewDistance)
        {
            _target = target;
            yaw = yawDegrees;
            pitch = Mathf.Clamp(pitchDegrees, 15f, 89f);
            distance = Mathf.Clamp(viewDistance, minDistance, maxDistance);
            _flyT = 1f;
            Current = null;
            _lastInput = Time.time;
            _drift = 0f;
            Apply();
        }

        public void FocusOn(Vector3 point, float viewDistance = 700f)
        {
            _flyFrom = _target;
            _flyTo = point;
            _flyFromDist = distance;
            _flyToDist = Mathf.Clamp(viewDistance, minDistance, maxDistance);
            _flyT = 0f;
            _flyAngles = false;
            Current = null;
            _lastInput = Time.time;   // a fly-to is input: no idle drift right after it
            _drift = 0f;
        }

        void Awake() => DragMoves = true;

        void Start()
        {
            var d = district.Data;
            _target = new Vector3(d.cols * d.blockSize / 2f, 0f, d.rows * d.blockSize / 2f);
            _startYaw = yaw;
            _startPitch = pitch;
            _startDistance = distance;
            Apply();
        }

        void LateUpdate()
        {
            if (DemoRecorder.Recording)
            {
                // Video footage: no mouse or keys, just the slow idle drift from the start.
                _drift = Mathf.MoveTowards(_drift, 1f, Time.deltaTime * 0.4f);
                yaw += _drift * driftDegreesPerSecond * Time.deltaTime;
                Apply();
                return;
            }
            UpdateDrag();
            bool orbit = Input.GetMouseButton(2) && !Input.GetKey(KeyCode.LeftShift)
                         || Input.GetMouseButton(0) && Input.GetKey(KeyCode.LeftAlt)
                         || _turning;
            if (orbit)
            {
                Current = null;
                _flyAngles = false;
                yaw += Input.GetAxis("Mouse X") * orbitSpeed;
                pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * orbitSpeed, 15f, 89f);
            }
            // Keys, for touchpads without a middle button.
            bool keys = !DistrictUI.Typing;   // typing in the ASK box moves nothing
            float turn = keys ? (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f) : 0f;
            yaw += turn * keyTurnDegreesPerSecond * Time.deltaTime;
            if (turn != 0f) { Current = null; _flyAngles = false; }

            var flatRight = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
            var flatForward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            float panScale = distance * 0.001f * panSpeed;
            if (Input.GetMouseButton(2) && Input.GetKey(KeyCode.LeftShift))
                _target -= (flatRight * Input.GetAxis("Mouse X") + flatForward * Input.GetAxis("Mouse Y")) * panScale * 20f;
            if (keys)
                _target += (flatRight * Input.GetAxis("Horizontal") + flatForward * Input.GetAxis("Vertical"))
                           * panScale * 600f * Time.deltaTime;

            float scroll = Input.mouseScrollDelta.y;
            if (scroll != 0f && !DistrictUI.PointerOverUI)
                distance = Mathf.Clamp(distance * (1f - scroll * zoomSpeed), minDistance, maxDistance);

            if (_flyT < 1f)
            {
                _flyT = Mathf.Min(1f, _flyT + Time.deltaTime / FlySeconds);
                float e = _flyT * _flyT * (3f - 2f * _flyT);   // ease in and out
                _target = Vector3.Lerp(_flyFrom, _flyTo, e);
                distance = Mathf.Lerp(_flyFromDist, _flyToDist, e);
                if (_flyAngles)
                {
                    yaw = Mathf.Lerp(_flyFromYaw, _flyToYaw, e);
                    pitch = Mathf.Lerp(_flyFromPitch, _flyToPitch, e);
                }
            }

            // Idle drift: eases in after idleSeconds without input, stops at once on any input.
            if (Input.anyKey || scroll != 0f || (Input.mousePosition - _lastMouse).sqrMagnitude > 4f)
                _lastInput = Time.time;
            _lastMouse = Input.mousePosition;
            // The top view stays north-up: no drift there.
            bool idle = Time.time - _lastInput > idleSeconds && Current != Preset.Top;
            _drift = idle ? Mathf.MoveTowards(_drift, 1f, Time.deltaTime * 0.4f) : 0f;
            yaw += _drift * driftDegreesPerSecond * Time.deltaTime;

            Apply();
        }

        // A drag counts only if it began on the map, not on a panel. The ground point that was
        // grabbed stays under the mouse.
        void UpdateDrag()
        {
            bool can = DragMoves && !Input.GetKey(KeyCode.LeftAlt) && !(DragBlocked?.Invoke() ?? false);
            bool onMap = can && !DistrictUI.PointerOverUI;
            if (onMap && Input.GetMouseButtonDown(0)) _grab = GroundAt(Input.mousePosition);
            if (onMap && Input.GetMouseButtonDown(1)) _turning = true;
            if (!can || !Input.GetMouseButton(0)) _grab = null;
            if (!can || !Input.GetMouseButton(1)) _turning = false;
            if (_grab.HasValue) DragTo(_grab.Value, Input.mousePosition);
        }

        // The ground under a screen point; null towards the horizon, where a pixel is kilometres.
        public Vector3? GroundAt(Vector3 screen)
        {
            var ray = GetComponent<Camera>().ScreenPointToRay(screen);
            return new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float dist) && dist < distance * 4f
                ? ray.GetPoint(dist) : (Vector3?)null;
        }

        public void DragTo(Vector3 grabbed, Vector3 screen)
        {
            var now = GroundAt(screen);
            if (!now.HasValue) return;
            var move = grabbed - now.Value;
            move.y = 0f;
            if (move.sqrMagnitude < 0.0001f) return;
            _flyT = 1f;
            Current = null;
            // The map cannot be dragged out of sight.
            var d = district.Data;
            _target += move;
            _target.x = Mathf.Clamp(_target.x, 0f, d.cols * d.blockSize);
            _target.z = Mathf.Clamp(_target.z, 0f, d.rows * d.blockSize);
            Apply();
        }

        void Apply()
        {
            var rot = Quaternion.Euler(pitch, yaw, 0f);
            transform.SetPositionAndRotation(_target - rot * Vector3.forward * distance, rot);
        }
    }
}
