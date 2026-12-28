#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using PersonalAI.Character;
using PersonalAI.Diagnostics;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    // Kei's own legs in the office. Needs the purchased model and the local clips, and is left out without them.
    public sealed class LegTests
    {
        private const string Office = "Assets/Private/Scenes/OfficeWalk.unity";
        // Metres. The skin gives way a little, and the slices are a little larger than what is inside them.
        private const float DeepestTouch = 0.02f, WidestStance = 0.4f;
        // Turning without going anywhere, in degrees for one goal.
        private const float MostSpun = 30f;

        [TearDown]
        public void TearDown() => Time.captureDeltaTime = 0f;

        private static bool Free(Vector3 place)
        {
            var people = new NavMeshQueryFilter { agentTypeID = NavMesh.GetSettingsByIndex(0).agentTypeID, areaMask = NavMesh.AllAreas };
            return NavMesh.SamplePosition(place, out var found, 0.1f, people) && Vector2.Distance(new Vector2(place.x, place.z), new Vector2(found.position.x, found.position.z)) < 0.01f;
        }

        // Places and headings all over the room, near and far. None is chosen for what it is like to go there.
        [UnityTest, Timeout(600000)]
        public IEnumerator SheNeverWalksThroughHerOwnLegs([Values(11, 12)] int seed, [Values(30, 60)] int rate)
        {
            if (!System.IO.File.Exists(Office) || !Resources.Load<WalkTurnSet>("KeiTurns")) Assert.Ignore("The local model and clips are missing.");
            var before = SceneManager.GetActiveScene();
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(Office, new LoadSceneParameters(LoadSceneMode.Additive));
            var office = SceneManager.GetSceneByPath(Office);
            SceneManager.SetActiveScene(office);
            Time.captureDeltaTime = 1f / rate;
            foreach (var panel in Object.FindObjectsByType<OfficeWalk>(FindObjectsSortMode.None)) panel.enabled = false;
            var walker = Object.FindFirstObjectByType<OfficeLocomotion>();
            walker.Cancel();
            for (float end = Time.time + 1.5f; Time.time < end || walker.Active;) yield return null;
            var check = new LegCheck(walker.GetComponent<Animator>(), walker.GetComponentInParent<CharacterMotor>().transform);
            var random = new System.Random(seed);
            float Between(float least, float most) => least + (float)random.NextDouble() * (most - least);
            string wrong = "";
            for (int goal = 0; goal < 10; goal++)
            {
                Vector3 target;
                bool near = goal % 2 == 0;
                do target = near ? walker.Position + Quaternion.Euler(0f, Between(0f, 360f), 0f) * Vector3.forward * Between(0.25f, 1.5f) : new Vector3(Between(-5f, 5f), walker.Position.y, Between(-5f, 5f));
                while (!Free(target));
                float? heading = goal % 3 == 0 ? (float?)null : Between(0f, 360f);
                string name = $"seed {seed}, goal {goal} from {walker.Position:F2} {walker.Heading:F0} to {target:F2} {heading:F0}";
                Assert.IsTrue(walker.MoveTo(target, heading));
                float deepest = 0f, widest = 0f, spun = 0f, turned = walker.Heading, until = Time.time + 40f;
                var last = walker.Position;
                string parts = null;
                while (walker.Active)
                {
                    Assert.Less(Time.time, until, name);
                    // By now she still stands as the last frame left her.
                    yield return null;
                    check.Look();
                    if (check.Overlap > deepest)
                    {
                        deepest = check.Overlap;
                        parts = check.Parts;
                    }
                    widest = Mathf.Max(widest, check.Width);
                    if (Vector3.Distance(last, walker.Position) < 0.05f * Time.deltaTime) spun += Mathf.Abs(Mathf.DeltaAngle(turned, walker.Heading));
                    last = walker.Position;
                    turned = walker.Heading;
                }
                if (walker.State != MoveState.Arrived) wrong += $"{name}: {walker.State} {walker.Failure}\n";
                if (deepest > DeepestTouch) wrong += $"{name}: legs {deepest * 1000f:F0} mm in each other, {parts}\n";
                if (widest > WidestStance) wrong += $"{name}: feet {widest * 100f:F0} cm apart\n";
                if (spun > MostSpun) wrong += $"{name}: turned {spun:F0} degrees on the spot\n";
            }
            if (before.IsValid()) SceneManager.SetActiveScene(before);
            yield return SceneManager.UnloadSceneAsync(office);
            Assert.IsEmpty(wrong);
        }
    }
}
#endif
