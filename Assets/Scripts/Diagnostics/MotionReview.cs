using PersonalAI.Character;
using UnityEngine;
using UniVRM10;

namespace PersonalAI.Diagnostics
{
    // Plays Kei's walk and turns on a 25 cm grid.
    [DefaultExecutionOrder(-30)]
    [RequireComponent(typeof(CharacterMotor))]
    public sealed class MotionReview : MonoBehaviour
    {
        [SerializeField] private RuntimeAnimatorController controller;
        [SerializeField] private Camera viewCamera;

        private const int Idle = 0, Walk = 1, Turn = 2;
        private const int GridView = 5;
        private static readonly string[] Actions = { "대기", "직선 걷기", "방향 전환" };
        private static readonly string[] Views = { "Fixed", "정면", "측면", "45°", "후면", "격자 고정" };
        private static readonly string[] Modes = { "출발·정지", "연속 걷기", "10초 이상" };
        // Walk loops to play before the last steps begin.
        private static readonly float[] ExitTimes = { 0f, 1.9f, 8f };
        private static readonly string[] TurnStarts = { "서서 바로 턴", "걷다가 턴", "계속 걷기", "제자리 턴" };
        private static readonly string[] TurnNames = { "좌 90°", "우 90°", "180°" };
        private static readonly string[] TurnClips = { "TurnLeft90", "TurnRight90", "Turn180" };
        private static readonly float[] TurnAngles = { -90f, 90f, -180f };

        private enum Phase { Ready, Moving, Settling }
        private Phase phase;
        private int action = Walk, mode = 1, view;
        private int turnStart, turnChoice = 2;
        private WalkTurnSet.Turn passing;
        private bool ending;
        private float elapsed;
        private bool repeat, paused, slow, hidePanel, restartRequested;
        private bool hairEnabled = true, updateHair;
        private Animator animator;
        private Vrm10Instance vrm;
        private WalkTurn walkTurn;
        private KeiPosture posture;
        private HairPreview hair;
        private MotionGrid grid;
        private Pose start, fixedCamera;
        private int fixedMask;
        private CameraClearFlags fixedClear;
        private Color fixedBackground;
        private float fixedSize;
        private float initialTimeScale;
        private GUIStyle button, label;
        private Font font;

        private void Awake()
        {
            vrm = GetComponentInChildren<Vrm10Instance>();
            animator = vrm.GetComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = true;
            posture = animator.gameObject.AddComponent<KeiPosture>();
            animator.gameObject.AddComponent<HairLimits>();
            walkTurn = animator.gameObject.AddComponent<WalkTurn>();
            start = new Pose(transform.position, transform.rotation);
            fixedCamera = new Pose(viewCamera.transform.position, viewCamera.transform.rotation);
            fixedMask = viewCamera.cullingMask;
            fixedSize = viewCamera.orthographicSize;
            fixedClear = viewCamera.clearFlags;
            fixedBackground = viewCamera.backgroundColor;
            initialTimeScale = Time.timeScale;
            foreach (var renderer in animator.GetComponentsInChildren<Renderer>(true))
                renderer.gameObject.layer = 31;
        }

        private void Start()
        {
            CreatePreview();
            SetView(3);
            Restart();
        }

        private void CreatePreview()
        {
            hair = new HairPreview(vrm);
            var floor = start.position;
            if (GameObject.Find("floor_low") is GameObject floorObject &&
                floorObject.TryGetComponent<Renderer>(out var floorRenderer))
                floor.y = floorRenderer.bounds.max.y;
            grid = new MotionGrid(floor);
        }

        private void Restart()
        {
            phase = Phase.Ready;
            elapsed = 0f;
            walkTurn.Cancel();
            posture.WalkingBlend = 0f;
            hair.SetEnabled(hairEnabled);
            animator.speed = 1f;
            animator.Rebind();
            transform.SetPositionAndRotation(start.position, action == Idle ? start.rotation : Quaternion.identity);
            animator.Play("Stand", 0, 0f);
            animator.Update(0f);
            vrm.Runtime.SpringBone.RestoreInitialTransform();
        }

