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
        [SerializeField] private RuntimeAnimatorController contactController;
        [SerializeField] private RuntimeAnimatorController loopController;
        [SerializeField] private bool useStepTurn;

        private static readonly string[] Sources = { "기존 · IK 끔", "기존 · 전체 IK", "ACCAD · 일상", "ACCAD · 일반" };
        private static readonly string[] Actions = { "대기", "직선 걷기", "방향 전환" };
        private static readonly string[] Views = { "Fixed", "정면", "측면", "45°", "후면", "격자 고정" };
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
        private static readonly string[] Modes = { "단일 클립", "출발·정지", "연속 걷기", "10초 이상" };
        private static readonly string[] OriginalModes = { "단일 클립", "대기 → 동작 → 대기", "연속 걷기" };
        private enum Phase { Ready, Moving, Settling }
        private Phase phase;
        private int mode, cycles;
        private bool repeat, paused, slow, contact, hairEnabled = true;
        private bool updateHair;
        private bool improved, hidePanel;
        private bool changeProfile;
        private bool Enhanced => improved && source >= 2;
        private bool finished;
        private float initialTimeScale;
        private FootContactPreview feet;
        private StrideContact stride;
        private WalkTurn walkTurn;
        private WalkTurnSet.Turn passing;
        private int turnStart;
        private KeiPosture posture;
        private HairLimits hairLimits;
        private static readonly string[] TurnStarts = { "서서 바로 턴", "걷다가 턴", "계속 걷기" };
        private static readonly string[] TurnNames = { "좌 90°", "우 90°", "180°" };
        private static readonly string[] TurnClips = { "TurnLeft90", "TurnRight90", "Turn180" };
        private static readonly float[] TurnAngles = { -90f, 90f, -180f };
        private int turnChoice = 2;
        private bool refined = true;
        private static readonly string[] Trials = { "원본", "발 높이", "발 고정", "발목 회전", "양발 간격", "자세", "전체" };
        private static readonly FootCorrections[] TrialFeet =
        {
            FootCorrections.None, FootCorrections.Height, FootCorrections.Lock, FootCorrections.Rotation,
            FootCorrections.Width, FootCorrections.None, FootCorrections.All
        };
        private AnimatorOverrideController calibrated;
        private int trial;
        private bool UseCalibrated => Refined && source == 2 && calibrated && (action != 1 || trial == Trials.Length);
        private bool CompareCasual => Refined && source == 2 && action == 1;
        private bool Refined => useStepTurn && Enhanced && refined;
        private bool WalkTurning => Refined && action == 2 && walkTurn.Turns.Count > 0;
        private HairPreview hair;
        private MotionGrid grid;
        private float fixedSize;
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
            fixedSize = viewCamera.orthographicSize;
            initialTimeScale = Time.timeScale;
            if (contactController) feet = animator.gameObject.AddComponent<FootContactPreview>();
            if (loopController) stride = animator.gameObject.AddComponent<StrideContact>();
            if (useStepTurn)
            {
                calibrated = StrideContact.CalibratedWalk(loopController);
                trial = calibrated ? Trials.Length : 5;
                posture = animator.gameObject.AddComponent<KeiPosture>();
                hairLimits = animator.gameObject.AddComponent<HairLimits>();
                walkTurn = animator.gameObject.AddComponent<WalkTurn>();
            }
            fixedClear = viewCamera.clearFlags;
            fixedBackground = viewCamera.backgroundColor;
            foreach (var renderer in animator.GetComponentsInChildren<Renderer>(true))
                renderer.gameObject.layer = 31;
            comparison.enabled = false;
        }

        private void Start()
        {
            improved = loopController != null;
            if (useStepTurn)
            {
                mode = 2;
                contact = true;
            }
            comparison.Select(2);
            CreatePreview();
            SetView(3);
            Restart();
        }

        private void CreatePreview()
        {
            hair = new HairPreview(vrm, improved);
            var floor = start.position;
            if (loopController && GameObject.Find("floor_low") is GameObject floorObject &&
                floorObject.TryGetComponent<Renderer>(out var floorRenderer))
                floor.y = floorRenderer.bounds.max.y;
            grid = new MotionGrid(floor, loopController);
        }

        private void Restart()
        {
            bool capturedMotion = source >= 2;
            finished = false;
            phase = mode == 0 ? Phase.Moving : Phase.Ready;
            cycles = 0;
            if (feet)
            {
                feet.enabled = capturedMotion && contact && !Enhanced;
                feet.StraightWalk = action == 1;
            }
            if (walkTurn)
            {
                walkTurn.enabled = false;
                posture.enabled = Refined && (!CompareCasual || trial >= 5);
                posture.WalkingBlend = 0f;
                hairLimits.enabled = Refined;
            }
            if (stride)
            {
                stride.enabled = false;
                stride.Corrections = UseCalibrated ? FootCorrections.None :
                    CompareCasual ? TrialFeet[trial] : FootCorrections.All;
                stride.enabled = Enhanced && contact && !WalkTurning && stride.Corrections != FootCorrections.None;
                stride.StraightWalk = action == 1;
                stride.CorrectSoles = CompareCasual;
            }
            hair.SetEnabled(hairEnabled);
            animator.speed = 1f;
            motor.SetVelocity(Vector3.zero);
            motor.enabled = !capturedMotion;
            pose.enabled = source == 1;
            animator.runtimeAnimatorController = UseCalibrated ? calibrated : Enhanced ? loopController :
                capturedMotion ? (contact && contactController ? contactController : captured) : previous;
            rootMotion.enabled = animator.applyRootMotion = capturedMotion;
            animator.Rebind();
            var origin = !capturedMotion && action == 2 ? comparison.TurnOrigin : start.position;
            transform.SetPositionAndRotation(origin, action == 0 ? start.rotation : Quaternion.identity);
            if (capturedMotion)
                animator.Play(WalkTurning ? "Stand" : Clip(mode == 0 ? action : 0), 0, 0f);
            else
                comparison.Preview(action == 2, 0f, action == 0);
            animator.Update(0f);
            if (WalkTurning && mode == 0) BeginTurn();
            vrm.Runtime.SpringBone.RestoreInitialTransform();
            elapsed = 0f;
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
            if (changeProfile)
            {
                hair.SetProfile(improved);
                changeProfile = false;
            }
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
            if (paused || finished) return;
            if (posture)
            {
                float blend = source == 2 && action == 1 && phase == Phase.Moving ? 1f : 0f;
                posture.WalkingBlend = Mathf.MoveTowards(posture.WalkingBlend, blend, Time.deltaTime / 0.25f);
            }
            elapsed += Time.deltaTime;
            if (source >= 2)
            {
                if (WalkTurning) UpdateTurn();
                else if (mode != 0) UpdateSequence();
                else if (action != 0 && animator.GetCurrentAnimatorStateInfo(0).normalizedTime >= 1f)
                    Finish();
                return;
            }

            float duration = GaitComparison.PreviewDuration;
            float fraction = Mathf.Clamp01(elapsed / duration);
            comparison.Preview(action == 2, action == 0 ? 0f : fraction, action == 0);
            if (action != 0 && elapsed >= duration) Finish();
        }

        private void BeginTurn()
        {
            passing = null;
            if (turnStart == 2) animator.CrossFadeInFixedTime("Casual", 0.24f, 0, 0f);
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
            var state = animator.GetCurrentAnimatorStateInfo(0);
            if (passing != null)
                return walkTurn.Complete && !walkTurn.enabled && state.IsName("Casual") && state.normalizedTime > 1.6f;
            if (elapsed < 1.8f) return false;
            foreach (var turn in walkTurn.Turns)
            {
                bool matches = Mathf.Approximately(turn.angle, TurnAngles[turnChoice]) && turn.walkIn >= 0f;
                if (!matches || walkTurn.Wait(turn) > Time.deltaTime) continue;
                walkTurn.Begin(passing = turn);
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
                if (turnStart == 2) animator.CrossFadeInFixedTime("Stand", 0.30f);
                phase = Phase.Settling;
                elapsed = 0f;
            }
            else if (phase == Phase.Settling && repeat && elapsed >= 1.2f)
                Restart();
        }

        private string Clip(int motion)
        {
            return Enhanced && motion == 0 && mode != 0 ? "Stand" : Clips[source, motion];
        }

        private void UpdateSequence()
        {
            if (animator.IsInTransition(0)) return;
            var state = animator.GetCurrentAnimatorStateInfo(0);
            if (phase == Phase.Ready && elapsed >= 0.8f)
            {
                phase = Phase.Moving;
                animator.CrossFadeInFixedTime(Clip(action), 0.24f, 0, 0f);
            }
            else if (phase == Phase.Moving && state.normalizedTime >= ExitTime())
            {
                cycles++;
                if (!Enhanced && mode == 2 && cycles < 2)
                {
                    animator.CrossFadeInFixedTime(Clips[source, action], 0.18f, 0, 0f);
                    return;
                }
                phase = Phase.Settling;
                elapsed = 0f;
                animator.CrossFadeInFixedTime(Clip(0), 0.30f, 0, 0f);
            }
            else if (phase == Phase.Settling && repeat && elapsed >= 1.2f)
            {
                Restart();
            }
        }

        private float ExitTime()
        {
            if (action == 2) return 1f;
            if (!Enhanced) return 0.84f;
            if (mode == 3) return 9.2f;
            return mode == 2 ? 1.84f : 0.84f;
        }

        private void Finish()
        {
            if (repeat)
            {
                Restart();
                return;
            }
            finished = true;
            animator.speed = 0f;
            motor.SetVelocity(Vector3.zero);
        }

        private void LateUpdate()
        {
            if (view == 0) return;
            if (view == 5)
            {
                viewCamera.orthographicSize = mode == 3 ? Mathf.Max(2.1f, 7.2f / viewCamera.aspect)
                    : Mathf.Max(1.55f, 2.15f / viewCamera.aspect);
                return;
            }
            float angle = view switch { 1 => 0f, 2 => -90f, 3 => -45f, _ => 180f };
            var center = transform.position + Vector3.up * 0.89f;
            var offset = Quaternion.Euler(0f, angle, 0f) * Vector3.forward * 2.9f;
            if (action == 0) offset = start.rotation * offset;
            if (loopController) offset.y = 0.38f;
            viewCamera.transform.position = center + offset;
            viewCamera.transform.LookAt(center);
        }

        private void SetView(int next)
        {
            view = next;
            grid.Show(view == 5 || (loopController && view != 0));
            viewCamera.orthographic = view != 0;
            viewCamera.orthographicSize = view == 0 ? fixedSize : view == 5 ? 1.55f : 1.08f;
            viewCamera.cullingMask = view == 0 ? fixedMask : view == 5 || loopController ? (1 << 31) | (1 << 30) : 1 << 31;
            viewCamera.clearFlags = view == 0 ? fixedClear : CameraClearFlags.SolidColor;
            viewCamera.backgroundColor = view == 0 ? fixedBackground : new Color(0.23f, 0.27f, 0.34f);
            if (view == 5)
            {
                var center = start.position + new Vector3(0f, 0.82f, mode == 3 ? 6.3f : 1.15f);
                viewCamera.transform.position = center + new Vector3(-4f, 0.8f, 0f);
                viewCamera.transform.LookAt(center);
            }
            else if (view == 0)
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
            if (hidePanel)
            {
                if (GUI.Button(new Rect(12, 12, 105, 32), "메뉴 표시", button)) hidePanel = false;
                GUI.matrix = saved;
                return;
            }
            GUI.Box(new Rect(12, 12, 570, WalkTurning || CompareCasual ? 313 : loopController ? 275 : 236), GUIContent.none);
            var clip = WalkTurning && phase == Phase.Moving ? $"걸으며 턴 {TurnNames[turnChoice]}" : Clip(phase == Phase.Moving ? action : 0);
            GUI.Label(new Rect(24, 17, 422, 30), Sources[source] + "   /   " + clip, label);
            bool replay = GUI.Button(new Rect(453, 17, 115, 28), "다시 보기", button);
            int nextSource = Buttons(Sources, source, 49);
            int nextAction = Buttons(Actions, action, 88);
            int nextView = Buttons(Views, view, 127);
            bool active = GUI.enabled;
            GUI.enabled = active && nextSource >= 2 && nextAction != 0;
            int nextMode = Buttons(Enhanced ? Modes : OriginalModes, mode, 166);
            GUI.enabled = active;
            if (nextSource < 2 || nextAction == 0) nextMode = 0;
            if (nextMode >= 2 && nextAction == 2 && nextAction != action) nextMode = 1;
            if (nextMode >= 2) nextAction = 1;
            bool nextContact = contact;
            if (CompareCasual)
            {
                int selected = Buttons(Trials, trial, 281);
                if (calibrated)
                {
                    GUI.backgroundColor = UseCalibrated ? Color.cyan : Color.white;
                    if (GUI.Button(new Rect(230, 244, 138, 32), "보행 클립 사본", button))
                        selected = Trials.Length;
                    GUI.backgroundColor = Color.white;
                }
                if (selected != trial)
                {
                    trial = selected;
                    nextContact = true;
                    replay = true;
                }
            }
            GUI.enabled = active && nextSource >= 2 && feet && !(Refined && nextAction == 2);
            string footLabel = Refined && nextAction == 2 ? "발 보정 없음" : contact ? "발 보정 켬" : "발 보정 끔";
            if (CompareCasual && (UseCalibrated || TrialFeet[trial] == FootCorrections.None))
            {
                footLabel = "발 보정 없음";
                GUI.enabled = false;
            }
            if (GUI.Button(new Rect(460, 205, 108, 32), footLabel, button))
                nextContact = !contact;
            GUI.enabled = active;
            if (GUI.Button(new Rect(23, 205, 103, 32), paused ? "재생" : "일시 정지", button))
                paused = !paused;
            if (GUI.Button(new Rect(130, 205, 103, 32), slow ? "0.5배속" : "1배속", button))
                slow = !slow;
            if (GUI.Button(new Rect(237, 205, 107, 32), repeat ? "반복 켬" : "반복 끔", button))
                repeat = !repeat;
            if (GUI.Button(new Rect(348, 205, 108, 32), hairEnabled ? "머리 물리 켬" : "머리 물리 끔", button))
            {
                hairEnabled = !hairEnabled;
                updateHair = true;
            }
            if (loopController)
            {
                GUI.enabled = active && nextSource >= 2;
                string profile = useStepTurn ? (refined ? "케이 개선안" : "StrideReview") :
                    improved ? "개선안 사용 중" : "기존 방식 사용 중";
                if (GUI.Button(new Rect(23, 244, 200, 32), profile, button))
                {
                    if (useStepTurn) refined = !refined;
                    else
                    {
                        improved = !improved;
                        if (!improved && nextMode == 3) nextMode = 2;
                        changeProfile = true;
                    }
                    replay = true;
                }
                if (WalkTurning && nextAction == 2 && nextSource >= 2)
                {
                    if (GUI.Button(new Rect(23, 281, 200, 32), TurnStarts[turnStart], button))
                    {
                        turnStart = (turnStart + 1) % TurnStarts.Length;
                        replay = true;
                    }
                    for (int i = 0; i < TurnNames.Length; i++)
                    {
                        GUI.backgroundColor = i == turnChoice ? Color.cyan : Color.white;
                        if (GUI.Button(new Rect(230 + i * 76, 244, 72, 32), TurnNames[i], button))
                        {
                            turnChoice = i;
                            replay = true;
                        }
                    }
                    GUI.backgroundColor = Color.white;
                }
                GUI.enabled = active;
                if (GUI.Button(new Rect(460, 244, 108, 32), "메뉴 숨기기", button)) hidePanel = true;
            }
            if (replay || nextSource != source || nextAction != action || mode != nextMode || contact != nextContact)
            {
                mode = nextMode;
                contact = nextContact;
                paused = false;
                source = nextSource;
                action = nextAction;
                restartRequested = true;
            }
            if (nextView != view || (restartRequested && view == 5)) SetView(nextView);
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
            Time.timeScale = initialTimeScale;
            if (font) Destroy(font);
            if (calibrated) Destroy(calibrated);
        }

        private void OnDisable()
        {
            grid?.Dispose();
            grid = null;
            hair = null;
        }
    }
}
