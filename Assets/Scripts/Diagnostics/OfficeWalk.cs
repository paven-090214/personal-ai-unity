using PersonalAI.Character;
using UnityEngine;

namespace PersonalAI.Diagnostics
{
    public sealed class OfficeWalk : MonoBehaviour
    {
        [SerializeField] private OfficeLocomotion actor;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private Transform[] destinations;
        [SerializeField] private LayerMask floor;
        private Pose fixedPose;
        private Pose origin;
        private bool showPath;
        private bool comparing;
        private int leg;
        private int comparisonCommand;
        private string comparisonResult;
        private const float PanelHeight = 248f;
        private int fixedMask;
        private float fixedSize;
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
            fixedPose = new Pose(viewCamera.transform.position, viewCamera.transform.rotation);
            fixedMask = viewCamera.cullingMask;
            fixedSize = viewCamera.orthographicSize;
            grid = new MotionGrid(actor.Position, true, false);
            foreach (var renderer in actor.GetComponentsInChildren<Renderer>())
                renderer.gameObject.layer = 31;
            var vrm = actor.GetComponent<UniVRM10.Vrm10Instance>();
            new HairPreview(vrm, true);
            actor.MoveTo(destinations[0].position);
        }

        private void LateUpdate()
        {
            if (comparing && (actor.CommandId != comparisonCommand || !actor.Active))
            {
                if (actor.CommandId != comparisonCommand || actor.State != MoveState.Arrived)
                    comparing = false;
                else if (++leg == 2 * destinations.Length)
                {
                    comparing = false;
                    comparisonResult = "이전·개선 경로 모두 도착";
                }
                else RunLeg();
            }
            if (view == 0) return;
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
            followHeading = actor.transform.rotation;
            grid.Show(view != 0);
            viewCamera.orthographic = view != 0;
            viewCamera.orthographicSize = view == 0 ? fixedSize : 1.08f;
            viewCamera.cullingMask = view == 0 ? fixedMask : (1 << 31) | (1 << 30);
            if (view == 0) viewCamera.transform.SetPositionAndRotation(fixedPose.position, fixedPose.rotation);
        }

        private void RunLeg()
        {
            if (leg % destinations.Length == 0)
            {
                actor.ResetPreview(origin);
                actor.Legacy = leg == 0;
            }
            actor.MoveTo(destinations[leg % destinations.Length].position);
            comparisonCommand = actor.CommandId;
        }

        private void Compare()
        {
            if (actor.Active || destinations.Length == 0) return;
            comparing = true;
            comparisonResult = null;
            leg = 0;
            RunLeg();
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
                "Blocked" => actor.BlockReason switch
                {
                    "RepeatedTurn" => "경로 차단 · 같은 위치에서 회전 반복",
                    "StopBoundary" => "경로 차단 · 감속 중 경계 접촉",
                    _ => "경로 차단 · 통행 경계"
                },
                _ => "도달 불가 · 경로 없음"
            };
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
            if (hidden)
            {
                if (GUI.Button(new Rect(12, 12, 80, 30), "메뉴", button)) hidden = false;
                return;
            }
            GUILayout.BeginArea(new Rect(12, 12, 392, PanelHeight), GUI.skin.box);
            GUILayout.BeginHorizontal();
            foreach (var point in destinations)
                if (GUILayout.Button(point.name, button, GUILayout.Height(30)))
                {
                    comparing = false;
                    comparisonResult = null;
                    actor.MoveTo(point.position);
                }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("취소", button, GUILayout.Height(30)))
            {
                comparing = false;
                actor.Cancel();
            }
            GUI.enabled = !actor.Active;
            if (GUILayout.Button("좌 90°", button, GUILayout.Height(30))) actor.TurnInPlace(-90f);
            if (GUILayout.Button("우 90°", button, GUILayout.Height(30))) actor.TurnInPlace(90f);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Fixed", button, GUILayout.Height(30))) SetView(0);
            if (GUILayout.Button("정면", button, GUILayout.Height(30))) SetView(1);
            if (GUILayout.Button("측면", button, GUILayout.Height(30))) SetView(2);
            if (GUILayout.Button("전신 추적", button, GUILayout.Height(30))) SetView(3);
            if (GUILayout.Button("숨기기", button, GUILayout.Height(30))) hidden = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(showPath ? "경로 끄기" : "경로 표시", button, GUILayout.Height(28))) showPath = !showPath;
            GUI.enabled = !actor.Active;
            if (GUILayout.Button("시작 위치", button, GUILayout.Height(28)))
            {
                comparisonResult = null;
                actor.ResetPreview(origin);
            }
            if (GUILayout.Button("동일 경로 비교", button, GUILayout.Height(28))) Compare();
            GUILayout.EndHorizontal();
            if (GUILayout.Button(actor.Legacy ? "이전 동작" : "개선 동작", button, GUILayout.Height(28)))
            {
                comparisonResult = null;
                actor.Legacy = !actor.Legacy;
            }
            GUI.enabled = true;
            string status = actor.State switch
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
            string progress = comparing ? $" · {leg % destinations.Length + 1}/{destinations.Length}" : "";
            GUILayout.Label($"{status}  {actor.Speed:F2} m/s{progress}", label);
            string corrections = actor.State == MoveState.Turning ? "회전 접지" : actor.Calibrated ? "보행 클립 사본 · 자세" : "원본 · 자세";
            GUILayout.Label(actor.Active ? corrections : comparisonResult ?? corrections, label);
            GUILayout.EndArea();
            var input = Event.current;
            if (view == 0 && input.type == EventType.MouseDown && input.button == 0 &&
                !new Rect(12, 12, 392, PanelHeight).Contains(input.mousePosition))
            {
                var pixel = new Vector3(input.mousePosition.x, Screen.height - input.mousePosition.y);
                if (Physics.Raycast(viewCamera.ScreenPointToRay(pixel), out var hit, 40f, floor))
                {
                    comparing = false;
                    comparisonResult = null;
                    actor.MoveTo(hit.point);
                }
            }
        }

        private void OnDestroy()
        {
            if (font) Destroy(font);
            grid?.Dispose();
        }
    }
}
