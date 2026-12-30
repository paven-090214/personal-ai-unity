using System.Collections.Generic;
using PersonalAI.Actions;
using PersonalAI.Bridge;
using PersonalAI.Character;
using PersonalAI.Interactions;
using PersonalAI.Observation;
using PersonalAI.World;
using UnityEngine;

namespace PersonalAI.Diagnostics
{
    public sealed class OfficeWalk : MonoBehaviour
    {
        [SerializeField] private OfficeLocomotion actor;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private Transform[] destinations;
        [SerializeField] private LayerMask floor;
        // Shows the room. The views for checking the walk below take the camera over from it.
        private ObserverCamera observer;
        private Pose origin;
        private bool showPath;
        private float PanelHeight => (actions && Seat.All.Count > 0 ? 224f : 188f) + (view == ContactView ? 26f : 0f) + (CanLook ? 30f + Rows(sights.Count + 2) * 34f : 0f) +
            (hands && Grabbable.All.Count > 0 ? (actions.Holding ? Rows(places.Count, PlacesPerRow) : Rows(Grabbable.All.Count)) * 34f : 0f) + (HasBook ? 34f : 0f) + (HasComputer ? 34f : 0f);
        private const int PerRow = 4, PlacesPerRow = 3;
        private bool HasBook => hands && actions.Holding && actions.Holding.GetComponent<Book>();
        private bool HasComputer => desk && computers.Count > 0 && actions.Posture == Posture.Sitting && !actions.Holding;
        private bool CanLook => actions && sights.Count > 0;
        // Only in rooms with a registered seat.
        private ActionExecutor actions;
        private int requests;
        private string refusal;
        // Everything registered that is not a seat or a place to put things.
        private readonly List<SceneObject> sights = new List<SceneObject>();
        private readonly List<RestPlace> places = new List<RestPlace>();
        private HandMotion hands;
        private DeskMotion desk;
        private readonly List<Computer> computers = new List<Computer>();
        private string lookProblem;
        // What an AI is told about the room, as a list that can be read here. It is asked for again after this many seconds.
        private const float StateTime = 0.5f;
        private WorldObserver world;
        private bool showState;
        private AgentLink link;
        private string stateText;
        private float stateAge;
        private Vector2 stateScroll;
        private Rect StateArea => new Rect(Screen.width - 442f, 56f, 430f, Mathf.Min(520f, Screen.height - 68f));
        private const int FaceView = 5;
        private int fixedMask;
        private float fixedSize;
        private CameraClearFlags fixedClear;
        private Color fixedBackground;
        // Looks at the hips from the side and shows how the skin lies on the seat.
        private const int ContactView = 4;
        private SeatContact contact;
        private int view;
        private GUIStyle button;
        private GUIStyle label;
        private Font font;
        private bool hidden;
        private MotionGrid grid;
        private Quaternion followHeading;

        private void Start()
        {
            origin = new Pose(actor.Position, actor.transform.rotation);
            observer = viewCamera.GetComponent<ObserverCamera>();
            actions = actor.GetComponentInParent<ActionExecutor>();
            if (actions)
            {
                actions.Completed += Report;
                actions.Interrupted += Report;
                foreach (var item in SceneObject.All)
                    if (item is RestPlace place) places.Add(place);
                    else if (item is Computer computer) computers.Add(computer);
                    else if (!(item is Seat)) sights.Add(item);
                hands = actor.GetComponent<HandMotion>();
                desk = actor.GetComponent<DeskMotion>();
                world = new WorldObserver(actions);
                link = actions.GetComponent<AgentLink>();
            }
            fixedMask = viewCamera.cullingMask;
            fixedSize = viewCamera.orthographicSize;
            fixedClear = viewCamera.clearFlags;
            fixedBackground = viewCamera.backgroundColor;
            grid = new MotionGrid(actor.Position);
            foreach (var renderer in actor.GetComponentsInChildren<Renderer>())
                renderer.gameObject.layer = 31;
            new HairPreview(actor.GetComponent<UniVRM10.Vrm10Instance>());
            actor.MoveTo(destinations[0].position);
        }