        private void Update()
        {
            if (hair == null)
            {
                CreatePreview();
                SetView(view);
                Restart();
            }
            float speed = paused ? 0f : initialTimeScale * (slow ? 0.5f : 1f);
            if (Time.timeScale != speed) Time.timeScale = speed;
            vrm.UpdateType = paused ? Vrm10Instance.UpdateTypes.None : Vrm10Instance.UpdateTypes.LateUpdate;
            if (updateHair)
            {
                hair.SetEnabled(hairEnabled);
                updateHair = false;
            }
            if (restartRequested)
            {
                restartRequested = false;
                Restart();
            }
            if (paused) return;
            float blend = action == Walk && phase == Phase.Moving ? 1f : 0f;
            posture.WalkingBlend = Mathf.MoveTowards(posture.WalkingBlend, blend, Time.deltaTime / 0.25f);
            elapsed += Time.deltaTime;
            if (action == Walk) UpdateWalk();
            else if (action == Turn) UpdateTurn();
        }

        private void UpdateWalk()
        {
            if (phase == Phase.Ready && elapsed >= 0.8f)
            {
                phase = Phase.Moving;
                ending = mode == 0;
                BeginStep(ending ? "MediumWalk" : "Start");
            }
            else if (phase == Phase.Moving && Stopped(ExitTimes[mode]))
            {
                phase = Phase.Settling;
                elapsed = 0f;
            }
            else if (phase == Phase.Settling && repeat && elapsed >= 1.2f)
                Restart();
        }

        private void BeginStep(string state)
        {
            foreach (var step in walkTurn.Steps)
                if (step.state == state) walkTurn.Begin(step, step.natural);
        }

        // Takes the last steps on the next matching step once enough loops have played.
        private bool Stopped(float loops)
        {
            if (ending) return walkTurn.Complete && !walkTurn.enabled;
            if (!walkTurn.InLoop || animator.GetCurrentAnimatorStateInfo(0).normalizedTime < loops) return false;
            foreach (var step in walkTurn.Steps)
            {
                if (!step.state.StartsWith("Stop") || walkTurn.Wait(step) > Time.deltaTime) continue;
                walkTurn.Begin(step, step.natural);
                ending = true;
                break;
            }
            return false;
        }

        private void UpdateTurn()
        {
            if (phase == Phase.Ready && elapsed >= 0.8f)
            {
                phase = Phase.Moving;
                elapsed = 0f;
                BeginTurn();
            }
            else if (phase == Phase.Moving && (turnStart == 2 ? PassedTurn() : walkTurn.Complete))
            {
                phase = Phase.Settling;
                elapsed = 0f;
            }
            else if (phase == Phase.Settling && repeat && elapsed >= 1.2f)
                Restart();
        }

        private void BeginTurn()
        {
            passing = null;
            ending = false;
            if (turnStart == 2) BeginStep("Start");
            else if (turnStart == 3 && walkTurn.Pivot(TurnAngles[turnChoice], 1f) is WalkTurnSet.Turn pivot) walkTurn.BeginPivot(pivot, 1f);
            else walkTurn.Begin(FindTurn((turnStart == 1 ? "Walk" : "") + TurnClips[turnChoice]));
        }

        private WalkTurnSet.Turn FindTurn(string state)
        {
            foreach (var turn in walkTurn.Turns)
                if (turn.state == state) return turn;
            return null;
        }

        // Walk one cycle, turn on the matching step and walk another cycle before stopping.
        private bool PassedTurn()
        {
            if (passing != null) return Stopped(0.9f);
            if (elapsed < 1.8f || !walkTurn.InLoop) return false;
            foreach (var turn in walkTurn.Turns)
            {
                bool matches = Mathf.Approximately(turn.angle, TurnAngles[turnChoice]) && turn.walkIn >= 0f;
                if (!matches || walkTurn.Wait(turn) > Time.deltaTime) continue;
                walkTurn.Begin(passing = turn);
                break;
            }
            return false;
        }

        private void LateUpdate()
        {
            if (view == 0) return;
            if (view == GridView)
            {
                viewCamera.orthographicSize = LongWalk ? Mathf.Max(2.1f, 7.2f / viewCamera.aspect)
                    : Mathf.Max(1.55f, 2.15f / viewCamera.aspect);
                return;
            }
            float angle = view switch { 1 => 0f, 2 => -90f, 3 => -45f, _ => 180f };
            var center = transform.position + Vector3.up * 0.89f;
            var offset = Quaternion.Euler(0f, angle, 0f) * Vector3.forward * 2.9f;
            if (action == Idle) offset = start.rotation * offset;
            offset.y = 0.38f;
            viewCamera.transform.position = center + offset;
            viewCamera.transform.LookAt(center);
        }

