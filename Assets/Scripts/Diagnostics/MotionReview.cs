using PersonalAI.Character;
using UnityEngine;
using UniVRM10;

namespace PersonalAI.Diagnostics
{
    [DefaultExecutionOrder(-30)]
    [RequireComponent(typeof(CharacterMotor), typeof(GaitComparison))]
    public sealed class MotionReview : MonoBehaviour
    {
        [SerializeField] private RuntimeAnimatorController captured;
        [SerializeField] private Camera viewCamera;

        private static readonly string[] Sources = { "기존 · IK 끔", "기존 · 전체 IK", "ACCAD · 일상", "ACCAD · 일반" };
        private static readonly string[] Actions = { "대기", "직선 걷기", "방향 전환" };
        private static readonly string[] Views = { "Fixed", "정면", "측면", "45°" };
        private static readonly string[,] Clips =
        {
            { "Idle_relaxed", "Walk_forwards", "Idle_relaxed + 회전" },
            { "Idle_relaxed", "Walk_forwards", "Idle_relaxed + 회전" },
            { "Stand", "Casual", "Turn" },
            { "Wait", "Natural", "Turn" }
        };

        private GaitComparison comparison;
        private GaitPose pose;
        private CharacterMotor motor;
        private Animator animator;
        private RootMotionPreview rootMotion;
        private Vrm10Instance vrm;
        private RuntimeAnimatorController previous;
        private Pose start, fixedCamera;
        private int fixedMask;
        private CameraClearFlags fixedClear;
        private Color fixedBackground;
        private bool finished;
        private int source = 2, action = 1, view;
        private bool restartRequested;
        private float elapsed;
        private GUIStyle button, label;
        private Font font;

        private void Awake()
        {
            comparison = GetComponent<GaitComparison>();
            motor = GetComponent<CharacterMotor>();
            pose = GetComponentInChildren<GaitPose>();
            animator = pose.GetComponent<Animator>();
            rootMotion = animator.GetComponent<RootMotionPreview>();
            vrm = animator.GetComponent<Vrm10Instance>();
            previous = animator.runtimeAnimatorController;
            start = new Pose(transform.position, transform.rotation);
            fixedCamera = new Pose(viewCamera.transform.position, viewCamera.transform.rotation);
            fixedMask = viewCamera.cullingMask;
            fixedClear = viewCamera.clearFlags;
            fixedBackground = viewCamera.backgroundColor;
            foreach (var renderer in animator.GetComponentsInChildren<Renderer>(true))
                renderer.gameObject.layer = 31;
            comparison.enabled = false;
        }

        private void Start()
        {
            comparison.Select(2);
            SetView(3);
            Restart();
        }

        private void Restart()
        {
            bool capturedMotion = source >= 2;
            finished = false;
            animator.speed = 1f;
            motor.SetVelocity(Vector3.zero);
            motor.enabled = !capturedMotion;
            pose.enabled = source == 1;
            rootMotion.enabled = capturedMotion;
            animator.applyRootMotion = capturedMotion;
            animator.runtimeAnimatorController = capturedMotion ? captured : previous;
            animator.Rebind();
            var origin = !capturedMotion && action == 2 ? comparison.TurnOrigin : start.position;
            transform.SetPositionAndRotation(origin, action == 0 ? start.rotation : Quaternion.identity);
            if (capturedMotion)
                animator.Play(Clips[source, action], 0, 0f);
            else
                comparison.Preview(action == 2, 0f, action == 0);
            animator.Update(0f);
            vrm.Runtime.SpringBone.RestoreInitialTransform();
            elapsed = 0f;
        }

        private void Update()
        {
            if (restartRequested)
            {
                restartRequested = false;
                Restart();
            }
            if (finished) return;
            elapsed += Time.deltaTime;
            if (source >= 2)
            {
                if (action != 0 && animator.GetCurrentAnimatorStateInfo(0).normalizedTime >= 1f)
                    Finish();
                return;
            }

            float duration = GaitComparison.PreviewDuration;
            float fraction = Mathf.Clamp01(elapsed / duration);
            comparison.Preview(action == 2, action == 0 ? 0f : fraction, action == 0);
            if (action != 0 && elapsed >= duration) Finish();
        }

        private void Finish()
        {
            finished = true;
            animator.speed = 0f;
            motor.SetVelocity(Vector3.zero);
        }

        private void LateUpdate()
        {
            if (view == 0) return;
            float angle = view == 1 ? 0f : view == 2 ? -90f : -45f;
            var center = transform.position + Vector3.up * 0.89f;
            var offset = Quaternion.Euler(0f, angle, 0f) * Vector3.forward * 2.9f;
            if (action == 0) offset = start.rotation * offset;
            viewCamera.transform.position = center + offset;
            viewCamera.transform.LookAt(center);
        }

        private void SetView(int next)
        {
            view = next;
            viewCamera.orthographic = view != 0;
            viewCamera.orthographicSize = view == 0 ? 5f : 1.08f;
            viewCamera.cullingMask = view == 0 ? fixedMask : 1 << 31;
            viewCamera.clearFlags = view == 0 ? fixedClear : CameraClearFlags.SolidColor;
            viewCamera.backgroundColor = view == 0 ? fixedBackground : new Color(0.23f, 0.27f, 0.34f);
            if (view == 0)
            {
                viewCamera.transform.SetPositionAndRotation(fixedCamera.position, fixedCamera.rotation);
            }
        }

        private void OnGUI()
        {
            if (button == null)
            {
                font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Arial" }, 16);
                button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 15, alignment = TextAnchor.MiddleCenter };
                label = new GUIStyle(GUI.skin.label) { font = font, fontSize = 16, alignment = TextAnchor.MiddleLeft };
            }
            float scale = Mathf.Clamp(Screen.width / 720f, 0.55f, 1f);
            Matrix4x4 saved = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUI.Box(new Rect(12, 12, 570, 158), GUIContent.none);
            GUI.Label(new Rect(24, 17, 422, 30), Sources[source] + "   /   " + Clips[source, action], label);
            bool replay = GUI.Button(new Rect(453, 17, 115, 28), "다시 보기", button);
            int nextSource = Buttons(Sources, source, 49);
            int nextAction = Buttons(Actions, action, 88);
            int nextView = Buttons(Views, view, 127);
            if (replay || nextSource != source || nextAction != action)
            {
                source = nextSource;
                action = nextAction;
                restartRequested = true;
            }
            if (nextView != view) SetView(nextView);
            GUI.matrix = saved;
        }

        private int Buttons(string[] names, int current, int top)
        {
            float width = 548f / names.Length;
            var color = GUI.backgroundColor;
            for (int i = 0; i < names.Length; i++)
            {
                GUI.backgroundColor = i == current ? new Color(0.25f, 0.78f, 1f) : Color.white;
                if (GUI.Button(new Rect(23 + i * width, top, width - 4, 32), names[i], button))
                    current = i;
            }
            GUI.backgroundColor = color;
            return current;
        }

        private void OnDestroy()
        {
            if (font) Destroy(font);
        }
    }
}