        private void Report(ActionResult result)
        {
            if (result.Type.StartsWith("look")) lookProblem = result.Reason;
            else refusal = result.Reason;
        }

        private void Update()
        {
            if (!showState || (stateAge += Time.unscaledDeltaTime) < StateTime) return;
            stateAge = 0f;
            stateText = StateText(world.Look());
        }

        private void LateUpdate()
        {
            if (view == 0) return;
            if (view == FaceView)
            {
                // Stays in front of the body, so one can see the eyes and the head move against it.
                followHeading = Quaternion.Slerp(followHeading, actor.transform.rotation, 1f - Mathf.Exp(-Time.deltaTime * 9f));
                var face = actor.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head).position + Vector3.up * 0.06f;
                viewCamera.orthographicSize = Mathf.Max(0.27f, 0.25f / viewCamera.aspect);
                viewCamera.transform.position = face + followHeading * Vector3.forward * 2f;
                viewCamera.transform.LookAt(face);
                return;
            }
            if (view == ContactView)
            {
                // Only Kei and the furniture she uses are drawn, on a dark background.
                float right = contact.Seat && contact.Seat.Space.left > contact.Seat.Space.right ? -1f : 1f;
                viewCamera.orthographicSize = Mathf.Max(0.5f, 0.6f / viewCamera.aspect);
                viewCamera.transform.position = contact.HipBone + actor.transform.rotation * new Vector3(right * 2f, 0.12f, 0.1f);
                viewCamera.transform.LookAt(contact.HipBone);
                return;
            }
            var center = actor.Position + Vector3.up * 0.89f;
            followHeading = Quaternion.Slerp(followHeading, actor.transform.rotation, 1f - Mathf.Exp(-Time.deltaTime * 9f));
            viewCamera.orthographicSize = Mathf.Max(1.12f, 1.05f / viewCamera.aspect);
            var direction = view == 1 ? Vector3.forward : view == 2 ? Vector3.left : new Vector3(-1f, 0f, 1f).normalized;
            var offset = followHeading * direction;
            viewCamera.transform.position = center + offset * 2.9f + Vector3.up * 0.38f;
            viewCamera.transform.LookAt(center);
        }

        private void SetView(int next)
        {
            view = next;
            observer.enabled = view == 0;
            followHeading = actor.transform.rotation;
            if (view == ContactView && !contact) contact = actor.gameObject.AddComponent<SeatContact>();
            if (contact) contact.enabled = contact.Shown = view == ContactView;
            viewCamera.clearFlags = view == ContactView ? CameraClearFlags.SolidColor : fixedClear;
            viewCamera.backgroundColor = view == ContactView ? new Color(0.12f, 0.14f, 0.18f) : fixedBackground;
            grid.Show(view != 0 && view != ContactView);
            viewCamera.orthographic = view != 0;
            viewCamera.orthographicSize = view == 0 ? fixedSize : 1.08f;
            viewCamera.cullingMask = view == 0 ? fixedMask : (1 << 31) | (1 << 30);
        }