        private bool LongWalk => action == Walk && mode == 2;

        private void SetView(int next)
        {
            view = next;
            grid.Show(view != 0);
            viewCamera.orthographic = view != 0;
            viewCamera.orthographicSize = view == 0 ? fixedSize : view == GridView ? 1.55f : 1.08f;
            viewCamera.cullingMask = view == 0 ? fixedMask : (1 << 31) | (1 << 30);
            viewCamera.clearFlags = view == 0 ? fixedClear : CameraClearFlags.SolidColor;
            viewCamera.backgroundColor = view == 0 ? fixedBackground : new Color(0.23f, 0.27f, 0.34f);
            if (view == GridView)
            {
                var center = start.position + new Vector3(0f, 0.82f, LongWalk ? 6.3f : 1.15f);
                viewCamera.transform.position = center + new Vector3(-4f, 0.8f, 0f);
                viewCamera.transform.LookAt(center);
            }
            else if (view == 0)
                viewCamera.transform.SetPositionAndRotation(fixedCamera.position, fixedCamera.rotation);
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
            var saved = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            if (hidePanel)
            {
                if (GUI.Button(new Rect(12, 12, 105, 32), "메뉴 표시", button)) hidePanel = false;
                GUI.matrix = saved;
                return;
            }
            GUI.Box(new Rect(12, 12, 570, 235), GUIContent.none);
            string playing = phase != Phase.Moving ? "대기" : action == Turn ? $"걸으며 턴 {TurnNames[turnChoice]}" : "걷기";
            GUI.Label(new Rect(24, 17, 422, 30), playing, label);
            bool restart = GUI.Button(new Rect(453, 17, 115, 28), "다시 보기", button);
            int nextAction = Buttons(Actions, action, 49);
            // The turn clips are local assets, so there may be none.
            if (nextAction == Turn && walkTurn.Turns.Count == 0) nextAction = action;
            int nextView = Buttons(Views, view, 88);
            if (nextAction == Walk)
            {
                int nextMode = Buttons(Modes, mode, 127);
                restart |= nextMode != mode;
                mode = nextMode;
            }
            else if (nextAction == Turn)
            {
                int nextChoice = Buttons(TurnNames, turnChoice, 127, 230f);
                restart |= nextChoice != turnChoice;
                turnChoice = nextChoice;
                if (GUI.Button(new Rect(23, 127, 200, 32), TurnStarts[turnStart], button))
                {
                    turnStart = (turnStart + 1) % TurnStarts.Length;
                    restart = true;
                }
            }
            if (GUI.Button(new Rect(23, 166, 133, 32), paused ? "재생" : "일시 정지", button))
                paused = !paused;
            if (GUI.Button(new Rect(160, 166, 133, 32), slow ? "0.5배속" : "1배속", button))
                slow = !slow;
            if (GUI.Button(new Rect(297, 166, 133, 32), repeat ? "반복 켬" : "반복 끔", button))
                repeat = !repeat;
            if (GUI.Button(new Rect(434, 166, 134, 32), hairEnabled ? "머리 물리 켬" : "머리 물리 끔", button))
            {
                hairEnabled = !hairEnabled;
                updateHair = true;
            }
            if (GUI.Button(new Rect(434, 205, 134, 32), "메뉴 숨기기", button)) hidePanel = true;
            if (restart || nextAction != action)
            {
                action = nextAction;
                paused = false;
                restartRequested = true;
            }
            if (nextView != view || (restartRequested && view == GridView)) SetView(nextView);
            GUI.matrix = saved;
        }

        private int Buttons(string[] names, int current, int top, float left = 23f)
        {
            float width = (571f - left) / names.Length;
            var color = GUI.backgroundColor;
            for (int i = 0; i < names.Length; i++)
            {
                GUI.backgroundColor = i == current ? new Color(0.25f, 0.78f, 1f) : Color.white;
                if (GUI.Button(new Rect(left + i * width, top, width - 4, 32), names[i], button))
                    current = i;
            }
            GUI.backgroundColor = color;
            return current;
        }

        private void OnDestroy()
        {
            Time.timeScale = initialTimeScale;
            if (font) Destroy(font);
        }

        private void OnDisable()
        {
            grid?.Dispose();
            grid = null;
            hair = null;
        }
    }
}
