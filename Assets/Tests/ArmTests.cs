#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PersonalAI.Actions;
using PersonalAI.Character;
using PersonalAI.Diagnostics;
using PersonalAI.Interactions;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    // Kei's own arm and back in the office, while she takes things and puts them down. Needs the purchased model and the local
    // clips, and is left out without them.
    public sealed class ArmTests
    {
        private const string Office = "Assets/Private/Scenes/OfficeWalk.unity";
        // How far the shoulder may be from where the plan has it, in metres. Too far off, and she bends for nothing. Looking at the
        // thing moves it by up to 35 mm where the back stays straight.
        private const float ShoulderTolerance = 0.04f;
        // Degrees and metres. High: above her elbow. A desk is at 74 cm, the counter at 68 cm.
        private const float High = 0.85f, Desk = 0.72f, HighBend = 14f, DeskBend = 28f, LowBend = 36f, DeskKnees = 0.045f;
        // How often the hand speeds up on its way out, how much longer that way is than a straight line, and degrees per second at the elbow.
        private const int MostPeaks = 2;
        private const float LongestWay = 2f, FastestElbow = 330f;
        // A smaller change of speed than this does not count, in metres per second. Speeds are a mean over this many seconds.
        private const float Ripple = 0.08f, Mean = 0.1f;

        // Half the thickness of the forearm, and how close a thing may come to what it stands on.
        private const float Forearm = 0.025f, Grazing = 0.004f;
        private static readonly Collider[] touching = new Collider[16];

        private Scene before;

        // The office is closed as well when something was wrong, or the tests after this one find it.
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            var office = SceneManager.GetSceneByPath(Office);
            if (!office.isLoaded) yield break;
            if (before.IsValid() && before.isLoaded) SceneManager.SetActiveScene(before);
            yield return SceneManager.UnloadSceneAsync(office);
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator TheArmReachesInOneMovementAndTheBackHelpsOnlyAsNeeded([Values(30, 60, 120)] int rate)
        {
            if (!System.IO.File.Exists(Office) || !Resources.Load<WalkTurnSet>("KeiTurns")) Assert.Ignore("The local model and clips are missing.");
            before = SceneManager.GetActiveScene();
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(Office, new LoadSceneParameters(LoadSceneMode.Additive));
            var office = SceneManager.GetSceneByPath(Office);
            SceneManager.SetActiveScene(office);
            Time.captureDeltaTime = 1f / rate;
            foreach (var panel in Object.FindObjectsByType<OfficeWalk>(FindObjectsSortMode.None)) panel.enabled = false;
            var executor = Object.FindFirstObjectByType<ActionExecutor>();
            var walker = Object.FindFirstObjectByType<OfficeLocomotion>();
            walker.Cancel();
            for (float end = Time.time + 1.5f; Time.time < end || walker.Active;) yield return null;
            var body = walker.GetComponentInParent<CharacterMotor>().transform;
            var hands = walker.GetComponent<HandMotion>();
            var lean = walker.GetComponent<BodyLean>();
            var animator = walker.GetComponent<Animator>();
            ActionResult result = default;
            System.Action<ActionResult> note = r => result = r;
            executor.Completed += note;
            string wrong = "";
            int count = 0;
            foreach (var (thing, place) in new[] { ("desk_book_1", "desk_edge"), ("desk_book_1", "desk_stack"), ("cup_1", "locker_edge"), ("cup_1", "counter_edge"), ("cup_1", "fridge_edge") })
                foreach (bool pick in new[] { true, false })
                {
                    string name = $"{(pick ? "pick up" : "place")} {thing}{(pick ? "" : " at " + place)}", id = $"a{count++}";
                    var begun = pick ? executor.PickUp(id, thing) : executor.Place(id, place);
                    Assert.AreEqual(ActionStatus.Accepted, begun.Status, $"{name}: {begun.Reason}");
                    List<Vector3> way = new List<Vector3>(), wayBack = new List<Vector3>();
                    string touched = null;
                    float bent = 0f, knees = 0f, off = 0f, fastest = 0f, elbow = -1f, until = Time.time + 60f, height = 0f;
                    while (executor.Busy)
                    {
                        Assert.Less(Time.time, until, name);
                        // By now she still stands as the last frame left her.
                        yield return null;
                        var stage = hands.Stage;
                        bool goes = stage == HandStage.Reaching || stage == HandStage.Lowering, touches = stage == HandStage.Grasping || stage == HandStage.Releasing,
                            returns = stage == HandStage.Lifting || stage == HandStage.Withdrawing;
                        if (!goes && !touches && !returns || !hands.Moving) continue;
                        bool left = hands.Uses.Left;
                        Transform upper = animator.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm),
                            lower = animator.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm),
                            hand = animator.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand),
                            collar = animator.GetBoneTransform(left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder);
                        float angle = Vector3.Angle(upper.position - lower.position, hand.position - lower.position);
                        if (elbow >= 0f) fastest = Mathf.Max(fastest, Mathf.Abs(angle - elbow) / Time.deltaTime);
                        elbow = angle;
                        if (goes || returns)
                        {
                            touched = touched ?? Through(lower.position, hand.position, hands.Held, body);
                            (goes ? way : wayBack).Add(body.InverseTransformPoint(hand.position));
                            continue;
                        }
                        height = hands.Target.position.y - body.position.y;
                        bent = Mathf.Max(bent, lean.Angle);
                        knees = Mathf.Max(knees, lean.Goal.down * lean.Share);
                        // The inner end of the collarbone does not depend on where the arm goes.
                        lean.Shoulder(body.position, body.rotation, lean.Goal, left, out var planned);
                        off = Mathf.Max(off, Vector3.Distance(planned, collar.position));
                    }
                    Assert.AreEqual(ActionStatus.Succeeded, result.Status, $"{name}: {result.Reason}");
                    for (float end = Time.time + 0.5f; Time.time < end;) yield return null;
                    int peaks = Peaks(way, rate, out float length), peaksBack = Peaks(wayBack, rate, out _);
                    float straight = Vector3.Distance(way[0], way[way.Count - 1]);
                    Debug.Log($"[Arm] {name} at {height * 100f:F0} cm: bent {bent:F0}, knees {knees * 100f:F1} cm, shoulder off {off * 1000f:F0} mm, peaks {peaks}, way {length / straight:F2}, elbow {fastest:F0}, peaks back {peaksBack}, through {touched ?? "nothing"}");
                    if (bent > (height > High ? HighBend : height > Desk ? DeskBend : LowBend)) wrong += $"{name}: bent {bent:F0} degrees for something {height * 100f:F0} cm high\n";
                    if (height > Desk && knees > DeskKnees) wrong += $"{name}: knees {knees * 100f:F1} cm down for something {height * 100f:F0} cm high\n";
                    if (off > ShoulderTolerance) wrong += $"{name}: the shoulder is {off * 1000f:F0} mm from where it was planned\n";
                    if (touched != null) wrong += $"{name}: she reaches through {touched}\n";
                    if (peaksBack > MostPeaks) wrong += $"{name}: the hand speeds up {peaksBack} times on its way back\n";
                    if (peaks > MostPeaks) wrong += $"{name}: the hand speeds up {peaks} times on its way\n";
                    if (straight > 0.2f && length > straight * LongestWay) wrong += $"{name}: the way of the hand is {length / straight:F1} times as long as a straight one\n";
                    if (fastest > FastestElbow) wrong += $"{name}: the elbow turns {fastest:F0} degrees a second\n";
                }
            executor.Completed -= note;
            Assert.IsEmpty(wrong);
        }

        // What the forearm or the thing in the hand goes through, or null. The hand itself has to touch things.
        private static string Through(Vector3 elbow, Vector3 wrist, Grabbable held, Transform body)
        {
            string Name(int count)
            {
                for (int i = 0; i < count; i++)
                    if (!touching[i].transform.IsChildOf(body) && !(held && touching[i].transform.IsChildOf(held.transform)) && !touching[i].GetComponentInParent<Grabbable>()) return touching[i].name;
                return null;
            }
            Physics.SyncTransforms();
            string arm = Name(Physics.OverlapCapsuleNonAlloc(elbow, wrist, Forearm, touching, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore));
            if (arm != null || !held) return arm;
            var foot = held.Foot;
            return Name(Physics.OverlapBoxNonAlloc(foot.position + foot.rotation * Vector3.up * (held.Size.y * 0.5f), held.Size * 0.5f - Vector3.one * Grazing, touching, foot.rotation,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore));
        }

        private static int Peaks(List<Vector3> way, int rate, out float length)
        {
            length = 0f;
            int step = Mathf.Max(1, Mathf.RoundToInt(Mean * rate)), peaks = 0;
            for (int i = 1; i < way.Count; i++) length += Vector3.Distance(way[i - 1], way[i]);
            bool rises = true;
            float last = 0f;
            for (int i = step; i < way.Count; i++)
            {
                float speed = Vector3.Distance(way[i - step], way[i]) * rate / step;
                if (rises && speed < last - Ripple)
                {
                    peaks++;
                    rises = false;
                    last = speed;
                }
                else if (!rises && speed > last + Ripple)
                {
                    rises = true;
                    last = speed;
                }
                else last = rises ? Mathf.Max(last, speed) : Mathf.Min(last, speed);
            }
            return peaks + (rises ? 1 : 0);
        }
    }
}
#endif