        private void DrawPath()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (actor.State != MoveState.Starting && actor.State != MoveState.Moving) return;
            var previous = viewCamera.WorldToScreenPoint(actor.Position);
            var matrix = GUI.matrix;
            var color = GUI.color;
            GUI.color = Color.cyan;
            for (int i = actor.NextPoint; i < actor.Path.Count; i++)
            {
                var point = viewCamera.WorldToScreenPoint(actor.Path[i]);
                if (point.z > 0f && previous.z > 0f)
                {
                    var start = new Vector2(previous.x, Screen.height - previous.y);
                    var segment = new Vector2(point.x - previous.x, previous.y - point.y);
                    GUIUtility.RotateAroundPivot(Mathf.Atan2(segment.y, segment.x) * Mathf.Rad2Deg, start);
                    GUI.DrawTexture(new Rect(start.x, start.y - 1f, segment.magnitude, 3f), Texture2D.whiteTexture);
                    GUI.matrix = matrix;
                }
                previous = point;
            }
            GUI.color = color;
        }

        private string FailureText()
        {
            return actor.Failure switch
            {
                "OutsideTolerance" => "도착 오차 초과",
                "WrongHeading" => "도착 방향 맞추기 실패",
                "Blocked" => actor.BlockReason switch
                {
                    "RepeatedTurn" => "경로 차단 · 같은 위치에서 회전 반복",
                    "StopBoundary" => "경로 차단 · 감속 중 경계 접촉",
                    "NoProgress" => "중단 · 3초 동안 움직이지 못함",
                    _ => "경로 차단 · 통행 경계"
                },
                _ => "도달 불가 · 경로 없음"
            };
        }

        private void SeatButtons()
        {
            GUILayout.BeginHorizontal();
            string id = "manual-" + requests;
            GUI.enabled = !actions.Busy && !actions.Reading && !actions.Using;
            if (actions.Posture == Posture.Sitting)
            {
                if (GUILayout.Button("일어나기", button, GUILayout.Height(30))) Asked(actions.Stand(id));
            }
            else
                foreach (var seat in Seat.All)
                    if (GUILayout.Button(seat.Label + "에 앉기", button, GUILayout.Height(30))) Asked(actions.Sit(id, seat.Id));
            GUI.enabled = true;
            if (GUILayout.Button(view == ContactView ? "접촉 끄기" : "접촉 보기", button, GUILayout.Height(30))) SetView(view == ContactView ? 0 : ContactView);
            GUILayout.EndHorizontal();
        }

        private static int Rows(int buttons, int perRow = PerRow) => (buttons + perRow - 1) / perRow;

        // Begins a new line of buttons when the last one is full.
        private bool Next(ref int count, string text, int perRow = PerRow)
        {
            if (count > 0 && count % perRow == 0)
            {
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
            }
            count++;
            return GUILayout.Button(text, button, GUILayout.Height(30));
        }

        private void LookButtons()
        {
            GUILayout.BeginHorizontal();
            string id = "look-" + requests;
            int count = 0;
            foreach (var item in sights)
                if (Next(ref count, item ? item.Label + " 보기" : "-") && item) AskedToLook(actions.LookAt(id, item.Id));
            if (Next(ref count, "앞 보기")) AskedToLook(actions.LookAhead(id));
            if (Next(ref count, "얼굴")) SetView(view == FaceView ? 0 : FaceView);
            GUILayout.EndHorizontal();
        }

        private void HandButtons()
        {
            GUILayout.BeginHorizontal();
            GUI.enabled = !actions.Busy;
            string id = "hand-" + requests;
            int count = 0;
            if (actions.Holding)
            {
                foreach (var place in places)
                    if (Next(ref count, place ? place.Label + "에 놓기" : "-", PlacesPerRow) && place) Asked(actions.Place(id, place.Id));
            }
            else
                foreach (var item in Grabbable.All)
                    if (Next(ref count, item.Label + " 집기")) Asked(actions.PickUp(id, item.Id));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private void BookButtons()
        {
            GUILayout.BeginHorizontal();
            string id = "book-" + requests;
            bool sitting = actions.Posture == Posture.Sitting && !actions.Busy;
            GUI.enabled = sitting && !actions.Reading;
            if (GUILayout.Button("책 읽기", button, GUILayout.Height(30))) Asked(actions.Read(id));
            GUI.enabled = sitting && actions.Reading;
            if (GUILayout.Button("책장 넘기기", button, GUILayout.Height(30))) Asked(actions.TurnPage(id));
            if (GUILayout.Button("책 덮기", button, GUILayout.Height(30))) Asked(actions.CloseBook(id));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private void DeskButtons()
        {
            GUILayout.BeginHorizontal();
            string id = "desk-" + requests;
            bool sitting = actions.Posture == Posture.Sitting && !actions.Busy;
            GUI.enabled = sitting && !actions.Using;
            foreach (var item in computers)
                if (item && GUILayout.Button(item.Label + " 쓰기", button, GUILayout.Height(30))) Asked(actions.UseComputer(id, item.Id));
            GUI.enabled = sitting && actions.Using;
            if (GUILayout.Button("타자", button, GUILayout.Height(30))) Asked(actions.Type(id, 40));
            if (GUILayout.Button("클릭", button, GUILayout.Height(30))) Asked(actions.ClickMouse(id));
            if (GUILayout.Button("그만 쓰기", button, GUILayout.Height(30))) Asked(actions.LeaveComputer(id));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private void AskedToLook(ActionResult answer)
        {
            requests++;
            lookProblem = answer.Reason;
        }

        private string LookText()
        {
            string problem = lookProblem switch
            {
                null or "Replaced" or "NotLooking" => null,
                "OutOfReach" => "볼 수 없음 · 고개가 닿지 않는 방향",
                "LookTimeout" => "볼 수 없음 · 눈이 대상에 닿지 않음",
                "WaitTimeout" => "그만둠 · 다른 행동을 하느라 보지 못함",
                "ObjectGone" => "그만 봄 · 대상이 없어짐",
                "MotionMissing" => "볼 수 없음 · 시선 제어가 없음",
                _ => "볼 수 없음 · " + lookProblem
            };
            if (problem != null) return problem;
            if (!actions.LookTarget) return "시선 · 앞";
            return $"시선 · {actions.LookTarget.Label}" + actions.LookState switch
            {
                LookState.Moving => "(으)로 옮기는 중",
                LookState.OutOfReach => " (지금은 뒤쪽이라 앞을 봄)",
                _ => ""
            };
        }

        private string ContactText()
        {
            var buttocks = contact.Buttocks;
            if (!buttocks.Measured) return "좌면 접촉 · 앉으면 측정합니다";
            string body = buttocks.Gap > SeatContact.Touch ? $"엉덩이 뜸 {buttocks.Lift * 1000f:F1}mm" : $"엉덩이 눌림 {buttocks.Depth * 1000f:F1}mm";
            return $"{body} · {buttocks.Area * 10000f:F0}cm² · 신발 {Mathf.Min(contact.LeftSole, contact.RightSole) * 1000f:F1}mm";
        }

        private void Asked(ActionResult answer)
        {
            requests++;
            refusal = answer.Reason;
        }

        private string SeatText()
        {
            if (!actions) return null;
            if (refusal != null && !actor.Active)
                return refusal switch
                {
                    "Unreachable" => "앉을 수 없음 · 가는 길이 없음",
                    "NoRoomAtSeat" => "앉을 수 없음 · 앞에 설 자리가 없음",
                    "NoRoomToStand" => "일어날 수 없음 · 앞이 막혀 있음",
                    "SeatTaken" => "앉을 수 없음 · 사용 중",
                    "SeatBlocked" => "앉을 수 없음 · 자리 앞이 막혀 있음",
                    "SeatMoved" => "그만둠 · 가구가 움직임",
                    "SeatGone" => "그만둠 · 가구가 없어짐",
                    "MotionMissing" => "실행하지 못함 · 필요한 동작이 없음",
                    "OutOfReach" => "할 수 없음 · 손이 닿지 않음",
                    "NotReached" => "그만둠 · 손이 물건에 닿지 않음",
                    "NotHeld" => "그만둠 · 손가락이 물건을 잡지 못함",
                    "PathBlocked" => "할 수 없음 · 팔이 지나갈 자리가 없음",
                    "ObjectTaken" => "집을 수 없음 · 사용 중",
                    "ObjectMoved" => "그만둠 · 물건이 움직임",
                    "ObjectGone" => "그만둠 · 물건이 없어짐",
                    "PlaceBlocked" => "놓을 수 없음 · 자리에 다른 물건이 있음",
                    "UnsuitablePlace" => "놓을 수 없음 · 자리가 좁거나 기울어짐",
                    "PlaceMoved" or "PlaceGone" => "그만둠 · 놓을 자리가 바뀜",
                    "HandsFull" => "할 수 없음 · 이미 들고 있음",
                    "NotStanding" => "할 수 없음 · 먼저 일어나기",
                    "NotSitting" => "할 수 없음 · 먼저 앉기",
                    "LookingAway" => "그만둠 · 다른 곳을 보고 있었음",
                    "NotReadable" => "읽을 수 없음 · 펼칠 수 없는 물건",
                    "LastPage" => "넘길 수 없음 · 마지막 장",
                    "Reading" => "할 수 없음 · 먼저 책 덮기",
                    "SeatFixed" => "쓸 수 없음 · 바퀴 달린 의자가 아님",
                    "NoWayToDesk" => "쓸 수 없음 · 의자가 책상으로 갈 자리가 없음",
                    "UsingComputer" => "할 수 없음 · 먼저 컴퓨터 그만 쓰기",
                    "ComputerGone" => "그만둠 · 컴퓨터가 없어짐",
                    "ComputerMoved" => "그만둠 · 컴퓨터가 움직임",
                    "MotionTimeout" => "그만둠 · 동작이 끝나지 않음",
                    "UnsuitableSeat" => "할 수 없음 · 자리의 높이가 맞지 않음",
                    "Cancelled" or "Replaced" => null,
                    _ => "실행하지 못함 · " + refusal
                };
            if (hands && hands.Reading) return hands.BookStage switch
            {
                BookStage.Opening => "책을 펴는 중",
                BookStage.Turning => "책장을 넘기는 중",
                BookStage.Shutting => "책을 덮는 중",
                _ => "책을 읽는 중"
            };
            if (desk && desk.Active) return desk.Stage switch
            {
                DeskStage.Coming => "책상으로 가는 중",
                DeskStage.Working => desk.KeysLeft > 0 ? "타자 치는 중" : desk.Clicking ? "마우스 쓰는 중" : "컴퓨터 쓰는 중",
                _ => "책상에서 나오는 중"
            };
            if (actions.Posture == Posture.Sitting) return actions.Busy ? "일어나는 중" : "앉아 있음 · 걸으려면 먼저 일어나기";
            if (hands && hands.Moving) return hands.Stage switch
            {
                HandStage.Lowering or HandStage.Releasing => "내려놓는 중",
                HandStage.Withdrawing => "손을 거두는 중",
                _ => "집는 중"
            };
            return actions.Busy && !actor.Active ? "앉는 중" : null;
        }

        private static string StateText(WorldState state)
        {
            string Can(List<Affordance> all) => string.Join(", ", all.FindAll(one => one.Possible).ConvertAll(one => one.Type));
            string Named(string id) => id == null ? "-" : state.Find(id)?.Label ?? id;
            var kei = state.Character;
            var text = new System.Text.StringBuilder();
            text.AppendLine($"상태 {state.Revision} · {kei.Posture}{(kei.Moving ? " · moving" : null)}{(kei.Busy ? " · busy" : null)}");
            text.AppendLine($"행동 {(kei.Action.HasValue ? kei.Action.Value.Type : "-")} · 자리 {Named(kei.SeatId)} · 든 것 {Named(kei.HoldingId)}");
            text.AppendLine($"할 수 있는 것: {Can(kei.Affordances)}");
            foreach (var item in state.Objects)
            {
                text.Append($"\n{item.Label} ({item.Kind}) {item.Distance:F1}m");
                if (item.State != null) text.Append(" · " + item.State);
                if (item.PlaceId != null) text.Append(" · " + Named(item.PlaceId));
                if (item.Items != null && item.Items.Count > 0) text.Append(" · " + string.Join(", ", item.Items.ConvertAll(Named)));
                if (item.On == true) text.Append(" · on");
                if (item.Open == true) text.Append($" · open {item.Page}/{item.Leaves}");
                text.Append("\n    " + Can(item.Affordances));
            }
            if (state.Ended.Count > 0) text.Append("\n");
            foreach (var one in state.Ended)
                text.Append($"\n{one.Result.ActionId} {one.Result.Type} {one.Result.Status} {one.Result.Reason}{(one.Over.HasValue ? " → " + one.Over.Value.Reason : null)}");
            return text.ToString();
        }

        private string LinkText() => !link || !link.isActiveAndEnabled ? "AI 연결 · 꺼짐" : link.Port == 0 ? $"AI 연결 · 포트를 열지 못함 ({link.Problem})" :
            $"AI 연결 · 포트 {link.Port} · {(link.Clients > 0 ? link.Clients + "개 접속 중" : "기다리는 중")}";

        private void StatePanel()
        {
            GUILayout.BeginArea(StateArea, GUI.skin.box);
            stateScroll = GUILayout.BeginScrollView(stateScroll);
            GUILayout.Label(LinkText(), label);
            GUILayout.Label(stateText, label);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void OnGUI()
        {
            if (button == null)
            {
                font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Arial" }, 15);
                button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 15 };
                label = new GUIStyle(GUI.skin.label) { font = font, fontSize = 15 };
            }
            if (showPath) DrawPath();
            if (showState) StatePanel();
            if (hidden)
            {
                if (GUI.Button(new Rect(12, 12, 80, 30), "메뉴", button)) hidden = false;
                return;
            }
            GUILayout.BeginArea(new Rect(12, 12, 392, PanelHeight), GUI.skin.box);
            GUILayout.BeginHorizontal();
            foreach (var point in destinations)
                if (GUILayout.Button(point.name, button, GUILayout.Height(30)))
                    actor.MoveTo(point.position);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("취소", button, GUILayout.Height(30))) {
                if (!actions || !actions.Cancel()) actor.Cancel();
            }
            GUI.enabled = !actor.Active;
            if (GUILayout.Button("좌 90°", button, GUILayout.Height(30))) actor.Turn(-90f);
            if (GUILayout.Button("우 90°", button, GUILayout.Height(30))) actor.Turn(90f);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("방 보기", button, GUILayout.Height(30))) SetView(0);
            if (GUILayout.Button("정면", button, GUILayout.Height(30))) SetView(1);
            if (GUILayout.Button("측면", button, GUILayout.Height(30))) SetView(2);
            if (GUILayout.Button("전신 추적", button, GUILayout.Height(30))) SetView(3);
            if (GUILayout.Button("숨기기", button, GUILayout.Height(30))) hidden = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(showPath ? "경로 끄기" : "경로 표시", button, GUILayout.Height(28))) showPath = !showPath;
            GUI.enabled = !actor.Active;
            if (GUILayout.Button("시작 위치", button, GUILayout.Height(28))) actor.ResetPreview(origin);
            GUI.enabled = true;
            if (world != null && GUILayout.Button(showState ? "상태 끄기" : "상태 보기", button, GUILayout.Height(28)))
            {
                showState = !showState;
                stateAge = StateTime;
            }
            GUILayout.EndHorizontal();
            if (actions && Seat.All.Count > 0) SeatButtons();
            if (hands && Grabbable.All.Count > 0) HandButtons();
            if (HasBook) BookButtons();
            if (HasComputer) DeskButtons();
            if (CanLook) LookButtons();
            string status = SeatText() ?? actor.State switch
            {
                MoveState.Starting => "출발",
                MoveState.Moving => "이동",
                MoveState.Turning => "회전",
                MoveState.Stopping => "정지 중",
                MoveState.Arrived => "도착",
                MoveState.Failed => FailureText(),
                MoveState.Cancelled => "취소됨",
                _ => "대기"
            };
            GUILayout.Label($"{status}  {actor.Speed:F2} m/s{(actions && actions.Holding ? $" · {actions.Holding.Label} 들고 있음" : null)}", label);
            if (CanLook) GUILayout.Label(LookText(), label);
            if (view == ContactView) GUILayout.Label(ContactText(), label);
            GUILayout.EndArea();
            var input = Event.current;
            if (view == 0 && input.type == EventType.MouseDown && input.button == 0 &&
                !new Rect(12, 12, 392, PanelHeight).Contains(input.mousePosition) && !(showState && StateArea.Contains(input.mousePosition)) && !observer.Covers(input.mousePosition))
            {
                var pixel = new Vector3(input.mousePosition.x, Screen.height - input.mousePosition.y);
                if (Physics.Raycast(viewCamera.ScreenPointToRay(pixel), out var hit, 40f, floor))
                    actor.MoveTo(hit.point);
            }
        }

        private void OnDestroy()
        {
            if (font) Destroy(font);
            grid?.Dispose();
        }
    }
}
