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
            if (view == 0) return;
            var center = actor.Position + Vector3.up * 0.89f;
            followHeading = Quaternion.Slerp(followHeading, actor.transform.rotation, 1f - Mathf.Exp(-Time.deltaTime * 9f));
            var offset = followHeading * (view == 1 ? Vector3.forward : Vector3.left);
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

        private void OnGUI()
        {
            if (button == null)
            {
                font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Arial" }, 15);
                button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 15 };
                label = new GUIStyle(GUI.skin.label) { font = font, fontSize = 15 };
            }
            if (hidden)
            {
                if (GUI.Button(new Rect(12, 12, 80, 30), "메뉴", button)) hidden = false;
                return;
            }
            GUILayout.BeginArea(new Rect(12, 12, 330, 180), GUI.skin.box);
            GUILayout.BeginHorizontal();
            foreach (var point in destinations)
                if (GUILayout.Button(point.name, button, GUILayout.Height(30))) actor.MoveTo(point.position);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("취소", button, GUILayout.Height(30))) actor.Cancel();
            GUI.enabled = !actor.Active;
            if (GUILayout.Button("좌 90°", button, GUILayout.Height(30))) actor.TurnInPlace(-90f);
            if (GUILayout.Button("우 90°", button, GUILayout.Height(30))) actor.TurnInPlace(90f);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Fixed", button, GUILayout.Height(30))) SetView(0);
            if (GUILayout.Button("정면", button, GUILayout.Height(30))) SetView(1);
            if (GUILayout.Button("측면", button, GUILayout.Height(30))) SetView(2);
            if (GUILayout.Button("숨기기", button, GUILayout.Height(30))) hidden = true;
            GUILayout.EndHorizontal();
            GUI.enabled = !actor.Active;
            if (GUILayout.Button(actor.Legacy ? "이전 동작" : "개선 동작", button, GUILayout.Height(28)))
                actor.Legacy = !actor.Legacy;
            GUI.enabled = true;
            string status = actor.State switch
            {
                MoveState.Starting => "출발",
                MoveState.Moving => "이동",
                MoveState.Turning => "회전",
                MoveState.Stopping => "정지 중",
                MoveState.Arrived => "도착",
                MoveState.Failed => actor.Failure == "Blocked" ? "경로 차단" : "도달 불가",
                MoveState.Cancelled => "취소됨",
                _ => "대기"
            };
            GUILayout.Label($"{status}  {actor.Speed:F2} m/s", label);
            GUILayout.EndArea();
            var input = Event.current;
            if (view == 0 && input.type == EventType.MouseDown && input.button == 0 &&
                !new Rect(12, 12, 330, 180).Contains(input.mousePosition))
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
