using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Observation
{
    public enum CameraMode { Fixed, Follow }

    // Shows Kei from the fixed place or from a distance that moves along. It only reads where Kei is
    // and moves nothing but its own camera.
    [RequireComponent(typeof(Camera))]
    public sealed class ObserverCamera : MonoBehaviour
    {
        [SerializeField] private Transform target;
        [SerializeField, Tooltip("Floor of the room. The camera stays above it.")] private BoxCollider room;
        [SerializeField, Tooltip("Parent of the furniture that can hide Kei.")] private Transform surroundings;
        [SerializeField, Min(1f)] private float distance = 3.4f;
        [SerializeField, Min(0f)] private float height = 2.2f;
        [SerializeField, Range(20f, 90f)] private float fieldOfView = 50f;
        [SerializeField, Min(0.05f)] private float transitionTime = 1.8f;
        private const float WallMargin = 0.25f;
        // Nearer than this the whole body no longer fits.
        private const float NearestView = 2.2f;
        private const float LookHeight = 0.9f;
        private const float FocusTime = 0.35f;
        // Softens the start, the end and a change of mind halfway.
        private const float TransitionEase = 0.25f;
        // Going round to the other side of Kei takes longer.
        private const float TransitionDegreesPerSecond = 90f;
        private const float OrbitTime = 1.1f;
        private const float OrbitSpeed = 60f;
        private const float CheckInterval = 0.2f;
        private const int Directions = 24;
        // Sideways offset and height of the body points that should stay visible. The hair is wider than the body.
        private static readonly Vector2[] Body =
        {
            new Vector2(0f, 0.1f), new Vector2(0f, 0.45f), new Vector2(0f, 0.85f), new Vector2(0f, 1.25f),
            new Vector2(0f, 1.6f), new Vector2(-0.3f, 0.6f), new Vector2(0.3f, 0.6f), new Vector2(-0.3f, 1.2f),
            new Vector2(0.3f, 1.2f)
        };
        private static readonly string[] Labels = { "Fixed", "Follow" };
        private static readonly string[] Selected = { "● Fixed", "● Follow" };
        private readonly List<Renderer> obstacles = new List<Renderer>();
        private readonly List<Bounds> boxes = new List<Bounds>();
        private Camera view;
        private Pose home;
        private float homeYaw, homePitch, homeFieldOfView;
        // 0 shows the fixed view and 1 the following one.
        private float progress, weight, weightSpeed;
        private Vector3 focus, focusVelocity;
        // Direction in which the following camera looks, and the one it is heading for.
        private float yaw, yawSpeed, goalYaw;
        private float reach, reachSpeed;
        // From the fixed place round Kei to the following camera. Without wrapping, so it never flips to the other side.
        private float arc;
        private float nextCheck;

        public CameraMode Mode { get; private set; }
        public bool InTransition => weight != (Mode == CameraMode.Follow ? 1f : 0f);
        private static Rect Buttons => new Rect(Screen.width - 172f, 12f, 160f, 32f);

        private void Awake()
        {
            view = GetComponent<Camera>();
            home = new Pose(transform.position, transform.rotation);
            homeYaw = transform.eulerAngles.y;
            homePitch = Mathf.DeltaAngle(0f, transform.eulerAngles.x);
            homeFieldOfView = view.fieldOfView;
            if (!surroundings) return;
            var middle = room.bounds.center + Vector3.up;
            foreach (var item in surroundings.GetComponentsInChildren<Renderer>())
                // The walls enclose the room. Staying above the floor already keeps the camera inside them.
                if (!item.bounds.Contains(middle)) obstacles.Add(item);
        }

        private void OnEnable()
        {
            // Another view used the camera meanwhile.
            if (weight > 0f) BeginFollow();
        }

        public void Show(CameraMode mode)
        {
            if (mode == Mode) return;
            Mode = mode;
            if (mode == CameraMode.Follow && weight == 0f) BeginFollow();
        }

        // Whether a click there belongs to the buttons.
        public bool Covers(Vector2 guiPoint) => enabled && Buttons.Contains(guiPoint);

        private void BeginFollow()
        {
            focus = target.position;
            focusVelocity = Vector3.zero;
            yawSpeed = reachSpeed = 0f;
            yaw = goalYaw = ChooseDirection(Bearing(focus - home.position));
            reach = Mathf.Min(distance, Room(focus, yaw));
            arc = Mathf.DeltaAngle(Bearing(focus - home.position), yaw);
            nextCheck = Time.time + CheckInterval;
        }

        private void LateUpdate()
        {
            float step = Time.deltaTime;
            if (step <= 0f) return;
            float goal = Mode == CameraMode.Follow ? 1f : 0f;
            progress = Mathf.MoveTowards(progress, goal, step / (transitionTime + Mathf.Abs(arc) / TransitionDegreesPerSecond));
            Ease(Mathf.SmoothStep(0f, 1f, progress), step);
            if (progress == goal && Mathf.Abs(goal - weight) < 0.0002f)
            {
                weight = goal;
                weightSpeed = 0f;
            }
            if (weight == 0f)
            {
                transform.SetPositionAndRotation(home.position, home.rotation);
                view.fieldOfView = homeFieldOfView;
                return;
            }
            Follow(step);
            Blend();
        }

        // A critically damped spring. SmoothDamp would stop dead when the goal comes back past the weight.
        private void Ease(float goal, float step)
        {
            float rate = 2f / TransitionEase;
            float offset = weight - goal;
            float pull = (weightSpeed + rate * offset) * step;
            float decay = Mathf.Exp(-rate * step);
            weight = Mathf.Clamp01(goal + (offset + pull) * decay);
            weightSpeed = (weightSpeed - rate * pull) * decay;
        }

        // Circles round Kei between the two places, so Kei glides to the middle of the picture without leaving it.
        private void Blend()
        {
            var toHome = focus - home.position;
            float homeBearing = Bearing(toHome);
            arc += Mathf.DeltaAngle(homeBearing + arc, yaw);
            float bearing = homeBearing + arc * weight;
            float away = Mathf.Min(Mathf.Lerp(new Vector2(toHome.x, toHome.z).magnitude, reach, weight), Room(focus, bearing));
            var position = Place(focus, bearing, away, Mathf.Lerp(-toHome.y, height, weight));
            // Where Kei stands off the middle of the fixed picture fades out.
            float left = 1f - weight;
            float look = bearing + Mathf.DeltaAngle(homeBearing, homeYaw) * left;
            float pitch = Pitch(position) + (homePitch - Pitch(home.position)) * left;
            transform.SetPositionAndRotation(position, Quaternion.Euler(pitch, look, 0f));
            view.fieldOfView = Mathf.Lerp(homeFieldOfView, fieldOfView, weight);
        }

        private static float Bearing(Vector3 direction) => Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;

        // Downward angle from there to the middle of the body.
        private float Pitch(Vector3 from)
        {
            var down = from - focus - Vector3.up * LookHeight;
            return Mathf.Atan2(down.y, new Vector2(down.x, down.z).magnitude) * Mathf.Rad2Deg;
        }

        private void Follow(float step)
        {
            focus = Vector3.SmoothDamp(focus, target.position, ref focusVelocity, FocusTime, float.PositiveInfinity, step);
            if (Time.time >= nextCheck)
            {
                nextCheck = Time.time + CheckInterval;
                goalYaw = ChooseDirection(goalYaw);
            }
            yaw = Mathf.SmoothDampAngle(yaw, goalYaw, ref yawSpeed, OrbitTime, OrbitSpeed, step);
            // Comes closer before a wall is reached instead of stopping at it.
            float space = Room(focus, yaw);
            float ahead = float.PositiveInfinity;
            for (float time = 0f; time <= 1f; time += 0.25f)
                ahead = Mathf.Min(ahead, Room(focus + focusVelocity * time, yaw + yawSpeed * time));
            reach = Mathf.Min(space, Mathf.SmoothDamp(reach, Mathf.Min(distance, ahead), ref reachSpeed, FocusTime, float.PositiveInfinity, step));
        }

        private static Vector3 Place(Vector3 center, float direction, float away, float up) =>
            center - Quaternion.Euler(0f, direction, 0f) * Vector3.forward * away + Vector3.up * up;

        // Metres from the centre back to the wall when looking in this direction.
        private float Room(Vector3 center, float direction)
        {
            var back = Quaternion.Euler(0f, direction, 0f) * Vector3.back;
            var bounds = room.bounds;
            float x = Side(center.x, back.x, bounds.min.x, bounds.max.x);
            float z = Side(center.z, back.z, bounds.min.z, bounds.max.z);
            return Mathf.Max(0f, Mathf.Min(x, z));
        }

        private static float Side(float from, float direction, float min, float max)
        {
            if (Mathf.Abs(direction) < 0.0001f) return float.PositiveInfinity;
            return ((direction > 0f ? max - WallMargin : min + WallMargin) - from) / direction;
        }

        // The direction that shows most of the body, now and a second later. It changes only when that helps,
        // and stays on the side of the fixed camera when it can, so the room keeps its orientation.
        private float ChooseDirection(float current)
        {
            boxes.Clear();
            foreach (var item in obstacles)
                if (item && item.enabled && item.gameObject.activeInHierarchy) boxes.Add(item.bounds);
            var now = target.position;
            var soon = now + focusVelocity;
            float familiar = Bearing(now - home.position);
            float chosen = current, best = float.PositiveInfinity;
            for (int i = 0; i < Directions; i++)
            {
                float option = current + i * 360f / Directions;
                float cost = Hidden(now, option) + Hidden(soon, option) +
                    Mathf.Abs(Mathf.DeltaAngle(current, option)) / 180f +
                    Mathf.Abs(Mathf.DeltaAngle(familiar, option)) / 360f;
                if (cost >= best) continue;
                best = cost;
                chosen = option;
            }
            return Mathf.Repeat(chosen, 360f);
        }

        // Grows with the share of the body behind furniture and with the lack of distance.
        private float Hidden(Vector3 feet, float direction)
        {
            float away = Mathf.Min(distance, Room(feet, direction));
            var from = Place(feet, direction, away, height);
            var side = Quaternion.Euler(0f, direction, 0f) * Vector3.right;
            int hidden = 0;
            foreach (var point in Body)
            {
                var to = feet + side * point.x + Vector3.up * point.y;
                var ray = new Ray(from, to - from);
                float length = Vector3.Distance(from, to);
                foreach (var box in boxes)
                {
                    if (!box.IntersectRay(ray, out float hit) || hit >= length) continue;
                    hidden++;
                    break;
                }
            }
            return 5f * hidden / Body.Length + 0.5f * (distance - away) + (away < NearestView ? 5f : 0f);
        }

        private void OnGUI()
        {
            var area = Buttons;
            area.width *= 0.5f;
            for (int i = 0; i < Labels.Length; i++, area.x += area.width)
                if (GUI.Button(area, i == (int)Mode ? Selected[i] : Labels[i])) Show((CameraMode)i);
        }
    }
}
